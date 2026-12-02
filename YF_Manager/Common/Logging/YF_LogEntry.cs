using System;

namespace YF_Manager
{
    /// <summary>
    /// 一条待落盘的日志记录。
    /// Category 对应日志目录（InfoLog/DebugLog/ErrorLog/CommandLog/TcpLog/InterceptorsLog），
    /// Message 已经是最终写入文件的完整文本，后台 Writer 不再改变其内容。
    /// </summary>
    public readonly record struct YF_LogEntry(
        DateTime Timestamp,
        string Category,
        string Message);
}
