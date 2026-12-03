using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using YF_Manager;

namespace YFrame
{
    /// <summary>
    /// 日志服务：
    /// 文件日志由 YF_Manager 后台 Writer 负责；
    /// UI 日志进入队列后按固定间隔批量刷新，避免每条日志同步阻塞 Dispatcher。
    /// </summary>
    public class LogService
    {
        #region 日志缓冲区

        /// <summary>日志字符串构建器（内存缓冲区）。</summary>
        private readonly StringBuilder _logBuilder = new();

        /// <summary>当前日志行数。</summary>
        private int _logLineCount;

        /// <summary>最大日志行数上限，保持现有 UI 行为。</summary>
        private const int MaxLogLines = 500;

        /// <summary>日志缓冲区线程锁。</summary>
        private readonly object _logLock = new();

        /// <summary>等待刷新到 UI 的日志队列。</summary>
        private readonly ConcurrentQueue<string> _pending = new();

        /// <summary>UI 批量刷新定时器；无 Application 时为 null。</summary>
        private readonly DispatcherTimer? _flushTimer;

        #endregion

        #region 回调

        /// <summary>当日志内容变更时回调，由 MainWindowViewModel 订阅以更新 LogText 绑定属性。</summary>
        public Action<string>? OnLogTextChanged;

        #endregion

        #region 构造函数

        /// <summary>
        /// 创建日志面板服务。
        /// </summary>
        /// <param name="logger">日志记录器</param>
        /// <param name="messenger">消息中介（DI 注入）</param>
        public LogService(YF_Manager_Log logger, YF_Messenger messenger)
        {
            // 订阅日志追加请求
            messenger.Register<LogAppendMessage>(msg =>
            {
                AppendLog(msg.Text);
            });

            // 订阅日志清除请求
            messenger.Register<LogClearMessage>(_ =>
            {
                ClearLog();
                logger.LogInfo("日志面板已清除（通过 Mediator）");
            });

            // UI 线程每 100ms 批量刷新一次；单测/无 WPF 环境保持同步行为
            Dispatcher? dispatcher = Application.Current?.Dispatcher;
            if (dispatcher != null)
            {
                _flushTimer = new DispatcherTimer(
                    TimeSpan.FromMilliseconds(100),
                    DispatcherPriority.Background,
                    (_, _) => FlushPending(),
                    dispatcher);
                _flushTimer.Start();
            }

            logger.LogInfo("LogService 初始化完成，已订阅日志消息");
        }

        #endregion

        #region 公开方法

        /// <summary>
        /// 追加一条日志：
        /// 有 UI 时只入队，由定时器批量刷新；无 UI 时同步写入，兼容单元测试。
        /// </summary>
        /// <param name="msg">日志文本</param>
        public void AppendLog(string msg)
        {
            msg ??= string.Empty;

            if (_flushTimer == null)
            {
                AppendBatch(new[] { msg });
                return;
            }

            _pending.Enqueue(msg);
        }

        /// <summary>
        /// 清空日志缓冲区和待刷新队列。
        /// </summary>
        /// <returns>空字符串</returns>
        public string ClearLog()
        {
            while (_pending.TryDequeue(out _))
            {
                // 清空 UI 待刷新队列，避免清空后又出现旧日志
            }

            lock (_logLock)
            {
                _logBuilder.Clear();
                _logLineCount = 0;
            }
            return string.Empty;
        }

        /// <summary>
        /// 获取当前完整日志文本（用于测试或外部读取）。
        /// </summary>
        /// <returns>日志文本</returns>
        public string GetFullText()
        {
            lock (_logLock)
            {
                return _logBuilder.ToString();
            }
        }

        /// <summary>
        /// 获取当前日志行数（用于测试验证）。
        /// </summary>
        /// <returns>行数</returns>
        public int GetLineCount()
        {
            lock (_logLock)
            {
                return _logLineCount;
            }
        }

        #endregion

        #region 批量刷新

        /// <summary>
        /// 取出所有待刷新日志，一次更新 UI。
        /// </summary>
        private void FlushPending()
        {
            if (_pending.IsEmpty)
                return;

            var batch = new List<string>();
            while (_pending.TryDequeue(out string? msg))
                batch.Add(msg);

            if (batch.Count > 0)
                AppendBatch(batch);
        }

        /// <summary>
        /// 批量追加到内存缓冲区并触发一次 UI 回调。
        /// </summary>
        /// <param name="messages">本批日志</param>
        private void AppendBatch(IReadOnlyList<string> messages)
        {
            string currentText;
            lock (_logLock)
            {
                foreach (string message in messages)
                {
                    _logBuilder.AppendLine(message);
                    _logLineCount++;
                }

                // 超出上限从头部裁剪，保持现有 500 行限制
                while (_logLineCount > MaxLogLines)
                {
                    string text = _logBuilder.ToString();
                    int newlineIdx = text.IndexOf('\n');
                    if (newlineIdx < 0)
                        break;

                    _logBuilder.Remove(0, newlineIdx + 1);
                    _logLineCount--;
                }

                currentText = _logBuilder.ToString();
            }

            OnLogTextChanged?.Invoke(currentText);
        }

        #endregion
    }
}
