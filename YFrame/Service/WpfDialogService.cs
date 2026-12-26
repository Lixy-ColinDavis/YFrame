using System.Windows;
using YFrame.Service.Abstractions;
using YFrame.View;

namespace YFrame.Service;

/// <summary>
/// WPF 对话框实现：错误提示仍使用 MessageBox，确认与信息提示复用主题化弹窗。
/// </summary>
public sealed class WpfDialogService : IDialogService
{
    /// <summary>显示错误提示。</summary>
    /// <param name="title">标题。</param>
    /// <param name="message">内容。</param>
    public void ShowError(string title, string message)
        => MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Error);

    /// <summary>显示主题化信息提示。</summary>
    /// <param name="title">标题。</param>
    /// <param name="message">内容。</param>
    public void ShowInfo(string title, string message)
        => ThemedDialogWindow.ShowInfo(Application.Current.MainWindow, title, message);

    /// <summary>显示主题化确认对话框。</summary>
    /// <param name="title">标题。</param>
    /// <param name="message">内容。</param>
    /// <param name="confirmText">确认按钮文本。</param>
    /// <returns>用户确认返回 true。</returns>
    public bool Confirm(string title, string message, string confirmText)
        => ThemedDialogWindow.ShowConfirm(
            Application.Current.MainWindow,
            title,
            message,
            confirmText);
}
