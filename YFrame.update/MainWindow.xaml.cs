using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using YFrame.Common;
using YFrame.Update.Models;
using YFrame.Update.Services;

namespace YFrame.Update;

/// <summary>
/// 更新窗口：启动后自动执行更新，不提供操作按钮，只显示进度和结果。
/// </summary>
public partial class MainWindow : Window
{
    private bool _started;
    private readonly UpdateLogger _logger = new(AppContext.BaseDirectory);

    /// <summary>初始化窗口并绑定自动启动事件。</summary>
    public MainWindow()
    {
        InitializeComponent();
        Loaded += Window_Loaded;
        _logger.Info($"更新窗口已打开；日志={_logger.FilePath}");
    }

    /// <summary>
    /// 解析当前签名环境：优先 --env，其次 Config/config.conf 的 Env，缺省 uat。
    /// </summary>
    private static string ResolveEnvironment()
    {
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], "--env", StringComparison.OrdinalIgnoreCase) &&
                i + 1 < args.Length)
            {
                return Cos_UpdateDefaults.NormalizeEnv(args[i + 1]);
            }

            const string prefix = "--env=";
            if (args[i].StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return Cos_UpdateDefaults.NormalizeEnv(args[i].Substring(prefix.Length));
        }

        try
        {
            string configPath = Path.Combine(AppContext.BaseDirectory, "Config", "config.conf");
            if (File.Exists(configPath))
            {
                foreach (string line in File.ReadAllLines(configPath))
                {
                    string text = line.Trim();
                    if (text.StartsWith("#", StringComparison.Ordinal) || !text.Contains('='))
                        continue;

                    int index = text.IndexOf('=');
                    string key = text[..index].Trim();
                    string value = text[(index + 1)..].Trim().Trim('"');
                    if (key.Equals("Env", StringComparison.OrdinalIgnoreCase))
                        return Cos_UpdateDefaults.NormalizeEnv(value);
                }
            }
        }
        catch
        {
            // 配置读取失败时回退 UAT
        }

        return Cos_UpdateDefaults.DefaultEnv;
    }

    /// <summary>
    /// 解析启动参数 --manifest；没有参数时按环境读取 Config/config.conf 的 UpdateBaseUrl。
    /// </summary>
    /// <param name="environment">已解析的签名环境</param>
    private static string ResolveManifestUrl(string environment)
    {
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], "--manifest", StringComparison.OrdinalIgnoreCase) &&
                i + 1 < args.Length)
            {
                return args[i + 1];
            }

            const string prefix = "--manifest=";
            if (args[i].StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return args[i].Substring(prefix.Length);
        }

        try
        {
            string configPath = Path.Combine(AppContext.BaseDirectory, "Config", "config.conf");
            if (File.Exists(configPath))
            {
                string baseUrl = Cos_UpdateDefaults.BaseUrl;
                foreach (string line in File.ReadAllLines(configPath))
                {
                    string text = line.Trim();
                    if (text.StartsWith("#", StringComparison.Ordinal) || !text.Contains('='))
                        continue;

                    int index = text.IndexOf('=');
                    string key = text[..index].Trim();
                    string value = text[(index + 1)..].Trim().Trim('"');
                    if (key.Equals("UpdateBaseUrl", StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrWhiteSpace(value))
                        baseUrl = value.TrimEnd('/');
                }

                return $"{baseUrl}/{environment}/YF_Version.json";
            }
        }
        catch
        {
            // 配置读取失败时回退到共享默认地址
        }

        return Cos_UpdateDefaults.ManifestUrl(environment);
    }

    /// <summary>
    /// 解析启动参数 --force；存在该参数时表示强制增量更新（即使本地已是最新版）。
    /// </summary>
    private static bool ResolveForce()
    {
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], "--force", StringComparison.OrdinalIgnoreCase))
                return true;

            const string prefix = "--force=";
            if (args[i].StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                bool.TryParse(args[i].Substring(prefix.Length), out bool value))
                return value;
        }

        return false;
    }

    /// <summary>窗口显示后自动开始更新。</summary>
    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (_started) return;
        _started = true;

        try
        {
            string environment = ResolveEnvironment();
            bool force = ResolveForce();
            var runner = new UpdateRunner(
                manifestUrl: ResolveManifestUrl(environment),
                environment: environment,
                force: force,
                logger: _logger);
            var progress = new Progress<UpdateProgress>(item =>
            {
                UpdateProgressBar.Value = item.Percent;
                PercentText.Text = $"{item.Percent:0}%";
                StatusText.Text = item.Status;
                DetailText.Text = item.Detail;
            });

            UpdateResult result = await Task.Run(() => runner.RunAsync(progress));
            if (result.AlreadyCurrent)
            {
                _logger.Info("本地已是最新版本，准备重启 YFrame。");
                StatusText.Text = "已是最新版本";
                DetailText.Text = "无需更新，正在启动 YFrame...";
            }
            else
            {
                _logger.Info($"更新完成；目标版本={result.CurrentVersion}；备份已清理={string.IsNullOrEmpty(result.BackupDirectory)}");
                StatusText.Text = "更新完成";
                DetailText.Text = $"已更新到 {result.CurrentVersion}，备份目录已清理，3 秒后重启 YFrame...";
                VersionText.Text = string.IsNullOrEmpty(result.BackupDirectory)
                    ? $"目标版本：{result.CurrentVersion}"
                    : $"目标版本：{result.CurrentVersion}    备份目录：{result.BackupDirectory}";
            }

            // 给用户 3 秒查看完成状态，再启动主程序
            await Task.Delay(3000);
            runner.StartMainApp();
            _logger.Info("YFrame 已启动，更新器即将退出。");
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            _logger.Error("更新失败", ex);
            StatusText.Text = "更新失败";
            DetailText.Text = $"{ex.Message}{Environment.NewLine}日志：{_logger.FilePath}";
            UpdateProgressBar.Value = 0;
            PercentText.Text = "--";
            CloseButton.IsEnabled = true;
        }
    }

    /// <summary>拖动标题栏移动窗口；关闭按钮区域不触发拖动。</summary>
    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;
        if (IsInsideButton(e.OriginalSource as DependencyObject)) return;
        DragMove();
    }

    /// <summary>判断事件源是否位于按钮内部。</summary>
    private static bool IsInsideButton(DependencyObject? source)
    {
        while (source != null)
        {
            if (source is System.Windows.Controls.Button) return true;
            source = source is Visual
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }
        return false;
    }

    /// <summary>失败后允许用户关闭更新窗口。</summary>
    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}
