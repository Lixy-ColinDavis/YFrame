using Castle.DynamicProxy;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;
using System.Configuration;
using System.Data;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using YF_Manager;
using YFrame.Service;
using YFrame.Service.Abstractions;
using YFrame.Service.Security;
using YFrame.Service.Telemetry;
using YFrame.View;
using YFrame.View.PluginHost;
using YFrame.View.Toolbox;

namespace YFrame
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// 通过 OnStartup 构建 DI 容器并启动主窗口
    /// 支持 --uninstall 命令行参数以执行卸载流程
    /// </summary>
    public partial class App : Application
    {
        public static YF_Manager_Log logger = new YF_Manager_Log("App", "Interaction App");

        /// <summary>单实例互斥锁名称；同一用户会话只允许一个 YFrame 实例。</summary>
        private const string SingleInstanceMutexName = "YFrame.SingleInstance";

        /// <summary>持有单实例互斥锁；进程退出前保持存活。</summary>
        private static Mutex? _singleInstanceMutex;

        /// <summary>
        /// 应用启动入口：处理 --uninstall、单实例检查、更新检查，然后构建 DI 容器启动主窗口。
        /// </summary>
        protected override async void OnStartup(StartupEventArgs e)
        {
            // 控制面板卸载时传入 --uninstall 参数
            if (e.Args.Length > 0 && (e.Args.Contains("--uninstall") || e.Args.Contains("-uninstall")))
            {
                HandleUninstall(e.Args);
                Shutdown();
                return;
            }

            // 调用父类 OnStartup，确保 WPF 标准行为执行
            base.OnStartup(e);

            // 单实例检查必须早于日志、配置、更新检查和主窗口创建
            if (!TryAcquireSingleInstance())
            {
                // 第二个进程不再创建窗口，直接激活已有实例后退出
                ActivateExistingInstance();
                Shutdown();
                return;
            }

            // 更新检查期间还没有主窗口，避免 WPF 因“最后一个窗口关闭”提前退出
            ShutdownMode = ShutdownMode.OnExplicitShutdown;

            // 初始化静态 logger（供 LogInterceptor 等底层组件使用）
            YF_Manager_Main.logger = new YF_Manager_Log("主控类", "YF_Manager");

            // 安装/更新包可能携带一次性引导密钥；首次启动自动转 DPAPI
            SecretBootstrapMigrator.TryProvision();

            // APM 默认开启；Endpoint 固定，Token 从 DPAPI 读取
            TelemetryService.Initialize();
            DispatcherUnhandledException += OnDispatcherUnhandledException;
            using Activity? startupActivity = TelemetryService.StartActivity("app.startup");

            // 更新器自身若已被新版本替换，先在这里接替，再做远端版本检查。
            // 接替失败不能阻断启动：这里整体 try/catch，避免 async void 把异常抛到
            // SynchronizationContext 导致 WPF 直接崩溃。
            try
            {
                await ApplyPendingUpdaterAsync();
            }
            catch (Exception ex)
            {
                YF_Manager_Main.logger?.ErrorInfo("OnStartup", "更新器接替异常: " + ex.Message);
            }

            // 恢复上次选择的主题（在创建主窗口前应用，避免启动时闪回默认主题）
            ApplySavedTheme();

            // 更新检查必须先于主窗口创建；失败或用户选择不更新时继续正常启动
            bool continueStartup = await CheckForUpdatesAsync();
            if (!continueStartup)
            {
                Shutdown();
                return;
            }

            // 构建 DI 容器
            var services = new ServiceCollection();
            ConfigureServices(services);
            ServiceProvider provider = services.BuildServiceProvider();

            // 设置全局 DI 持有者，供插件和底层库解析
            // 兼容旧插件：保留全局 Provider，但宿主内部不再使用
            // YF_Di.Provider = provider;

            // 从 DI 容器获取主窗口（ViewModel 通过属性注入已完成初始化）
            var mainWindow = provider.GetRequiredService<MainWindow>();
            ShutdownMode = ShutdownMode.OnLastWindowClose;
            mainWindow.Show();
        }

        /// <summary>是否成功持有单实例互斥锁。</summary>
        private static bool _ownsSingleInstance;

        /// <summary>
        /// 尝试获取单实例互斥锁；已有实例运行时返回 false。
        /// 进程异常退出留下的 abandoned mutex 允许当前进程接管。
        /// </summary>
        private static bool TryAcquireSingleInstance()
        {
            try
            {
                _singleInstanceMutex = new Mutex(false, SingleInstanceMutexName);
                try
                {
                    if (!_singleInstanceMutex.WaitOne(0, false))
                        return false;

                    _ownsSingleInstance = true;
                    return true;
                }
                catch (AbandonedMutexException)
                {
                    // 上一个实例异常退出，当前进程成为新的持有者
                    _ownsSingleInstance = true;
                    return true;
                }
            }
            catch (Exception ex)
            {
                // 互斥锁不可用时不应阻断主程序启动
                Debug.WriteLine($"[App] 单实例锁初始化失败: {ex.Message}");
                return true;
            }
        }

        /// <summary>激活已经运行的 YFrame 主窗口，避免第二个进程残留。</summary>
        private static void ActivateExistingInstance()
        {
            Process[] processes = Process.GetProcessesByName(Process.GetCurrentProcess().ProcessName);
            try
            {
                foreach (Process process in processes)
                {
                    if (process.Id == Environment.ProcessId || process.MainWindowHandle == IntPtr.Zero)
                        continue;

                    // 恢复被最小化的窗口并切到前台
                    ShowWindowAsync(process.MainWindowHandle, SW_RESTORE);
                    SetForegroundWindow(process.MainWindowHandle);
                    break;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[App] 激活已有实例失败: {ex.Message}");
            }
            finally
            {
                foreach (Process process in processes)
                    process.Dispose();
            }
        }

        /// <summary>显示窗口并恢复其原始大小。</summary>
        private const int SW_RESTORE = 9;

        [DllImport("user32.dll")]
        private static extern bool ShowWindowAsync(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        /// <summary>记录 WPF 派发线程未处理异常，不改变原始崩溃行为。</summary>
        private static void OnDispatcherUnhandledException(
            object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
        {
            TelemetryService.TrackException(e.Exception, "dispatcher.unhandled");
        }

        /// <summary>进程退出时释放单实例锁和 APM 资源。</summary>
        protected override void OnExit(ExitEventArgs e)
        {
            try
            {
                TelemetryService.Shutdown();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[App] 关闭 APM 失败: {ex.Message}");
            }

            // 排空日志队列并关闭后台 Writer，避免正常退出时丢失最后一批日志
            try
            {
                YF_Manager_Log.Shutdown();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[App] 关闭日志 Writer 失败: {ex.Message}");
            }

            try
            {
                if (_singleInstanceMutex != null)
                {
                    if (_ownsSingleInstance)
                        _singleInstanceMutex.ReleaseMutex();

                    _singleInstanceMutex.Dispose();
                    _singleInstanceMutex = null;
                    _ownsSingleInstance = false;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[App] 释放单实例锁失败: {ex.Message}");
            }

            base.OnExit(e);
        }

        /// <summary>
        /// 将更新器留下的 YFrame.update.new.exe 接替为正式 YFrame.update.exe。
        /// 文件被旧更新器短暂占用时重试；失败不阻断 YFrame 启动，下次启动继续尝试。
        /// </summary>
        private static async Task ApplyPendingUpdaterAsync()
        {
            string pendingPath = Path.Combine(AppContext.BaseDirectory, "YFrame.update.new.exe");
            if (!File.Exists(pendingPath) || new FileInfo(pendingPath).Length == 0)
                return;

            string targetPath = Path.Combine(AppContext.BaseDirectory, "YFrame.update.exe");
            for (int attempt = 0; attempt < 20; attempt++)
            {
                try
                {
                    // overwrite=true 会直接替换旧更新器；旧更新器已退出时可用
                    File.Move(pendingPath, targetPath, overwrite: true);
                    YF_Manager_Main.logger.LogInfo($"已接替更新器：{targetPath}");
                    return;
                }
                catch (Exception ex)
                {
                    if (attempt == 19)
                    {
                        YF_Manager_Main.logger.ErrorInfo("ApplyPendingUpdater",
                            $"更新器接替失败：{ex.Message}");
                        return;
                    }

                    await Task.Delay(250);
                }
            }
        }

        /// <summary>
        /// 检查远端版本并按规则提示更新。
        /// </summary>
        /// <returns>true 表示继续启动主窗口；false 表示已经启动更新程序并应关闭自身</returns>
        private static async Task<bool> CheckForUpdatesAsync()
        {
            try
            {
                string localVersion = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.0.0";
                var update = await UpdateService.CheckAsync(localVersion);
                if (update == null || !update.ShouldPrompt)
                    return true;

                var prompt = new UpdatePromptWindow(localVersion, update.CurrentVersion);
                bool accepted = prompt.ShowDialog() == true && prompt.UpdateAccepted;
                if (accepted)
                {
                    if (UpdateService.TryStartUpdater(out string error))
                        return false;

                    MessageBox.Show(
                        $"无法启动更新程序：\n{error}",
                        "YFrame 更新",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    return true;
                }

                // 用户选择“不更新”：记录远端版本和三天截止时间
                UpdateService.SaveSkip(update.CurrentVersion);
                return true;
            }
            catch (Exception ex)
            {
                // 更新流程异常不能阻断主程序启动
                YF_Manager_Main.logger.ErrorInfo("CheckForUpdatesAsync", ex.Message);
                return true;
            }
        }

        /// <summary>
        /// 支持的主题名（与 Common/Themes 下的资源文件名一致）
        /// </summary>
        private static readonly string[] SupportedThemes =
        {
            "NightTechTheme", "CloudWhiteTheme", "RetroTerminalTheme", "GlassTheme"
        };

        /// <summary>
        /// 从本地配置读取上次选择的主题并应用；配置缺失或主题名非法时保持默认主题
        /// </summary>
        private static void ApplySavedTheme()
        {
            try
            {
                string saved = Config.Theme;
                if (string.IsNullOrWhiteSpace(saved))
                    return;

                // 兼容旧版主题文件名，避免历史配置导致启动回退
                string themeName = Path.GetFileNameWithoutExtension(saved.Trim());
                themeName = themeName switch
                {
                    "DarkGrayTheme" => "NightTechTheme",
                    "CreamWhiteTheme" => "CloudWhiteTheme",
                    "LightBlueTheme" => "GlassTheme",
                    "GreenWhiteTheme" => "RetroTerminalTheme",
                    _ => themeName
                };

                if (Array.IndexOf(SupportedThemes, themeName) < 0)
                {
                    YF_Manager_Main.logger.LogInfo("启动恢复主题失败：未知主题 " + saved);
                    return;
                }

                ChangeTheme($"Common/Themes/{themeName}.xaml");
                YF_Manager_Main.logger.LogInfo("启动恢复主题：" + themeName);
            }
            catch (Exception ex)
            {
                // 主题恢复失败不应阻断启动，回退到 App.xaml 中的默认主题
                YF_Manager_Main.logger.ErrorInfo("ApplySavedTheme", ex.Message);
            }
        }

        /// <summary>
        /// 注册所有服务到 DI 容器
        /// </summary>
        private static void ConfigureServices(ServiceCollection services)
        {
            // ===== YF_Manager 层：AOP 单例服务（为保持插件兼容性） =====
            // 注册服务
            services.AddSingleton(_ =>
            {
                var messenger = new ProxyGenerator()
                    .CreateClassProxy<YF_Messenger>(new LogInterceptor());
                YF_Messenger.SetInstance(messenger);
                return messenger;
            });
            services.AddSingleton(_ => YF_FileHelper.Instance);
            services.AddSingleton<YF_Manager_Log>(sp =>
                new YF_Manager_Log("主框架", "YF_Frame", sp.GetRequiredService<YF_FileHelper>()));

            // 插件管理器服务：由 DI 容器创建 AOP 代理，生命周期归容器
            services.AddSingleton(_ => new ProxyGenerator()
                .CreateClassProxy<PluginManagerService>(new LogInterceptor()));

            // ===== YFrame 层：非 AOP 服务（直接构造函数注入） =====
            services.AddSingleton(sp => new LogService(
                sp.GetRequiredService<YF_Manager_Log>(),
                sp.GetRequiredService<YF_Messenger>()
            ));

            // PluginCatalog：无 UI 的插件元数据扫描
            services.AddSingleton(sp => new PluginCatalog(
                sp.GetRequiredService<YF_Manager_Log>()));

            // PluginService：只依赖元数据目录，不依赖 UserControl/Grid
            services.AddSingleton(sp => new PluginService(
                sp.GetRequiredService<YF_Manager_Log>(),
                sp.GetRequiredService<YF_Messenger>(),
                sp.GetRequiredService<PluginCatalog>()
            ));

            // WPF 插件视图工厂：只有 View 层使用，负责创建 UserControl
            services.AddSingleton(sp => new WpfPluginViewFactory(
                sp.GetRequiredService<YF_Manager_Log>(),
                (pluginId, evt) => sp.GetRequiredService<PluginService>()
                    .HandlePluginCallback(pluginId, evt)
            ));

            // HotkeyService：AOP 代理
            services.AddSingleton(_ =>
                new ProxyGenerator().CreateClassProxy<HotkeyService>(new LogInterceptor())
            );

            // TrayIconService：AOP 代理
            services.AddSingleton(_ =>
                new ProxyGenerator().CreateClassProxy<TrayIconService>(new LogInterceptor())
            );

            // WPF 工具箱视图工厂：只有 View 层使用；ViewModel 只依赖 IToolboxCatalog
            services.AddSingleton<WpfToolboxViewFactory>();
            services.AddSingleton<IToolboxCatalog>(
                sp => sp.GetRequiredService<WpfToolboxViewFactory>());

            // UI 服务：隔离 Application.Current、Window 和 MessageBox，便于 ViewModel 测试
            services.AddSingleton<IUiDispatcher, WpfUiDispatcher>();
            services.AddSingleton<IWindowService>(sp => new WpfWindowService(
                sp.GetRequiredService<PluginManagerService>()));
            services.AddSingleton<IDialogService, WpfDialogService>();

            // ===== MainWindowViewModel：构造函数注入 + AOP 代理 =====
            services.AddSingleton(sp =>
            {
                return new ProxyGenerator().CreateClassProxy<MainWindowViewModel>(
                    new ProxyGenerationOptions(),
                    new object[]
                    {
                        sp.GetRequiredService<YF_Manager_Log>(),
                        sp.GetRequiredService<LogService>(),
                        sp.GetRequiredService<PluginService>(),
                        sp.GetRequiredService<PluginCatalog>(),
                        sp.GetRequiredService<HotkeyService>(),
                        sp.GetRequiredService<TrayIconService>(),
                        sp.GetRequiredService<YF_Messenger>(),
                        sp.GetRequiredService<YF_FileHelper>(),
                        sp.GetRequiredService<IToolboxCatalog>(),
                        sp.GetRequiredService<IUiDispatcher>(),
                        sp.GetRequiredService<IWindowService>()
                    },
                    new LogInterceptor());
            });

            // ===== MainWindow：通过构造函数注入 ViewModel =====
            services.AddSingleton(sp =>
            {
                var vm = sp.GetRequiredService<MainWindowViewModel>();
                var hotkeyService = sp.GetRequiredService<HotkeyService>();
                var trayIconService = sp.GetRequiredService<TrayIconService>();
                var pluginService = sp.GetRequiredService<PluginService>();
                var pluginViewFactory = sp.GetRequiredService<WpfPluginViewFactory>();
                var toolboxService = sp.GetRequiredService<WpfToolboxViewFactory>();
                return new MainWindow(
                    vm,
                    hotkeyService,
                    trayIconService,
                    pluginService,
                    pluginViewFactory,
                    toolboxService);
            });
        }

        /// <summary>
        /// 切换语言
        /// </summary>
        /// <param name="lang">zh / en</param>
        public static void ChangeLanguage(string lang)
        {
            try
            {
                var dict = new ResourceDictionary();
                dict.Source = lang switch
                {
                    "en" => new Uri("Common/Language/en-US.xaml", UriKind.Relative),
                    _ => new Uri("Common/Language/zh-CN.xaml", UriKind.Relative)
                };

                // 移除旧的语言资源
                var oldDict = Current.Resources.MergedDictionaries
                    .FirstOrDefault(d => d.Source?.ToString().Contains("en-US") == true);
                if (oldDict == null)
                    oldDict = Current.Resources.MergedDictionaries
                        .FirstOrDefault(d => d.Source?.ToString().Contains("zh-CN") == true);
                if (oldDict != null)
                    Current.Resources.MergedDictionaries.Remove(oldDict);

                // 添加新语言资源
                Current.Resources.MergedDictionaries.Add(dict);
            }
            catch (Exception ex)
            {
                logger.ErrorInfo("ChangeLanguage", ex.Message);
            }
        }

        /// <summary>
        /// 切换主题
        /// </summary>
        /// <param name="themePath">主题文件相对路径，如 "Common/Themes/NightTechTheme.xaml"</param>
        public static void ChangeTheme(string themePath)
        {
            try
            {
                // 移除旧的主题资源（仅匹配 /Themes/*Theme.xaml，避免误删 ControlStyles.xaml）
                var merged = Application.Current.Resources.MergedDictionaries;                int oldIndex = -1;
                for (int i = 0; i < merged.Count; i++)
                {
                    var src = merged[i].Source?.ToString();
                    if (src != null && src.Contains("/Themes/") && src.EndsWith("Theme.xaml"))
                    {
                        oldIndex = i;
                        break;
                    }
                }
                if (oldIndex >= 0)
                    merged.RemoveAt(oldIndex);

                // 在原位置插入新主题，保持 MergedDictionaries 顺序不变
                var newTheme = new ResourceDictionary { Source = new Uri(themePath, UriKind.Relative) };
                merged.Insert(oldIndex >= 0 ? oldIndex : 0, newTheme);
            }
            catch (Exception ex)
            {
                logger.ErrorInfo("ChangeTheme", ex.Message);
                MessageBox.Show($"主题切换失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// 处理 --uninstall 命令行参数：执行卸载流程
        /// </summary>
        /// <param name="args">命令行参数数组</param>
        private static void HandleUninstall(string[] args)
        {
            // 获取当前可执行文件所在目录作为安装路径
            var installPath = AppDomain.CurrentDomain.BaseDirectory;
            var exePath = Path.Combine(installPath, "YFrame.exe");
            bool isQuiet = args.Contains("--quiet") || args.Contains("-quiet");

            try
            {
                // 确认卸载（非静默模式时弹窗询问）
                if (!isQuiet)
                {
                    var result = MessageBox.Show(
                        "确定要卸载 YFrame 工具集吗？\n\n这将删除所有框架文件。\n安装的插件将保留在配置目录中。",
                        "YFrame 卸载",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Question,
                        MessageBoxResult.No);

                    if (result != MessageBoxResult.Yes)
                    {
                        MessageBox.Show("已取消卸载。", "YFrame 卸载", MessageBoxButton.OK, MessageBoxImage.Information);
                        return;
                    }
                }

                // 删除桌面快捷方式
                var desktopPath = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                var desktopShortcut = Path.Combine(desktopPath, "YFrame 工具集.lnk");
                if (File.Exists(desktopShortcut))
                    File.Delete(desktopShortcut);

                // 删除开始菜单项
                var startMenuPath = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
                var appStartMenuDir = Path.Combine(startMenuPath, "YFrame");
                if (Directory.Exists(appStartMenuDir))
                    Directory.Delete(appStartMenuDir, true);

                // 删除注册表卸载信息
                try
                {
                    using var parentKey = Registry.CurrentUser.OpenSubKey(
                        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", writable: true);
                    parentKey?.DeleteSubKey("YFrame", throwOnMissingSubKey: false);
                }
                catch (Exception ex)
                {
                    // 卸载阶段注册表可能已被系统或其他卸载器删除；
                    // 这里不阻断卸载，仅记录调试信息。
                    System.Diagnostics.Debug.WriteLine(
                        "[YFrame.Uninstall] 删除卸载注册表失败: " + ex.Message);
                }

                // 删除安装目录（延迟删除：创建一个临时批处理脚本来自删除）
                // 因为当前 exe 正在运行，无法直接删除自身目录

                // 安全校验：拒绝卸载到系统盘根目录，避免 rmdir 灾难性删除
                string installRoot = Path.GetFullPath(installPath).TrimEnd('\\');
                string systemRoot = Path.GetPathRoot(Environment.SystemDirectory)?.TrimEnd('\\') ?? "";
                if (string.Equals(installRoot, systemRoot, StringComparison.OrdinalIgnoreCase))
                {
                    if (!isQuiet)
                        MessageBox.Show("拒绝卸载：安装目录不能是系统盘根目录。", "YFrame 卸载",
                            MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                // 对批处理元字符转义，避免安装路径含 & | ^ % 等特殊字符时被命令注入
                string escapedInstallPath = installRoot.Replace("&", "^&").Replace("|", "^|")
                    .Replace("^", "^^").Replace("%", "%%");
                string escapedExePath = exePath.Replace("&", "^&").Replace("|", "^|")
                    .Replace("^", "^^").Replace("%", "%%");

                // 使用 GUID 后缀避免多实例并发卸载时固定文件名互相覆盖
                var batchPath = Path.Combine(Path.GetTempPath(),
                    $"YFrame_Uninstall_{Guid.NewGuid():N}.bat");
                var batchContent = $"@echo off{Environment.NewLine}" +
                    $":loop{Environment.NewLine}" +
                    $"timeout /t 1 /nobreak >nul{Environment.NewLine}" +
                    $"if exist \"{escapedExePath}\" goto loop{Environment.NewLine}" +
                    $"rmdir /s /q \"{escapedInstallPath}\"{Environment.NewLine}" +
                    $"del \"%~f0\"{Environment.NewLine}";

                File.WriteAllText(batchPath, batchContent);

                // 启动批处理并以隐藏窗口运行
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = $"/c \"{batchPath}\"",
                    UseShellExecute = true,
                    CreateNoWindow = true,
                    WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden
                };
                using (System.Diagnostics.Process? process = System.Diagnostics.Process.Start(psi))
                {
                    // 不等待：卸载批处理在后台自删除安装目录；显式释放进程句柄
                    if (process != null)
                        process.Dispose();
                }

                if (!isQuiet)
                {
                    MessageBox.Show(
                        "YFrame 工具集已成功卸载。\n" +
                        "快捷方式和注册表信息已清除。\n" +
                        "安装目录将在下次系统启动后自动删除。",
                        "卸载完成",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                if (!isQuiet)
                {
                    MessageBox.Show(
                        $"卸载过程中发生错误:\n{ex.Message}",
                        "卸载失败",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                }
            }
        }
    }
}
