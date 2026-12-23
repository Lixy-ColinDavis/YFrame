using System;
using System.ComponentModel;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using YF_Manager;
using YFrame.Model;
using YFrame.Service.Auth;
using YFrame.Service.Device;
using YFrame.Service.Workflow;
using YFrame.ViewModel;
using YFrame.View;
using YFrame.View.PluginHost;
using YFrame.View.Toolbox;

namespace YFrame
{
    public partial class MainWindow : Window
    {
        /// <summary>
        /// 窗口圆角半径：与设计稿保持一致，全屏时改为 0
        /// </summary>
        private const double WindowCornerRadius = 14;

        /// <summary>当前是否正在上传工作流，防止连续点击重复提交。</summary>
        private bool _isWorkflowUploading;

        /// <summary>
        /// 标题栏显示的版本号（取自程序集版本，避免写死）
        /// </summary>
        public string AppVersion { get; } =
            "v" + (Assembly.GetExecutingAssembly().GetName().Version?.ToString(2) ?? "2.0");
        #region Win32 全屏相关 API 声明

        // Win32 矩形结构：表示屏幕/窗口的坐标范围
        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;   // 左边界
            public int Top;    // 上边界
            public int Right;  // 右边界
            public int Bottom; // 下边界
        }

        // Win32 监视器信息结构：包含完整区域与工作区域
        [StructLayout(LayoutKind.Sequential)]
        private struct MONITORINFO
        {
            public uint cbSize;    // 结构体大小
            public RECT rcMonitor; // 监视器完整区域（含任务栏）
            public RECT rcWork;    // 监视器工作区域（不含任务栏）
            public uint dwFlags;   // 标志位
        }

        // 监视器查询标志：返回离窗口最近的监视器
        private const uint MONITOR_DEFAULTTONEAREST = 0x00000002;

        // SetWindowPos 标志：不调整 Z 序
        private const uint SWP_NOZORDER = 0x0004;

        // DWM 窗口属性：窗口圆角偏好（Windows 11）
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;

        // DWM 窗口属性：隐藏窗口开关（cloak）；用于全屏切换时在后台完成新画面渲染
        private const int DWMWA_CLOAK = 13;

        // DWM 圆角偏好：不做圆角（全屏时使用）
        private const int DWMWCP_DONOTROUND = 1;

        // DWM 圆角偏好：标准圆角（窗口化时使用）
        private const int DWMWCP_ROUND = 2;

