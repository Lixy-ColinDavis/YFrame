using Microsoft.Win32;
using YFrame.Service.Abstractions;

namespace YFrame.Service;

/// <summary>
/// WPF 文件选择对话框服务实现。
/// </summary>
public sealed class WpfFileDialogService : IFileDialogService
{
    /// <summary>打开单文件选择对话框。</summary>
    /// <param name="title">对话框标题。</param>
    /// <param name="filter">文件过滤条件。</param>
    /// <returns>选中的文件路径；取消时返回 null。</returns>
    public string? ShowOpenFile(string title, string filter)
    {
        var dialog = new OpenFileDialog
        {
            Title = title,
            Filter = filter,
            CheckFileExists = true,
            Multiselect = false
        };

        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}
