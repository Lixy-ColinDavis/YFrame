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

    /// <summary>显示信息提示。</summary>
    /// <param name="title">标题。</param>
    /// <param name="message">内容。</param>
    void ShowInfo(string title, string message);

    /// <summary>显示确认对话框。</summary>
    /// <param name="title">标题。</param>
    /// <param name="message">内容。</param>
    /// <param name="confirmText">确认按钮文本。</param>
    /// <returns>用户确认返回 true。</returns>
    bool Confirm(string title, string message, string confirmText);
}