        /// <summary>
        /// 获取窗口的屏幕矩形区域
        /// </summary>
        /// <param name="hWnd">窗口句柄</param>
        /// <param name="lpRect">输出矩形</param>
        /// <returns>是否成功</returns>
        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        /// <summary>
        /// 获取窗口所在的监视器句柄
        /// </summary>
        /// <param name="hwnd">窗口句柄</param>
        /// <param name="dwFlags">查询标志</param>
        /// <returns>监视器句柄</returns>
        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        /// <summary>
        /// 获取监视器信息
        /// </summary>
        /// <param name="hMonitor">监视器句柄</param>
        /// <param name="lpmi">监视器信息输出</param>
        /// <returns>是否成功</returns>
        [DllImport("user32.dll")]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        /// <summary>
        /// 设置窗口的位置和大小
        /// </summary>
        /// <param name="hWnd">窗口句柄</param>
        /// <param name="hWndInsertAfter">插入后的窗口序</param>
        /// <param name="X">X 坐标</param>
        /// <param name="Y">Y 坐标</param>
        /// <param name="cx">宽度</param>
        /// <param name="cy">高度</param>
        /// <param name="uFlags">标志位</param>
        /// <returns>是否成功</returns>
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        /// <summary>
        /// 设置 DWM 窗口属性（用于 Windows 11 原生圆角）
        /// </summary>
        /// <param name="hwnd">窗口句柄</param>
        /// <param name="attribute">属性编号</param>
        /// <param name="value">属性值</param>
        /// <param name="size">属性值字节数</param>
        /// <returns>HRESULT，0 表示成功</returns>
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        /// <summary>
        /// 设置窗口裁剪区域
        /// </summary>
        /// <param name="hWnd">窗口句柄</param>
        /// <param name="hRgn">区域句柄；IntPtr.Zero 表示取消裁剪</param>
        /// <param name="bRedraw">是否立即重绘窗口</param>
        /// <returns>成功返回非零值</returns>
        [DllImport("user32.dll")]
        private static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, bool bRedraw);

        /// <summary>
        /// 创建圆角矩形区域（Windows 10 圆角回退方案）
        /// </summary>
        /// <param name="x1">左上角 X</param>
        /// <param name="y1">左上角 Y</param>
        /// <param name="x2">右下角 X</param>
        /// <param name="y2">右下角 Y</param>
        /// <param name="widthEllipse">圆角椭圆宽度（直径）</param>
        /// <param name="heightEllipse">圆角椭圆高度（直径）</param>
        /// <returns>区域句柄</returns>
        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateRoundRectRgn(int x1, int y1, int x2, int y2, int widthEllipse, int heightEllipse);

        /// <summary>
        /// 删除 GDI 对象（区域设置失败时释放临时区域）
        /// </summary>
        /// <param name="hObject">GDI 对象句柄</param>
        /// <returns>是否成功</returns>
        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        #endregion

        // 是否处于全屏状态
        private bool _isFullScreen;

        // 是否使用 Windows 11 的 DWM 原生圆角；为 false 时回退到窗口区域裁剪
        private bool _useDwmRoundedCorners;

        // 全屏切换过渡遮罩：在重绘完成前盖住旧画面，避免分步覆盖
        private WindowSnapshotOverlay? _snapshotOverlay;

        // 是否正处于遮罩过渡中（等待新画面渲染完成）
        private bool _isTransitionMasking;

        // 过渡期间还需等待的渲染帧数
        private int _transitionFramesLeft;

        // 过渡渲染帧回调；保存引用以便取消订阅
        private EventHandler? _transitionRenderingHandler;

        // 过渡兜底定时器：极端情况下保证遮罩一定会解除
        private DispatcherTimer? _transitionTimeoutTimer;

        // 是否正在执行全屏/窗口化窗口矩形切换；期间 DPI 变化不执行居中逻辑
        private bool _isApplyingToggleBounds;

        // 进入全屏前的窗口位置和大小（物理像素，用于退出全屏时恢复，兼容 DPI 缩放）
        private RECT _restoreBounds;

        private readonly MainWindowViewModel _viewModel;
        private readonly HotkeyService _hotkeyService;
        private readonly TrayIconService _trayIconService;
        private readonly PluginService _pluginService;
        private readonly WpfPluginViewFactory _pluginViewFactory;
        private readonly WpfToolboxViewFactory _toolboxService;

        // 首页当前选中的分页（0=欢迎，1=插件加载，2=性能自检，3=启动就绪）
        private int _homeSectionIndex;

        // 首页入场动画是否已执行，避免重复触发
        private bool _homeEntrancePlayed;

        /// <summary>
        /// 创建主窗口（DI 构造函数注入）
        /// </summary>
        /// <param name="viewModel">主窗口 ViewModel</param>
        /// <param name="hotkeyService">全局热键服务</param>
        /// <param name="trayIconService">托盘图标服务</param>
        /// <param name="pluginService">插件应用服务</param>
        /// <param name="pluginViewFactory">WPF 插件视图工厂</param>
        /// <param name="toolboxService">工具箱视图工厂</param>
        public MainWindow(
            MainWindowViewModel viewModel,
            HotkeyService hotkeyService,
            TrayIconService trayIconService,
            PluginService pluginService,
            WpfPluginViewFactory pluginViewFactory,
            WpfToolboxViewFactory toolboxService)
        {
            _viewModel = viewModel;
            _hotkeyService = hotkeyService;
            _trayIconService = trayIconService;
            _pluginService = pluginService;
            _pluginViewFactory = pluginViewFactory;
            _toolboxService = toolboxService;

            InitializeComponent();
            DataContext = viewModel;

            // 应用默认离线启动；如果 App 已经完成静默自动登录，这里同步右上角状态。
            ApplyAuthSession(AuthSession.Current);

            // 性能监视器属于 View，由窗口创建，不进入 ViewModel
            PerformanceHost.Content = new PerformanceMonitor();

            // 插件激活只传元数据，具体 UserControl 由 View 层创建
            _pluginService.PluginActivated += OnPluginActivated;
            _viewModel.Toolbox.ToolViewChanged += OnToolViewChanged;
            _viewModel.Shell.PropertyChanged += Shell_PropertyChanged;
            Closed += OnWindowClosed;

            viewModel.Init();

            // 首次显示后按实际 DPI 重新居中（OnSourceInitialized 阶段 DPI 可能尚未就绪）
            Loaded += (_, _) => CenterOnWorkArea();

            // 注册 ESC 键退出全屏
            PreviewKeyDown += MainWindow_PreviewKeyDown;
        }

        /// <summary>
        /// 菜单栏最右侧登录入口：未登录时打开登录窗口，已登录时点击执行退出登录。
        /// </summary>
        private async void LoginEntryButton_Click(object sender, RoutedEventArgs e)
        {
            if (AuthSession.Current is null)
            {
                await ShowLoginWindowAsync();
                return;
            }

            await LogoutAsync();
        }

        /// <summary>
        /// 右上角上传按钮：只有当前界面为工作任务时才能触发，上传当前完整工作流。
        /// </summary>
        private async void UploadWorkflowButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isWorkflowUploading)
                return;

            if (AuthSession.Current is not { } session)
                return;

            if (DataContext is not MainWindowViewModel viewModel || !viewModel.Shell.IsWorkflowActive)
                return;

            _isWorkflowUploading = true;
            try
            {
                string workflowJson = viewModel.WorkflowBoard.ExportJson();
                viewModel.WorkflowBoard.SaveStatus = R("key_WorkflowUploading");

                WorkflowSyncResult result = await WorkflowApiService.UploadAsync(
                    session.Token,
                    workflowJson);

                // 上传期间登录状态可能已经切换，避免旧会话结果覆盖当前界面。
                if (!ReferenceEquals(AuthSession.Current, session))
                    return;

                if (result.Success)
                {
                    viewModel.WorkflowBoard.SaveStatus =
                        $"{R("key_WorkflowUploadSuccess")} {DateTime.Now:HH:mm:ss}";
                }
                else
                {
                    viewModel.WorkflowBoard.SaveStatus =
                        FormatWorkflowError(result.Error, R("key_WorkflowUploadFailed"));
                    YF_Manager_Main.logger?.ErrorInfo(
                        "WorkflowSync",
                        $"上传失败：{result.Error} {result.Detail}");
                }
            }
            catch (Exception ex)
            {
                YF_Manager_Main.logger?.ErrorInfo("WorkflowSync", "上传异常：" + ex.Message);
                if (DataContext is MainWindowViewModel failedViewModel)
                    failedViewModel.WorkflowBoard.SaveStatus = R("key_WorkflowUploadFailed");
            }
            finally
            {
                _isWorkflowUploading = false;
            }
        }

        /// <summary>
        /// 文件菜单里的退出登录入口。
        /// </summary>
        private async void LogoutMenuItem_Click(object sender, RoutedEventArgs e)
        {
            await LogoutAsync();
        }

        /// <summary>
        /// 刷新右上角登录入口：离线显示“登录”，已登录显示当前用户名。
        /// </summary>
        /// <param name="session">当前会话；null 表示离线状态。</param>
        public void ApplyAuthSession(AuthSession? session)
        {
            // 上传按钮只在“已登录且当前为工作任务”时显示。
            UpdateUploadWorkflowButtonVisibility();

            if (session is null)
            {
                LoginEntryButton.Content = R("key_LoginButton");
                LoginEntryButton.ToolTip = R("key_LoginButton");
                return;
            }

            LoginEntryButton.Content = $"👤 {session.Username}";
            LoginEntryButton.ToolTip = R("key_Logout");
        }

        /// <summary>
        /// 左侧面板切换时同步上传按钮可见性；只在工作任务界面显示。
        /// </summary>
        /// <param name="sender">ShellLayoutViewModel。</param>
        /// <param name="e">属性变更参数。</param>
        private void Shell_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (!string.IsNullOrEmpty(e.PropertyName)
                && e.PropertyName != nameof(ShellLayoutViewModel.IsWorkflowActive))
            {
                return;
            }

            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(UpdateUploadWorkflowButtonVisibility));
                return;
            }

            UpdateUploadWorkflowButtonVisibility();
        }

        /// <summary>
        /// 更新上传按钮可见性：未登录或不在工作任务界面时完全折叠，不占用工具条空间。
        /// </summary>
        private void UpdateUploadWorkflowButtonVisibility()
        {
            UploadWorkflowButton.Visibility =
                AuthSession.Current is not null && _viewModel.Shell.IsWorkflowActive
                    ? Visibility.Visible
                    : Visibility.Collapsed;
        }

        /// <summary>
        /// 打开登录弹窗；登录成功后更新当前会话、右上角状态，并下载该用户的工作流覆盖本地。
        /// </summary>
        private async Task ShowLoginWindowAsync()
        {
            StoredAuthToken stored = AuthTokenStore.Load();
            var loginWindow = new LoginWindow(stored.Username)
            {
                Owner = this
            };

            if (loginWindow.ShowDialog() == true && loginWindow.Session is not null)
            {
                AuthSession.Current = loginWindow.Session;
                ApplyAuthSession(loginWindow.Session);

                // 登录成功后并行记录设备最后使用用户和下载云端工作流。
                await Task.WhenAll(
                    DeviceUsageService.RecordAsync(loginWindow.Session.Token),
                    SyncWorkflowFromServerAsync(loginWindow.Session));
            }
        }

        /// <summary>
        /// 登录或自动登录成功后，从 YServer 下载当前用户的工作流并替换本地工作流。
        /// 服务器没有记录、网络失败或 JSON 无效时保留本地工作流。
        /// </summary>
        /// <param name="session">刚刚登录成功的会话。</param>
        public async Task SyncWorkflowFromServerAsync(AuthSession session)
        {
            if (DataContext is not MainWindowViewModel viewModel)
                return;

            viewModel.WorkflowBoard.SaveStatus = R("key_WorkflowSyncing");
            WorkflowSyncResult result = await WorkflowApiService.DownloadAsync(session.Token);

            // 下载期间可能已经切换账号或退出登录，旧会话结果不能覆盖当前界面。
            if (!ReferenceEquals(AuthSession.Current, session))
                return;

            if (!result.Success)
            {
                viewModel.WorkflowBoard.SaveStatus =
                    FormatWorkflowError(result.Error, R("key_WorkflowSyncFailed"));
                YF_Manager_Main.logger?.ErrorInfo(
                    "WorkflowSync",
                    $"下载失败：{result.Error} {result.Detail}");
                return;
            }

            if (string.IsNullOrWhiteSpace(result.Json))
            {
                // 服务器没有该用户的工作流时保留本地数据。
                viewModel.WorkflowBoard.SaveStatus = R("key_WorkflowServerEmpty");
                return;
            }

            if (viewModel.WorkflowBoard.ReplaceWithJson(result.Json))
            {
                viewModel.WorkflowBoard.SaveStatus =
                    $"{R("key_WorkflowSyncSuccess")} {DateTime.Now:HH:mm:ss}";
            }
            else
            {
                viewModel.WorkflowBoard.SaveStatus = R("key_WorkflowSyncFailed");
            }
        }

        /// <summary>
        /// 将工作流同步错误分类转换为本地化提示。
        /// </summary>
        /// <param name="error">错误分类。</param>
        /// <param name="prefix">操作前缀，例如“上传失败”或“同步失败”。</param>
        /// <returns>可直接显示在保存状态中的文本。</returns>
        private string FormatWorkflowError(WorkflowSyncError error, string prefix)
        {
            string detail = error switch
            {
                WorkflowSyncError.Unauthorized => R("key_WorkflowUnauthorized"),
                WorkflowSyncError.Network => R("key_LoginNetworkError"),
                WorkflowSyncError.InvalidServerUrl => R("key_LoginServerInvalid"),
                WorkflowSyncError.Server => R("key_WorkflowServerError"),
                _ => R("key_WorkflowServerError")
            };

            return $"{prefix}：{detail}";
        }

        /// <summary>
        /// 退出当前登录账号：通知服务端删除 Token，清理本地 DPAPI 数据并回到离线状态。
        /// </summary>
        private async Task LogoutAsync()
        {
            if (!ThemedDialogWindow.ShowConfirm(
                    this,
                    R("key_Logout"),
                    R("key_LogoutConfirm"),
                    R("key_Logout")))
            {
                return;
            }

            string? token = AuthSession.Current?.Token;
            if (!string.IsNullOrWhiteSpace(token))
            {
                await AuthApiService.LogoutAsync(token);
            }

            AuthTokenStore.Clear();
            AuthSession.Current = null;
            ApplyAuthSession(null);

            ThemedDialogWindow.ShowInfo(
                this,
                R("key_Logout"),
                R("key_LogoutDone"));
        }

        /// <summary>
        /// 从应用语言资源读取字符串。
        /// </summary>
        /// <param name="key">资源键名。</param>
        /// <returns>本地化文本；找不到时返回键名本身。</returns>
        private static string R(string key)
            => Application.Current?.TryFindResource(key) as string ?? key;

        /// <summary>
        /// 插件激活事件：在 View 层创建并承载插件 UserControl。
        /// </summary>
        /// <param name="descriptor">插件元数据；null 表示卸载</param>
        private void OnPluginActivated(PluginDescriptor? descriptor)
        {
            // 插件激活可能由后台线程触发，视图创建必须回到 UI 线程
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(() => OnPluginActivated(descriptor)));
                return;
            }

            if (descriptor == null)
            {
                PluginHost.Content = null;
                _pluginService.AttachCommandHandler(null);
                return;
            }

            PluginViewInstance? instance = _pluginViewFactory.Create(descriptor);
            PluginHost.Content = instance?.View;
            _pluginService.AttachCommandHandler(instance?.CommandHandler);
        }

        /// <summary>窗口关闭时解除插件激活事件，避免窗口已关闭仍收到通知。</summary>
        private void OnWindowClosed(object? sender, EventArgs e)
        {
            _pluginService.PluginActivated -= OnPluginActivated;
            _viewModel.Toolbox.ToolViewChanged -= OnToolViewChanged;
            _viewModel.Shell.PropertyChanged -= Shell_PropertyChanged;

            // 清理全屏过渡遮罩，避免窗口关闭后残留顶层窗口或未解除的渲染订阅
            EndTransitionReveal();
            _snapshotOverlay?.Dispose();
            _snapshotOverlay = null;
        }

        /// <summary>
        /// 工具箱打开/关闭请求：由 View 创建并承载工具 UserControl。
        /// </summary>
        private void OnToolViewChanged(string? toolId)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(() => OnToolViewChanged(toolId)));
                return;
            }

            if (string.IsNullOrEmpty(toolId))
            {
                ToolboxHost.Content = null;
                return;
            }

            ToolboxHost.Content = _toolboxService.OpenTool(toolId);
        }

        /// <summary>标题栏拖拽移动窗口；由 View 处理，不进入 ViewModel。</summary>
        private void Title_Border_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is Border)
            {
                try
                {
                    DragMove();
                }
                catch (InvalidOperationException)
                {
                    // 鼠标已释放等极端情况，忽略即可
                }
            }
        }

        /// <summary>
        /// 跨显示器移动导致 DPI 变化时，重新按新监视器工作区居中
        /// </summary>
        protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
        {
            base.OnDpiChanged(oldDpi, newDpi);

            var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (handle != IntPtr.Zero && (_isApplyingToggleBounds || _isFullScreen))
            {
                // 全屏切换过程中或全屏状态下发生 DPI 变化时不能重新居中，否则会破坏全屏矩形；
                // 这里按当前切换目标重新应用窗口矩形
                if (_isFullScreen)
                    ApplyFullScreenBounds(handle);
                else
                    ApplySavedBounds(handle);
            }
            else
            {
                // 普通窗口跨显示器后按新的工作区重新居中
                CenterOnWorkArea();
            }

            // DPI 变化后 Windows 10 区域回退方案的圆角半径与窗口尺寸都需要重算
            UpdateWindowCornerStyle();
        }

        /// <summary>
        /// 将主窗口铺满其当前所在监视器（含任务栏区域）。
        /// </summary>
        /// <param name="handle">窗口句柄</param>
        /// <returns>监视器信息有效并完成设置返回 true</returns>
        private bool ApplyFullScreenBounds(IntPtr handle)
        {
            var monitor = MonitorFromWindow(handle, MONITOR_DEFAULTTONEAREST);
            var mi = new MONITORINFO { cbSize = (uint)Marshal.SizeOf(typeof(MONITORINFO)) };
            if (!GetMonitorInfo(monitor, ref mi))
                return false;

            return SetWindowPos(handle, IntPtr.Zero,
                mi.rcMonitor.Left, mi.rcMonitor.Top,
                mi.rcMonitor.Right - mi.rcMonitor.Left,
                mi.rcMonitor.Bottom - mi.rcMonitor.Top,
                SWP_NOZORDER);
        }

        /// <summary>
        /// 将主窗口恢复到进入全屏前保存的物理像素矩形。
        /// </summary>
        /// <param name="handle">窗口句柄</param>
        private void ApplySavedBounds(IntPtr handle)
        {
            SetWindowPos(handle, IntPtr.Zero,
                _restoreBounds.Left, _restoreBounds.Top,
                _restoreBounds.Right - _restoreBounds.Left,
                _restoreBounds.Bottom - _restoreBounds.Top,
                SWP_NOZORDER);
        }

        /// <summary>
        /// 设置或取消 DWM 窗口隐藏（cloak）；隐藏后窗口不参与桌面绘制，但仍能正常布局和渲染。
        /// </summary>
        /// <param name="handle">窗口句柄</param>
        /// <param name="cloak">true 隐藏，false 恢复显示</param>
        /// <returns>DWM 调用成功返回 true</returns>
        private static bool TrySetWindowCloak(IntPtr handle, bool cloak)
        {
            int value = cloak ? 1 : 0;
            return DwmSetWindowAttribute(handle, DWMWA_CLOAK, ref value, sizeof(int)) == 0;
        }

        /// <summary>
        /// 开始过渡收尾：等待新画面至少渲染一帧后，再移除遮罩并解除窗口隐藏。
        /// </summary>
        private void BeginTransitionReveal()
        {
            _isTransitionMasking = true;
            _transitionFramesLeft = 2;

            if (_transitionRenderingHandler == null)
                _transitionRenderingHandler = OnTransitionRendering;

            // 先强制完成新尺寸下的布局，保证接下来渲染的就是全屏后的画面
            UpdateLayout();
            CompositionTarget.Rendering += _transitionRenderingHandler;

            // 兜底定时器：即使收不到渲染帧，也要解除遮罩，避免界面一直被挡住
            _transitionTimeoutTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _transitionTimeoutTimer.Tick -= OnTransitionTimeout;
            _transitionTimeoutTimer.Tick += OnTransitionTimeout;
            _transitionTimeoutTimer.Stop();
            _transitionTimeoutTimer.Start();
        }

        /// <summary>
        /// 渲染帧回调：等待足够帧数后结束过渡。
        /// </summary>
        private void OnTransitionRendering(object? sender, EventArgs e)
        {
            if (!_isTransitionMasking)
                return;

            if (--_transitionFramesLeft > 0)
                return;

            EndTransitionReveal();
        }

        /// <summary>
        /// 过渡兜底定时器回调。
        /// </summary>
        private void OnTransitionTimeout(object? sender, EventArgs e)
            => EndTransitionReveal();

        /// <summary>
        /// 结束过渡：隐藏遮罩并解除窗口隐藏，让已渲染好的新画面直接显示。
        /// </summary>
        private void EndTransitionReveal()
        {
            if (!_isTransitionMasking)
                return;

            _isTransitionMasking = false;
            _transitionFramesLeft = 0;

            if (_transitionRenderingHandler != null)
                CompositionTarget.Rendering -= _transitionRenderingHandler;
            _transitionTimeoutTimer?.Stop();

            // 同一 UI 轮次内先隐藏遮罩、再解除窗口隐藏，下一帧直接呈现完整新画面
            _snapshotOverlay?.Hide();

            var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (handle != IntPtr.Zero)
                TrySetWindowCloak(handle, false);
        }

        /// <summary>
        /// 初始化主窗口圆角方案：Windows 11 使用 DWM 原生圆角，低版本回退为窗口区域裁剪
        /// </summary>
        private void InitializeWindowCorners()
        {
            var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero)
                return;

            // Windows 11（内部版本 22000+）支持 DWM 原生圆角，失败时自动回退到区域裁剪
            if (Environment.OSVersion.Version.Build >= 22000)
            {
                int preference = DWMWCP_ROUND;
                _useDwmRoundedCorners = DwmSetWindowAttribute(
                    handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref preference, sizeof(int)) == 0;
            }

            if (!_useDwmRoundedCorners)
            {
                // 旧系统回退方案：窗口尺寸变化时按物理像素重新设置圆角区域
                SizeChanged += (_, _) => UpdateWindowCornerStyle();
            }

            UpdateWindowCornerStyle();
        }

        /// <summary>
        /// 应用窗口圆角外观：窗口化时显示圆角，全屏时不显示圆角
        /// </summary>
        private void UpdateWindowCornerStyle()
        {
            var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero)
                return;

            if (_useDwmRoundedCorners)
            {
                // Windows 11：通过 DWM 原生圆角绘制；全屏铺满显示器时关闭圆角
                int preference = _isFullScreen ? DWMWCP_DONOTROUND : DWMWCP_ROUND;
                DwmSetWindowAttribute(handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref preference, sizeof(int));
                return;
            }

            if (_isFullScreen)
            {
                // 全屏时取消窗口区域裁剪，让窗口铺满整个显示器
                SetWindowRgn(handle, IntPtr.Zero, true);
                return;
            }

            if (!GetWindowRect(handle, out RECT rect))
                return;

            // 圆角半径从 DIP 换算为物理像素，保证高 DPI 下与设计稿一致
            var dpi = VisualTreeHelper.GetDpi(this);
            int radius = (int)Math.Round(WindowCornerRadius * dpi.DpiScaleX);
            int width = rect.Right - rect.Left;
            int height = rect.Bottom - rect.Top;

            // CreateRoundRectRgn 的右/下边界是开区间，+1 保证区域覆盖整个窗口
            IntPtr region = CreateRoundRectRgn(0, 0, width + 1, height + 1, radius * 2, radius * 2);
            if (region == IntPtr.Zero)
                return;

            // SetWindowRgn 成功后区域归系统所有；失败时需要自行释放，避免 GDI 句柄泄漏
            if (SetWindowRgn(handle, region, true) == 0)
                DeleteObject(region);
        }

        /// <summary>
        /// 预览按键：全屏下按 ESC 退出
        /// </summary>
        /// <param name="sender">事件发送者</param>
        /// <param name="e">按键事件参数</param>
        private void MainWindow_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Escape && _isFullScreen)
            {
                ToggleFullScreen();
                e.Handled = true;
            }
        }

        /// <summary>
        /// 切换全屏显示：进入/退出全屏
        /// 无边框窗口通过 WindowChrome 保留拖拽缩放，再用 SetWindowPos 覆盖到监视器完整区域实现真全屏。
        /// 切换期间用旧画面快照遮罩并临时隐藏主窗口，等新画面渲染完成后再一次性显示，避免分步覆盖。
        /// </summary>
        public void ToggleFullScreen()
        {
            // 上一次切换的遮罩过渡尚未结束时先收尾，保证状态一致
            EndTransitionReveal();

            var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero)
                return;

            GetWindowRect(handle, out RECT currentRect);

            // 切换前先截取当前画面作为遮罩，并隐藏主窗口，让 WPF 在后台完成新尺寸下的渲染
            bool masked = false;
            _snapshotOverlay ??= new WindowSnapshotOverlay();
            if (_snapshotOverlay.IsCreated &&
                _snapshotOverlay.ShowSnapshot(handle,
                    currentRect.Left, currentRect.Top,
                    currentRect.Right - currentRect.Left,
                    currentRect.Bottom - currentRect.Top))
            {
                if (TrySetWindowCloak(handle, true))
                {
                    masked = true;
                }
                else
                {
                    // DWM 不支持 cloak 时退回普通切换，至少不让遮罩挡住界面
                    _snapshotOverlay.Hide();
                }
            }

            _isApplyingToggleBounds = true;
            try
            {
                if (_isFullScreen)
                {
                    // 先切状态：随后 DPI 变化与圆角更新都按窗口化模式处理
                    _isFullScreen = false;
                    ApplySavedBounds(handle);
                }
                else
                {
                    // 进入全屏前记录窗口物理像素矩形，再切状态
                    _restoreBounds = currentRect;
                    _isFullScreen = true;
                    if (!ApplyFullScreenBounds(handle))
                    {
                        // 取不到监视器信息时撤销状态，避免状态与实际窗口不一致
                        _isFullScreen = false;
                        _snapshotOverlay?.Hide();
                        TrySetWindowCloak(handle, false);
                        masked = false;
                        return;
                    }
                }

                // 全屏时取消圆角，窗口化时恢复圆角
                UpdateWindowCornerStyle();
            }
            finally
            {
                _isApplyingToggleBounds = false;
            }

            if (masked)
            {
                // 新画面渲染完成前保持遮罩，避免窗口先显示左上角旧画面、右侧随后才覆盖
                BeginTransitionReveal();
            }
        }

        /// <summary>
        /// 拦截窗口关闭事件：默认隐藏到托盘而非真正退出
        /// </summary>
        protected override void OnClosing(CancelEventArgs e)
        {
            if (!_trayIconService.IsExiting)
            {
                e.Cancel = true;
                Hide();
            }
            else
            {
                _trayIconService.Cleanup();
                base.OnClosing(e);
            }
        }

        /// <summary>
        /// 窗口消息源初始化完成后注册托盘图标、全局热键，并按监视器工作区居中
        /// </summary>
        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);

            // 初始化托盘图标服务
            _trayIconService.Initialize(this);

            // 初始化全局热键服务，传入主窗口以注册 WndProc 消息钩子
            _hotkeyService.Initialize(this);

            // 初始化圆角外观（Windows 11 使用 DWM 原生圆角，低版本回退为窗口区域）
            InitializeWindowCorners();

            // 预先创建全屏过渡遮罩，避免首次切换时才创建窗口带来额外延迟
            _snapshotOverlay = new WindowSnapshotOverlay();

            // 高 DPI 下 WPF 的 CenterScreen 仍可能按物理工作区计算，这里按监视器工作区手动居中
            CenterOnWorkArea();
        }

        /// <summary>
        /// 按当前监视器的物理工作区计算 DIP 坐标并居中；工作区不足时收缩窗口高度
        /// </summary>
        private void CenterOnWorkArea()
        {
            var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            var monitor = MonitorFromWindow(handle, MONITOR_DEFAULTTONEAREST);
            var mi = new MONITORINFO { cbSize = (uint)Marshal.SizeOf(typeof(MONITORINFO)) };
            if (!GetMonitorInfo(monitor, ref mi))
                return;

            // 物理像素 → DIP：WPF 的 Left/Top/Width/Height 使用 DIP
            var dpi = VisualTreeHelper.GetDpi(this);
            double workLeft = mi.rcWork.Left / dpi.DpiScaleX;
            double workTop = mi.rcWork.Top / dpi.DpiScaleY;
            double workWidth = (mi.rcWork.Right - mi.rcWork.Left) / dpi.DpiScaleX;
            double workHeight = (mi.rcWork.Bottom - mi.rcWork.Top) / dpi.DpiScaleY;

            // 预留少量边距，避免窗口紧贴任务栏/屏幕边缘
            const double margin = 12;
            if (Height > workHeight - margin * 2)
                Height = Math.Max(480, workHeight - margin * 2);

            Left = workLeft + Math.Max(0, (workWidth - Width) / 2);
            Top = workTop + Math.Max(0, (workHeight - Height) / 2);
        }
        /// <summary>
        /// 首页可见性变化：首次显示或从插件页返回时播放淡入/上浮动画
        /// </summary>
        /// <param name="sender">事件源</param>
        /// <param name="e">可见性变化参数</param>
        private void HomeOverviewRoot_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (e.NewValue is true)
            {
                // 等布局完成后再播放，避免测量阶段动画被重置
                Dispatcher.BeginInvoke(new Action(PlayHomeEntrance), DispatcherPriority.Loaded);
            }
            else
            {
                // 离开首页后允许下次返回时重新播放入场动画
                _homeEntrancePlayed = false;
            }
        }

        /// <summary>
        /// 首页入场动画：整体淡入，四张卡片依次上浮出现
        /// </summary>
        private void PlayHomeEntrance()
        {
            if (_homeEntrancePlayed || HomeOverviewScroll == null)
                return;

            _homeEntrancePlayed = true;

            // 整体内容淡入
            HomeOverviewScroll.Opacity = 0;
            HomeOverviewScroll.BeginAnimation(OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });

            // 四张卡片错峰进入，形成轻微层次感
            var cards = new FrameworkElement[] { HomeCard0, HomeCard1, HomeCard2, HomeCard3 };
            for (int i = 0; i < cards.Length; i++)
            {
                var card = cards[i];
                if (card == null) continue;

                card.Opacity = 0;
                var translate = card.RenderTransform as TranslateTransform;
                if (translate == null)
                {
                    translate = new TranslateTransform();
                    card.RenderTransform = translate;
                }
                translate.Y = 12;

                var delay = TimeSpan.FromMilliseconds(40 * i);
                card.BeginAnimation(OpacityProperty,
                    new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(240))
                    {
                        BeginTime = delay,
                        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                    });
                translate.BeginAnimation(TranslateTransform.YProperty,
                    new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(260))
                    {
                        BeginTime = delay,
                        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                    });
            }
        }

        /// <summary>
        /// 鼠标进入卡片：只改变独立高亮层的透明度，避免重绘整卡内容。
        /// </summary>
        private void HomeCard_MouseEnter(object sender, MouseEventArgs e)
            => SetHomeCardHover(sender, true);

        /// <summary>
        /// 鼠标离开卡片：淡出高亮层。
        /// </summary>
        private void HomeCard_MouseLeave(object sender, MouseEventArgs e)
            => SetHomeCardHover(sender, false);

        /// <summary>
        /// 设置卡片高亮层的目标透明度；当前展开的卡片不显示悬浮色。
        /// </summary>
        /// <param name="sender">触发鼠标事件的卡片</param>
        /// <param name="isHover">true 表示鼠标进入，false 表示离开</param>
        private void SetHomeCardHover(object sender, bool isHover)
        {
            if (sender is not Border card) return;

            Border? overlay = GetHomeCardHoverOverlay(card);
            if (overlay == null) return;

            // 当前选中的展开卡不再显示鼠标经过的变色效果
            if (isHover &&
                int.TryParse(card.Tag?.ToString(), out int index) &&
                index == _homeSectionIndex)
            {
                HideHomeCardHover(overlay);
                return;
            }

            // 边框高亮层不使用填充色，避免遮住卡片文字
            overlay.BeginAnimation(OpacityProperty, null);
            overlay.Opacity = isHover ? 1 : 0;
        }

        /// <summary>
        /// 根据卡片索引取得对应的悬浮高亮层。
        /// </summary>
        /// <param name="card">四张首页卡片之一</param>
        /// <returns>对应的高亮层；索引无效时返回 null</returns>
        private Border? GetHomeCardHoverOverlay(FrameworkElement card) => card.Tag?.ToString() switch
        {
            "0" => HomeCard0Hover,
            "1" => HomeCard1Hover,
            "2" => HomeCard2Hover,
            "3" => HomeCard3Hover,
            _ => null
        };

        /// <summary>
        /// 立即隐藏指定高亮层，并清除可能存在的透明度动画。
        /// </summary>
        /// <param name="overlay">要隐藏的高亮层</param>
        private static void HideHomeCardHover(Border overlay)
        {
            overlay.BeginAnimation(OpacityProperty, null);
            overlay.Opacity = 0;
        }
        /// <summary>
        /// 点击右侧折叠卡：切换到对应分页
        /// </summary>
        /// <param name="sender">被点击的卡片</param>
        /// <param name="e">鼠标事件参数</param>
        private void HomeCard_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (sender is FrameworkElement element &&
                int.TryParse(element.Tag?.ToString(), out int index))
            {
                SelectHomeSection(index);
            }
        }

        /// <summary>
        /// 屏幕缩放下拉框：仅在关闭状态点击时展开。
        /// 已在展开状态时不要拦截事件，否则点击下拉项会先把弹层关闭，导致选项选不中。
        /// </summary>
        /// <param name="sender">下拉框</param>
        /// <param name="e">鼠标事件参数</param>
        private void ScreenScaleComboBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (sender is ComboBox comboBox && !comboBox.IsDropDownOpen)
            {
                comboBox.IsDropDownOpen = true;
                e.Handled = true;
            }
        }
        /// <summary>
        /// 切换首页手风琴：目标卡展开为宽卡，其余卡收起为 64px 竖卡
        /// </summary>
        /// <param name="index">分页索引：0=欢迎，1=插件加载，2=性能自检，3=启动就绪</param>
        private void SelectHomeSection(int index)
        {
            if (index < 0 || index > 3 || index == _homeSectionIndex)
                return;

            _homeSectionIndex = index;

            // 选中卡不再显示鼠标悬浮色，避免点击后残留高亮
            Border? selectedOverlay = index switch
            {
                0 => HomeCard0Hover,
                1 => HomeCard1Hover,
                2 => HomeCard2Hover,
                3 => HomeCard3Hover,
                _ => null
            };
            if (selectedOverlay != null)
                HideHomeCardHover(selectedOverlay);

            // 四张卡共用同一组列，只有当前卡占满剩余宽度
            var columns = new ColumnDefinition[] { HomeCol0, HomeCol1, HomeCol2, HomeCol3 };
            var cards = new Border[] { HomeCard0, HomeCard1, HomeCard2, HomeCard3 };
            var collapsedViews = new Grid[] { HomeCard0Collapsed, HomeCard1Collapsed, HomeCard2Collapsed, HomeCard3Collapsed };
            var expandedViews = new ScrollViewer[] { HomeCard0Expanded, HomeCard1Expanded, HomeCard2Expanded, HomeCard3Expanded };

            for (int i = 0; i < columns.Length; i++)
            {
                columns[i].Width = i == index
                    ? new GridLength(1, GridUnitType.Star)
                    : new GridLength(64);

                collapsedViews[i].Visibility = i == index ? Visibility.Collapsed : Visibility.Visible;
                expandedViews[i].Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;

                // 展开卡保持普通描边，收起卡恢复默认样式
                cards[i].ClearValue(Border.BorderBrushProperty);
                cards[i].ClearValue(Border.BackgroundProperty);
            }

            HomePageBadge.Text = $"0{index + 1} / 04";

            // 新展开的内容从右侧滑入并淡入，复刻设计稿的 cardIn 动效
            var content = expandedViews[index];
            content.Opacity = 0;

            var translate = content.RenderTransform as TranslateTransform;
            if (translate == null)
            {
                translate = new TranslateTransform();
                content.RenderTransform = translate;
            }
            translate.X = 14;

            content.BeginAnimation(OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(300))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
            translate.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(14, 0, TimeSpan.FromMilliseconds(320))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
        }

        /// <summary>获取工作任务 ViewModel。</summary>
        private WorkflowBoardViewModel? WorkflowBoardViewModel =>
            (DataContext as MainWindowViewModel)?.WorkflowBoard;

        /// <summary>在工作流列表上打开右键菜单，避免在 XAML Style 中生成错误的连接类型。</summary>
        private void WorkflowList_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            ListBoxItem? item = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
            if (item?.DataContext is not WorkflowDefinition flow || WorkflowBoardViewModel == null)
                return;

            WorkflowList.SelectedItem = flow;
            var menu = new ContextMenu
            {
                PlacementTarget = item
            };
            if (TryFindResource("ThemedContextMenu") is Style menuStyle)
                menu.Style = menuStyle;
            menu.Items.Add(CreateWorkflowMenuItem("上移", () => WorkflowBoardViewModel.MoveUp(flow)));
            menu.Items.Add(CreateWorkflowMenuItem("下移", () => WorkflowBoardViewModel.MoveDown(flow)));
            menu.Items.Add(CreateWorkflowSeparator());
            menu.Items.Add(CreateWorkflowMenuItem("置顶", () => WorkflowBoardViewModel.MoveTop(flow)));
            menu.Items.Add(CreateWorkflowMenuItem("置底", () => WorkflowBoardViewModel.MoveBottom(flow)));
            menu.Items.Add(CreateWorkflowSeparator());
            menu.Items.Add(CreateWorkflowMenuItem("删除流程", () => DeleteWorkflow(flow)));
            menu.IsOpen = true;
            e.Handled = true;
        }

        /// <summary>创建右键菜单项。</summary>
        private MenuItem CreateWorkflowMenuItem(string header, Action action)
        {
            var item = new MenuItem { Header = header };
            if (TryFindResource("ThemedMenuItem") is Style itemStyle)
                item.Style = itemStyle;
            item.Click += (_, _) => action();
            return item;
        }

        /// <summary>确认并删除工作流。</summary>
        private void DeleteWorkflow(WorkflowDefinition flow)
        {
            var dialog = new View.WorkflowConfirmWindow(
                $"确定删除流程“{flow.Name}”吗？该操作不可恢复。")
            {
                Owner = this
            };

            if (dialog.ShowDialog() == true && dialog.Confirmed)
                WorkflowBoardViewModel?.DeleteWorkflow(flow);
        }

        /// <summary>创建流程菜单分隔线，使用专用 MenuItem 模板保证铺满菜单宽度。</summary>
        private MenuItem CreateWorkflowSeparator()
        {
            var item = new MenuItem();
            if (TryFindResource("ThemedMenuSeparatorItem") is Style separatorStyle)
                item.Style = separatorStyle;
            return item;
        }

        /// <summary>向上查找指定类型的可视化父元素。</summary>
        private static T? FindAncestor<T>(DependencyObject? source) where T : DependencyObject
        {
            while (source != null)
            {
                if (source is T target)
                    return target;
                source = source is Visual
                    ? VisualTreeHelper.GetParent(source)
                    : LogicalTreeHelper.GetParent(source);
            }
            return null;
        }

        /// <summary>获取右键菜单对应的流程。</summary>
        private static WorkflowDefinition? GetWorkflowFromMenu(object sender)
            => (sender as MenuItem)?.DataContext as WorkflowDefinition;

        /// <summary>上移流程。</summary>
        private void WorkflowMoveUp_Click(object sender, RoutedEventArgs e)
            => RunWorkflowMenu(sender, flow => WorkflowBoardViewModel?.MoveUp(flow));

        /// <summary>下移流程。</summary>
        private void WorkflowMoveDown_Click(object sender, RoutedEventArgs e)
            => RunWorkflowMenu(sender, flow => WorkflowBoardViewModel?.MoveDown(flow));

        /// <summary>置顶流程。</summary>
        private void WorkflowMoveTop_Click(object sender, RoutedEventArgs e)
            => RunWorkflowMenu(sender, flow => WorkflowBoardViewModel?.MoveTop(flow));

        /// <summary>置底流程。</summary>
        private void WorkflowMoveBottom_Click(object sender, RoutedEventArgs e)
            => RunWorkflowMenu(sender, flow => WorkflowBoardViewModel?.MoveBottom(flow));

        /// <summary>删除流程，先确认。</summary>
        private void WorkflowDelete_Click(object sender, RoutedEventArgs e)
        {
            WorkflowDefinition? flow = GetWorkflowFromMenu(sender);
            if (flow == null || WorkflowBoardViewModel == null)
                return;

            MessageBoxResult result = MessageBox.Show(
                $"确定删除流程“{flow.Name}”吗？",
                "删除流程",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (result == MessageBoxResult.Yes)
                WorkflowBoardViewModel.DeleteWorkflow(flow);
        }

        /// <summary>执行流程排序操作并保持选中。</summary>
        private void RunWorkflowMenu(object sender, Action<WorkflowDefinition> action)
        {
            WorkflowDefinition? flow = GetWorkflowFromMenu(sender);
            if (flow == null || WorkflowBoardViewModel == null)
                return;

            WorkflowBoardViewModel.SelectedFlow = flow;
            action(flow);
        }
    }
}
