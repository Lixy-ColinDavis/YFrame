namespace YFrame.Service.Abstractions;

/// <summary>
/// 通用对话框抽象，隔离 MessageBox。
/// </summary>
public interface IDialogService
{
    /// <summary>显示错误提示。</summary>
    /// <param name="title">标题</param>
    /// <param name="message">内容</param>
    void ShowError(string title, string message);
}
