using System;
using System.Threading;

namespace YF_Manager
{
    /// <summary>
    /// 日志写入入口：
    /// 业务代码只负责 Enqueue，磁盘写入由单个后台 Writer 完成。
    /// </summary>
    public static class YF_LogHub
    {
        /// <summary>延迟创建 Writer，避免类型首次加载时启动后台线程。</summary>
        private static readonly Lazy<YF_LogWriter> _writer = new(
            () => new YF_LogWriter(),
            LazyThreadSafetyMode.ExecutionAndPublication);

        /// <summary>
        /// 入队一条日志。
        /// </summary>
        /// <param name="entry">日志记录</param>
        public static void Enqueue(YF_LogEntry entry)
        {
            try
            {
                _writer.Value.Enqueue(entry);
            }
            catch (Exception ex)
            {
                // 日志系统自身失败不能影响业务
                System.Diagnostics.Trace.TraceError($"[YF_LogHub] 入队失败: {ex.Message}");
            }
        }

        /// <summary>立即刷新当前文件缓冲。</summary>
        public static void Flush()
        {
            try
            {
                if (_writer.IsValueCreated)
                    _writer.Value.Flush();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError($"[YF_LogHub] Flush 失败: {ex.Message}");
            }
        }

        /// <summary>排空队列并关闭 Writer，供进程退出调用。</summary>
        public static void Shutdown()
        {
            try
            {
                if (_writer.IsValueCreated)
                    _writer.Value.Shutdown();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError($"[YF_LogHub] Shutdown 失败: {ex.Message}");
            }
        }
    }
}
