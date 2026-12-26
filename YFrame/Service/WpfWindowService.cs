using System;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using YFrame.Service.Abstractions;
using YFrame.Service.Auth;
using YFrame.View;
using YFrame.ViewModel;

namespace YFrame.Service;

/// <summary>
/// WPF 主窗口操作实现。窗口所需 ViewModel 由 DI 容器解析，避免 View 自行创建业务对象。
/// </summary>
public sealed class WpfWindowService : IWindowService
{
    private readonly IServiceProvider _serviceProvider;

    /// <summary>创建 WPF 窗口服务。</summary>
    /// <param name="serviceProvider">依赖注入容器。</param>
    public WpfWindowService(IServiceProvider serviceProvider)
    {
        _serviceProvider = serviceProvider;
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
    /// <param name="window">待显示窗口。</param>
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
        CheckUpdateViewModel viewModel = _serviceProvider.GetRequiredService<CheckUpdateViewModel>();
        var window = new CheckUpdateWindow(viewModel)
        {
            Owner = Application.Current.MainWindow
        };
        window.ShowDialog();
    }

    /// <summary>显示登录窗口。</summary>
    /// <returns>登录成功返回会话；取消或关闭返回 null。</returns>
    public AuthSession? ShowLoginDialog()
    {
        LoginViewModel viewModel = _serviceProvider.GetRequiredService<LoginViewModel>();
        var window = new LoginWindow(viewModel)
        {
            Owner = Application.Current.MainWindow
        };

        return window.ShowDialog() == true ? window.Session : null;
    }

    /// <summary>显示启动更新确认窗口。</summary>
    /// <param name="localVersion">本地版本号。</param>
    /// <param name="newVersion">远端新版本号。</param>
    /// <returns>用户接受更新返回 true。</returns>
    public bool ShowUpdatePrompt(string localVersion, string newVersion)
    {
        var prompt = new UpdatePromptWindow(localVersion, newVersion);
        return prompt.ShowDialog() == true && prompt.UpdateAccepted;
    }

    /// <summary>显示插件管理器窗口。</summary>
    public void ShowPluginManagerDialog()
    {
        PluginManagerViewModel viewModel = _serviceProvider.GetRequiredService<PluginManagerViewModel>();
        var window = new PluginManagerWindow(viewModel)
        {
            Owner = Application.Current.MainWindow
        };
        window.ShowDialog();
    }

    /// <summary>拖动当前窗口。</summary>
    /// <param name="source">窗口内的元素。</param>
    public void DragWindow(DependencyObject source)
        => Window.GetWindow(source)?.DragMove();

    /// <summary>读取应用资源字符串。</summary>
    /// <param name="key">资源键。</param>
    /// <returns>字符串资源；不存在时返回 null。</returns>
    public string? FindResourceString(string key)
        => Application.Current.TryFindResource(key) as string;
}
