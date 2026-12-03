using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace YF_Manager
{
    /// <summary>
    /// 日志后台写入器：
    /// 所有日志先进入有界 Channel，由单个后台线程批量写入；
    /// 每个分类/日期只保持一个 StreamWriter，避免每条日志 Open/Close。
    /// </summary>
    internal sealed class YF_LogWriter
    {
        /// <summary>单文件最大 1MB，与旧实现一致。</summary>
        private const long MaxFileSize = 1024 * 1024;

        /// <summary>单次批量最多处理条数，避免长时间占用 Writer。</summary>
        private const int MaxBatchSize = 1024;

        /// <summary>定时 Flush 间隔。</summary>
        private static readonly TimeSpan FlushInterval = TimeSpan.FromMilliseconds(250);

        /// <summary>日志队列；队列满时走同步兜底，保证不丢日志。</summary>
        private readonly Channel<YF_LogEntry> _queue;

        /// <summary>后台写入任务。</summary>
        private readonly Task _worker;

        /// <summary>定时 Flush，保证没有新日志时缓冲区也能落盘。</summary>
        private readonly Timer _flushTimer;

        /// <summary>保护文件句柄、Flush 和轮转。</summary>
        private readonly object _sync = new();

        /// <summary>当前打开的日志文件；Key 为完整路径。</summary>
        private readonly Dictionary<string, StreamWriter> _writers = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>当前日期，用于跨日关闭旧句柄。</summary>
        private DateTime _activeDate = DateTime.MinValue;

        /// <summary>是否已经进入关闭流程。</summary>
        private int _shutdown;

        /// <summary>
        /// 创建后台写入器并启动单读者任务。
        /// </summary>
        public YF_LogWriter()
        {
            _queue = Channel.CreateBounded<YF_LogEntry>(new BoundedChannelOptions(100_000)
            {
                SingleReader = true,
                SingleWriter = false,
                FullMode = BoundedChannelFullMode.Wait,
                AllowSynchronousContinuations = false
            });
            _worker = Task.Run(RunAsync);
            _flushTimer = new Timer(_ => Flush(), null, FlushInterval, FlushInterval);
        }

        /// <summary>
        /// 写入一条日志；队列满时同步兜底，保证详细日志不丢失。
        /// </summary>
        /// <param name="entry">日志记录</param>
        public void Enqueue(YF_LogEntry entry)
        {
            if (_queue.Writer.TryWrite(entry))
                return;

            // 队列满或 Writer 已关闭：直接同步写当前文件，宁可慢也不丢日志
            try
            {
                lock (_sync)
                {
                    WriteEntryCore(entry);
                    FlushAllCore();
                }
            }
            catch (Exception ex)
            {
                Trace.TraceError($"[YF_LogWriter] 兜底写入失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 立即 Flush 当前所有文件，不等待队列中的记录。
        /// </summary>
        public void Flush()
        {
            lock (_sync)
            {
                FlushAllCore();
            }
        }

        /// <summary>
        /// 关闭队列并等待后台 Writer 排空，最后 Flush 并释放文件句柄。
        /// </summary>
        public void Shutdown()
        {
            if (Interlocked.Exchange(ref _shutdown, 1) == 1)
                return;

            _queue.Writer.TryComplete();
            _flushTimer.Change(Timeout.Infinite, Timeout.Infinite);
            try
            {
                _worker.Wait(TimeSpan.FromSeconds(5));
            }
            catch (Exception ex)
            {
                Trace.TraceError($"[YF_LogWriter] 等待 Writer 退出失败: {ex.Message}");
            }

            _flushTimer.Dispose();
            lock (_sync)
            {
                FlushAllCore();
                DisposeAllCore();
            }
        }

        /// <summary>
        /// 后台循环：批量取日志、写入、定时 Flush。
        /// </summary>
        private async Task RunAsync()
        {
            DateTime lastFlush = DateTime.UtcNow;

            while (await _queue.Reader.WaitToReadAsync().ConfigureAwait(false))
            {
                int count = 0;
                while (count < MaxBatchSize && _queue.Reader.TryRead(out YF_LogEntry entry))
                {
                    try
                    {
                        lock (_sync)
                        {
                            WriteEntryCore(entry);
                        }
                    }
                    catch (Exception ex)
                    {
                        Trace.TraceError($"[YF_LogWriter] 写入失败: {ex.Message}");
                    }

                    count++;
                }

                // 定时刷盘，避免每条日志 AutoFlush 造成磁盘抖动
                if (DateTime.UtcNow - lastFlush >= FlushInterval)
                {
                    Flush();
                    lastFlush = DateTime.UtcNow;
                }

                // 没有取到记录时短暂让出线程，避免空转
                if (count == 0)
                    await Task.Delay(10).ConfigureAwait(false);
            }

            // 队列完成后排空剩余记录
            while (_queue.Reader.TryRead(out YF_LogEntry entry))
            {
                try
                {
                    lock (_sync)
                    {
                        WriteEntryCore(entry);
                    }
                }
                catch (Exception ex)
                {
                    Trace.TraceError($"[YF_LogWriter] 排空写入失败: {ex.Message}");
                }
            }

            Flush();
        }

        /// <summary>
        /// 写入单条记录；调用方必须持有 _sync。
        /// </summary>
        /// <param name="entry">日志记录</param>
        private void WriteEntryCore(YF_LogEntry entry)
        {
            // 跨日时关闭旧日期文件，避免长时间运行累积句柄
            if (entry.Timestamp.Date != _activeDate)
            {
                DisposeAllCore();
                _activeDate = entry.Timestamp.Date;
            }

            string path = BuildPath(entry);
            StreamWriter writer = GetWriter(path);

            // 文件超过 1MB 时关闭并轮转为 _1/_2...
            if (writer.BaseStream.Length > MaxFileSize)
            {
                CloseWriter(path);
                RotateFile(path);
                writer = GetWriter(path);
            }

            writer.WriteLine("<HR Size=1>");
            writer.WriteLine($"[{entry.Timestamp:HH:mm:ss.fff}]: {entry.Message}\r\n");
        }

        /// <summary>
        /// 生成日志文件路径；分类目录和日期文件与旧实现一致。
        /// </summary>
        /// <param name="entry">日志记录</param>
        /// <returns>完整文件路径</returns>
        private static string BuildPath(YF_LogEntry entry)
        {
            string directory = Path.Combine(Config.LogPath, entry.Category);
            return Path.Combine(directory, entry.Timestamp.ToString("yyyy-MM-dd") + ".htm");
        }

        /// <summary>
        /// 获取或创建指定文件的 StreamWriter；调用方必须持有 _sync。
        /// </summary>
        /// <param name="path">完整文件路径</param>
        /// <returns>可复用的写入器</returns>
        private StreamWriter GetWriter(string path)
        {
            if (_writers.TryGetValue(path, out StreamWriter? writer))
                return writer;

            string? directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);

            var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
            writer = new StreamWriter(stream, Encoding.UTF8)
            {
                // 后台批量写入，由 Flush 定时刷盘
                AutoFlush = false
            };
            _writers[path] = writer;
            return writer;
        }

        /// <summary>
        /// 关闭单个文件写入器；调用方必须持有 _sync。
        /// </summary>
        /// <param name="path">完整文件路径</param>
        private void CloseWriter(string path)
        {
            if (!_writers.Remove(path, out StreamWriter? writer))
                return;

            try
            {
                writer.Flush();
                writer.Dispose();
            }
            catch (Exception ex)
            {
                Trace.TraceError($"[YF_LogWriter] 关闭文件失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 轮转超过 1MB 的文件，保留旧实现的 _1/_2 命名。
        /// </summary>
        /// <param name="path">当前文件路径</param>
        private static void RotateFile(string path)
        {
            try
            {
                for (int i = 1; i < 1000; i++)
                {
                    string rotated = path.Replace(".htm", $"_{i}.htm");
                    if (File.Exists(rotated))
                        continue;

                    File.Move(path, rotated);
                    return;
                }
            }
            catch (Exception ex)
            {
                Trace.TraceError($"[YF_LogWriter] 轮转文件失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 刷新所有已打开文件。
        /// </summary>
        private void FlushAllCore()
        {
            foreach (StreamWriter writer in _writers.Values)
            {
                try
                {
                    writer.Flush();
                }
                catch (Exception ex)
                {
                    Trace.TraceError($"[YF_LogWriter] Flush 失败: {ex.Message}");
                }
            }
        }

        /// <summary>
        /// 释放所有已打开文件。
        /// </summary>
        private void DisposeAllCore()
        {
            foreach (string path in new List<string>(_writers.Keys))
                CloseWriter(path);
        }
    }
}
