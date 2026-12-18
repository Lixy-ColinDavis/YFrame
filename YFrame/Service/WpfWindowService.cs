using System.Windows;
using YFrame.Service.Abstractions;
using YFrame.View;

namespace YFrame.Service;

/// <summary>
/// WPF 主窗口操作实现。
/// </summary>
public sealed class WpfWindowService : IWindowService
{
    private readonly PluginManagerService _pluginManagerService;

    /// <summary>创建 WPF 窗口服务。</summary>
    /// <param name="pluginManagerService">插件管理服务</param>
    public WpfWindowService(PluginManagerService pluginManagerService)
    {
        _pluginManagerService = pluginManagerService;
    }

    /// <summary>显示主窗口并激活。</summary>
    public void ShowMainWindow()
    {
        if (Application.Current.MainWindow is not Window window)
            return;

        window.Show();
        window.WindowState = WindowState.Normal;
        window.Activate();
    }

    /// <summary>隐藏主窗口到托盘。</summary>
    public void HideMainWindow()
    {
        Application.Current.MainWindow?.Hide();
    }

    /// <summary>最小化主窗口。</summary>
    public void MinimizeMainWindow()
    {
        if (Application.Current.MainWindow is Window window)
            window.WindowState = WindowState.Minimized;
    }

    /// <summary>切换主窗口全屏状态。</summary>
    public void ToggleFullScreen()
    {
        if (Application.Current.MainWindow is MainWindow mainWindow)
            mainWindow.ToggleFullScreen();
    }

    /// <summary>关闭应用。</summary>
    public void Shutdown() => Application.Current.Shutdown();

    /// <summary>显示模态窗口。</summary>
    /// <param name="window">待显示窗口</param>
    public void ShowDialog(Window window)
    {
        window.Owner = Application.Current.MainWindow;
        window.ShowDialog();
    }

    /// <summary>显示关于窗口。</summary>
    public void ShowAboutDialog()
    {
        var window = new AboutWindow { Owner = Application.Current.MainWindow };
        window.ShowDialog();
    }

    /// <summary>显示检查更新窗口。</summary>
    public void ShowCheckUpdateDialog()
    {
        var window = new CheckUpdateWindow { Owner = Application.Current.MainWindow };
        window.ShowDialog();
    }

    /// <summary>显示插件管理器窗口。</summary>
    public void ShowPluginManagerDialog()
    {
        var window = new PluginManagerWindow(_pluginManagerService)
        {
            Owner = Application.Current.MainWindow
        };
        window.ShowDialog();
    }

    /// <summary>拖动当前窗口。</summary>
    /// <param name="source">窗口内的元素</param>
    public void DragWindow(DependencyObject source)
        => Window.GetWindow(source)?.DragMove();

    /// <summary>读取应用资源字符串。</summary>
    /// <param name="key">资源键</param>
    /// <returns>字符串资源；不存在时返回 null</returns>
    public string? FindResourceString(string key)
        => Application.Current.TryFindResource(key) as string;
}
