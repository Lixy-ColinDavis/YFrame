using System.Windows;
using YFrame.Service.Abstractions;

namespace YFrame.Service;

/// <summary>
/// WPF MessageBox 对话框实现。
/// </summary>
public sealed class WpfDialogService : IDialogService
{
    /// <summary>显示错误提示。</summary>
    /// <param name="title">标题</param>
    /// <param name="message">内容</param>
    public void ShowError(string title, string message)
        => MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Error);
}
