using System.Windows;
using YFrame.Service.Abstractions;

namespace YFrame.Service;

/// <summary>
/// WPF 剪贴板服务实现。
/// </summary>
public sealed class WpfClipboardService : IClipboardService
{
    /// <summary>把文本复制到剪贴板。</summary>
    /// <param name="text">待复制的文本。</param>
    public void SetText(string text)
        => Clipboard.SetText(text);
}
