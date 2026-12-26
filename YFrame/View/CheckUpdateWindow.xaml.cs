using System;
using System.Threading.Tasks;
using System.Windows;
using YFrame.ViewModel;

namespace YFrame.View;

/// <summary>
/// 检查更新窗口。View 只负责窗口生命周期和关闭按钮，版本检查与更新状态在 CheckUpdateViewModel。
/// </summary>
public partial class CheckUpdateWindow : Window
{
    private readonly CheckUpdateViewModel _viewModel;

    /// <summary>创建检查更新窗口。</summary>
    /// <param name="viewModel">检查更新 ViewModel。</param>
    public CheckUpdateWindow(CheckUpdateViewModel viewModel)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        InitializeComponent();
        DataContext = _viewModel;
    }

    /// <summary>窗口加载后开始检查远端版本。</summary>
    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        await _viewModel.CheckAsync();
    }

    /// <summary>点击关闭按钮。</summary>
    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
