using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using YFrame.Service;

namespace YFrame.View;

/// <summary>
/// 检查更新窗口：
/// 打开后自动检查远端版本；已是最新版时提供「强制更新」按钮，
/// 点击后以强制增量方式启动更新器；发现新版本时提供「立即更新」按钮。
/// </summary>
public partial class CheckUpdateWindow : Window
{
    private readonly string _localVersion;

    /// <summary>
    /// 创建检查更新窗口。
    /// </summary>
    public CheckUpdateWindow()
    {
        InitializeComponent();

        // 本地版本取自程序集版本（与 App 启动更新检查保持一致，取主.次.修订三段）
        _localVersion = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.0.0";
        CurrentVersionText.Text = $"当前 {_localVersion}";
        NewVersionText.Text = "最新版本 --";

        Loaded += async (_, _) => await CheckAsync();
    }

    /// <summary>执行远端版本检查并刷新界面状态。</summary>
    private async Task CheckAsync()
    {
        SetCheckingState();
        try
        {
            var result = await UpdateService.CheckAsync(_localVersion);
            if (result == null)
            {
                SetFailedState("检查更新失败：无法获取远端版本信息，请稍后重试。");
                return;
            }

            NewVersionText.Text = $"最新版本 {result.CurrentVersion}";

            if (result.ShouldPrompt)
            {
                // 发现新版本：走正常更新流程（增量优先）
                SetUpdateAvailableState($"发现新版本 {result.CurrentVersion}，是否立即更新？");
            }
            else
            {
                // 已是最新版本：提供强制增量更新入口
                SetUpToDateState($"当前已是最新版本 {result.CurrentVersion}。如需重新应用增量更新，可点击「强制更新」。");
            }
        }
        catch
        {
            SetFailedState("检查更新失败：发生未知错误，请稍后重试。");
        }
    }

    /// <summary>将界面切换为「检查中」状态。</summary>
    private void SetCheckingState()
    {
        StatusText.Text = "正在检查更新...";
        ForceUpdateButton.Visibility = Visibility.Collapsed;
        UpdateButton.Visibility = Visibility.Collapsed;
        CloseOnlyButton.Visibility = Visibility.Visible;
    }

    /// <summary>将界面切换为「已是最新」状态，显示强制更新按钮。</summary>
    /// <param name="message">状态提示文本</param>
    private void SetUpToDateState(string message)
    {
        StatusText.Text = message;
        ForceUpdateButton.Visibility = Visibility.Visible;
        UpdateButton.Visibility = Visibility.Collapsed;
        CloseOnlyButton.Visibility = Visibility.Visible;
    }

    /// <summary>将界面切换为「发现新版本」状态，显示立即更新按钮。</summary>
    /// <param name="message">状态提示文本</param>
    private void SetUpdateAvailableState(string message)
    {
        StatusText.Text = message;
        ForceUpdateButton.Visibility = Visibility.Collapsed;
        UpdateButton.Visibility = Visibility.Visible;
        CloseOnlyButton.Visibility = Visibility.Visible;
    }

    /// <summary>将界面切换为「检查失败」状态。</summary>
    /// <param name="message">失败提示文本</param>
    private void SetFailedState(string message)
    {
        StatusText.Text = message;
        ForceUpdateButton.Visibility = Visibility.Collapsed;
        UpdateButton.Visibility = Visibility.Collapsed;
        CloseOnlyButton.Visibility = Visibility.Visible;
    }

    /// <summary>启动更新器，成功后关闭主程序交由更新器接替。</summary>
    /// <param name="force">是否强制增量更新</param>
    private void StartUpdater(bool force)
    {
        if (UpdateService.TryStartUpdater(out string error, force))
        {
            // 更新器启动后需要等待主程序退出以释放文件，这里关闭整个应用
            Application.Current.Shutdown();
            return;
        }

        MessageBox.Show(
            $"无法启动更新程序：\n{error}",
            "YFrame 更新",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
    }

    /// <summary>点击「立即更新」：以正常增量方式启动更新器。</summary>
    private void UpdateButton_Click(object sender, RoutedEventArgs e)
    {
        StartUpdater(force: false);
    }

    /// <summary>点击「强制更新」：以强制增量方式启动更新器。</summary>
    private void ForceUpdateButton_Click(object sender, RoutedEventArgs e)
    {
        StartUpdater(force: true);
    }

    /// <summary>点击「关闭」。</summary>
    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
