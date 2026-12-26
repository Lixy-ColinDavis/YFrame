using System.Windows;
using YFrame.Service.Auth;

namespace YFrame.Service.Abstractions;

/// <summary>
/// 主窗口操作抽象，隔离 Application.Current 和 Window 类型。
/// </summary>
public interface IWindowService
{
    /// <summary>显示主窗口并激活。</summary>
    void ShowMainWindow();

    /// <summary>隐藏主窗口到托盘。</summary>
    void HideMainWindow();

    /// <summary>最小化主窗口。</summary>
    void MinimizeMainWindow();

    /// <summary>切换主窗口全屏状态。</summary>
    void ToggleFullScreen();

    /// <summary>关闭应用。</summary>
    void Shutdown();

    /// <summary>以主窗口为 Owner 显示模态窗口。</summary>
    /// <param name="window">待显示窗口</param>
    void ShowDialog(Window window);

    /// <summary>显示关于窗口。</summary>
    void ShowAboutDialog();

    /// <summary>显示检查更新窗口。</summary>
    void ShowCheckUpdateDialog();

    /// <summary>显示登录窗口。</summary>
    /// <returns>登录成功返回会话；取消或关闭返回 null。</returns>
    AuthSession? ShowLoginDialog();

    /// <summary>显示启动更新确认窗口。</summary>
    /// <param name="localVersion">本地版本号。</param>
    /// <param name="newVersion">远端新版本号。</param>
    /// <returns>用户接受更新返回 true。</returns>
    bool ShowUpdatePrompt(string localVersion, string newVersion);

    /// <summary>显示插件管理器窗口。</summary>
    void ShowPluginManagerDialog();

    /// <summary>拖动当前窗口。</summary>
    /// <param name="source">窗口内的元素</param>
    void DragWindow(DependencyObject source);

    /// <summary>读取应用资源字符串。</summary>
    /// <param name="key">资源键</param>
    /// <returns>字符串资源；不存在时返回 null</returns>
    string? FindResourceString(string key);
}
