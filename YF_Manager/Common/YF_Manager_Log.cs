using System;

namespace YF_Manager
{
    /// <summary>
    /// 日志门面：
    /// 保留原有日志分类、文本格式和双写内容；
    /// 实际落盘交给 YF_LogHub 的后台单 Writer 完成，避免每条日志同步 Open/Close。
    /// </summary>
    public class YF_Manager_Log
    {
        // log回调，界面输出；未接入 UI 时为空
        public static YF_DelegateFunctionModel.dvFunc_Vs? d_LogWrite;

        /// <summary>
        /// 结构化日志事件，供主程序接入 APM/OpenTelemetry。
        /// 插件只引用 YF_Manager，不会因此引入云 SDK。
        /// </summary>
        public static event Action<YF_LogRecord>? LogEmitted;

        // 初始化的log对象信息
        private string _name = "Default";
        private string _id = "Default";

        /// <summary>
        /// 创建日志对象（向后兼容旧版插件）。
        /// </summary>
        /// <param name="Name">日志名称（通常为组件名称）</param>
        /// <param name="ID">日志标识</param>
        public YF_Manager_Log(string Name, string ID) : this(Name, ID, null) { }

        /// <summary>
        /// 创建日志对象（支持 DI 注入文件工具）。
        /// 文件工具保留在签名中用于兼容旧插件；实际写入由后台 Writer 统一处理。
        /// </summary>
        /// <param name="Name">日志名称（通常为组件名称）</param>
        /// <param name="ID">日志标识</param>
        /// <param name="fileHelper">文件操作工具（兼容参数，当前不参与写入）</param>
        public YF_Manager_Log(string Name, string ID, YF_FileHelper? fileHelper)
        {
            _name = Name;
            _id = ID;
            _ = fileHelper;
        }

        /// <summary>
        /// 记录调试日志：
        /// DebugLog 写不带级别的原文，InfoLog 写带 [Debug] 的聚合内容，与旧版一致。
        /// </summary>
        /// <param name="msg">日志正文</param>
        public void DebugInfo(string msg)
        {
            DateTime now = DateTime.Now;
            Enqueue(now, "DebugLog", _name + ": " + msg);
            Enqueue(now, "InfoLog", _name + ": [Debug]" + msg);
            Emit("[Debug]", msg);
            WriteUi(_name + ": " + msg);
        }

        /// <summary>
        /// 记录错误日志，并携带原始异常对象供 APM 自动分类。
        /// </summary>
        /// <param name="functionName">出错函数或来源</param>
        /// <param name="msg">错误消息</param>
        public void ErrorInfo(string functionName, string msg)
            => ErrorInfo(functionName, msg, null);

        /// <summary>
        /// 记录错误日志，并携带原始异常对象供 APM 自动分类。
        /// </summary>
        /// <param name="functionName">出错函数或来源</param>
        /// <param name="msg">错误消息</param>
        /// <param name="exception">原始异常；没有异常对象时可为空</param>
        public void ErrorInfo(string functionName, string msg, Exception? exception)
        {
            DateTime now = DateTime.Now;
            string detail = functionName + ": " + msg;
            Enqueue(now, "ErrorLog", _name + ": " + detail);
            Enqueue(now, "InfoLog", _name + ": [Error]" + detail);
            Emit("[Error]", detail, exception);
            WriteUi(_name + ": " + detail);
        }

        /// <summary>
        /// 记录命令日志。
        /// </summary>
        /// <param name="msg">日志正文</param>
        public void CommandInfo(string msg)
        {
            DateTime now = DateTime.Now;
            Enqueue(now, "CommandLog", _name + ": " + msg);
            Enqueue(now, "InfoLog", _name + ": [Command]" + msg);
            Emit("[Command]", msg);
            WriteUi(_name + ": " + msg);
        }

        /// <summary>
        /// 记录 TCP 日志；旧实现只写 TcpLog，不写 InfoLog，这里保持一致。
        /// </summary>
        /// <param name="msg">日志正文</param>
        public void TcpInfo(string msg)
        {
            Enqueue(DateTime.Now, "TcpLog", _name + ": " + msg);
            Emit("[Tcp]", msg);
        }

        /// <summary>
        /// 记录普通日志。
        /// </summary>
        /// <param name="msg">日志正文</param>
        /// <param name="type">日志级别文本</param>
        public void LogInfo(string msg, string type = "[Info]")
            => LogInfo(msg, type, null);

        /// <summary>
        /// 记录普通日志并携带可选异常对象。
        /// </summary>
        /// <param name="msg">日志正文</param>
        /// <param name="type">日志级别文本</param>
        /// <param name="exception">关联异常；没有时为空</param>
        public void LogInfo(string msg, string type, Exception? exception)
        {
            Enqueue(DateTime.Now, "InfoLog", _name + $": {type}" + msg);
            Emit(type, msg, exception);
            WriteUi(_name + ": " + msg);
        }

        /// <summary>
        /// 记录 AOP 拦截日志：
        /// InterceptorsLog 与 InfoLog 都保留，内容与旧实现一致。
        /// </summary>
        /// <param name="msg">日志正文</param>
        /// <param name="type">日志类型，例如 Info/Error</param>
        /// <param name="exception">AOP 捕获的原始异常；成功日志为空</param>
        public void InterceptorsLog(string msg, string type, Exception? exception = null)
        {
            DateTime now = DateTime.Now;
            string formatted = _name + $": [{type}]" + msg;
            Enqueue(now, "InterceptorsLog", formatted);
            Enqueue(now, "InfoLog", formatted);

            bool isError = exception != null
                || string.Equals(type, "Error", StringComparison.OrdinalIgnoreCase);
            Emit(isError ? "[Error]" : "[Info]", msg, exception);
            WriteUi(_name + ": " + msg);
        }

        /// <summary>
        /// 立即刷新后台 Writer 的文件缓冲。
        /// </summary>
        public static void Flush() => YF_LogHub.Flush();

        /// <summary>
        /// 进程退出时排空日志队列并关闭文件。
        /// </summary>
        public static void Shutdown() => YF_LogHub.Shutdown();

        /// <summary>
        /// 将日志记录放入后台队列。
        /// </summary>
        /// <param name="timestamp">记录时间</param>
        /// <param name="category">日志分类目录</param>
        /// <param name="message">最终写入文本</param>
        private static void Enqueue(DateTime timestamp, string category, string message)
        {
            YF_LogHub.Enqueue(new YF_LogEntry(timestamp, category, message));
        }

        /// <summary>
        /// 发出结构化日志事件；监听器异常不能影响原日志。
        /// </summary>
        private void Emit(string level, string message, Exception? exception = null)
        {
            Action<YF_LogRecord>? handler = LogEmitted;
            if (handler == null)
                return;

            try
            {
                handler(new YF_LogRecord
                {
                    Timestamp = DateTime.Now,
                    Name = _name,
                    Id = _id,
                    Level = level,
                    Message = message,
                    Exception = exception
                });
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[YF_Manager_Log] 日志事件处理失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 将日志推送到 UI 日志面板；主控类自身不重复推送，避免递归。
        /// </summary>
        /// <param name="text">UI 显示文本</param>
        private void WriteUi(string text)
        {
            if (d_LogWrite == null)
                return;

            try
            {
                var mainLogger = YF_Manager_Main.logger;
                if (mainLogger == null || _name != mainLogger._name)
                    d_LogWrite(text);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[YF_Manager_Log] UI 日志回调失败: {ex.Message}");
            }
        }
    }
}
