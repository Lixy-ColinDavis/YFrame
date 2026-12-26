using System.Collections.ObjectModel;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using YF_Manager;
using YFrame.Service.Abstractions;
using YF_Model = YFrame.Model;

namespace YFrame.ViewModel
{
    /// <summary>
    /// 插件管理器 ViewModel（AOP 代理），负责 UI 状态和命令路由
    /// HTTP 通信与下载逻辑委托给 PluginManagerService
    /// </summary>
    public class PluginManagerViewModel : ViewModelBase
    {

        #region 依赖服务

        private readonly Service.PluginManagerService _service;
        private readonly IResourceService _resource;
        private readonly IUiDispatcher _uiDispatcher;
        private readonly IDialogService _dialogService;

        #endregion

        #region 语言资源辅助

        /// <summary>
        /// 从当前语言资源字典获取翻译字符串
        /// </summary>
        private string R(string key) => _resource.GetString(key);

        /// <summary>
        /// 带格式参数的资源字符串
        /// </summary>
        private string RF(string key, params object[] args) => _resource.Format(key, args);

        /// <summary>
        /// 从当前主题资源取状态色，取不到时使用后备色
        /// </summary>
        /// <param name="key">主题资源键（如 SuccessBrush）</param>
        /// <param name="fallback">资源缺失时的后备画刷</param>
        private Brush B(string key, Brush fallback)
            => _resource.GetResource<Brush>(key) ?? fallback;

        #endregion

        #region 绑定属性 — 服务器连接状态

        private string _serverURL = "";

        /// <summary>服务器地址（用户输入）</summary>
        public string ServerURL
        {
            get => _serverURL;
            set => SetProperty(ref _serverURL, value);
        }

        private string _manifestUrl = "";

        /// <summary>HTTPS 插件清单地址。</summary>
        public string ManifestUrl
        {
            get => _manifestUrl;
            set => SetProperty(ref _manifestUrl, value);
        }

        private string _sourceMode = "https";

        /// <summary>是否为 TCP 模式。</summary>
        public bool IsTcpMode
        {
            get => string.Equals(_sourceMode, "tcp", StringComparison.OrdinalIgnoreCase);
            set
            {
                if (value)
                    SetSourceMode("tcp");
            }
        }

        /// <summary>是否为 HTTPS 清单模式。</summary>
        public bool IsHttpsMode
        {
            get => string.Equals(_sourceMode, "https", StringComparison.OrdinalIgnoreCase);
            set
            {
                if (value)
                    SetSourceMode("https");
            }
        }

        /// <summary>当前模式下的地址输入框内容。</summary>
        public string CurrentAddress
        {
            get => IsTcpMode ? ServerURL : ManifestUrl;
            set
            {
                if (IsTcpMode)
                    ServerURL = value;
                else
                    ManifestUrl = value;
                OnPropertyChanged(nameof(CurrentAddress));
            }
        }

        /// <summary>地址输入框标题。</summary>
        public string AddressLabel => IsTcpMode
            ? R("key_PluginManager_ServerLabel")
            : R("key_PluginManager_ManifestLabel");

        /// <summary>当前模式提示。</summary>
        public string ModeHint => IsTcpMode
            ? R("key_PluginManager_TcpHint")
            : R("key_PluginManager_HttpsHint");

        private bool _isConnected;

        /// <summary>是否已连接到服务器</summary>
        public bool IsConnected
        {
            get => _isConnected;
            set
            {
                if (SetProperty(ref _isConnected, value))
                {
                    OnPropertyChanged(nameof(CanConnect));
                    OnPropertyChanged(nameof(IsEmpty));
                }
            }
        }

        /// <summary>连接按钮是否可用</summary>
        public bool CanConnect => !IsConnected;

        private string _statusText = "";

        /// <summary>连接状态文本</summary>
        public string StatusText
        {
            get => _statusText;
            set => SetProperty(ref _statusText, value);
        }

        private Brush _statusBrush = Brushes.Gray;

        /// <summary>连接状态指示灯颜色</summary>
        public Brush StatusBrush
        {
            get => _statusBrush;
            set => SetProperty(ref _statusBrush, value);
        }

        #endregion

        #region 绑定属性 — 插件列表

        /// <summary>远程插件列表数据源</summary>
        public ObservableCollection<YF_Model.RemotePluginInfo> RemotePlugins { get; } = new();

        private string _pluginCountText = "";

        /// <summary>底部状态栏插件计数文本</summary>
        public string PluginCountText
        {
            get => _pluginCountText;
            set => SetProperty(ref _pluginCountText, value);
        }

        private string _downloadStatusText = "";

        /// <summary>底部状态栏下载状态文本</summary>
        public string DownloadStatusText
        {
            get => _downloadStatusText;
            set => SetProperty(ref _downloadStatusText, value);
        }


        /// <summary>空列表提示是否可见</summary>
        public bool IsEmpty => !IsConnected || RemotePlugins.Count == 0;

        #endregion

        #region 命令

        public ICommand ConnectCommand { get; }
        public ICommand DisconnectCommand { get; }
        public ICommand DownloadCommand { get; }

        #endregion

        #region 构造函数

        /// <summary>
        /// 创建插件管理器 ViewModel。
        /// </summary>
        /// <param name="service">插件管理服务。</param>
        /// <param name="resource">本地化与主题资源服务。</param>
        /// <param name="uiDispatcher">UI 线程调度服务。</param>
        /// <param name="dialogService">对话框服务。</param>
        public PluginManagerViewModel(
            Service.PluginManagerService service,
            IResourceService resource,
            IUiDispatcher uiDispatcher,
            IDialogService dialogService)
        {
            _service = service ?? throw new ArgumentNullException(nameof(service));
            _resource = resource ?? throw new ArgumentNullException(nameof(resource));
            _uiDispatcher = uiDispatcher ?? throw new ArgumentNullException(nameof(uiDispatcher));
            _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            var savedUrl = Config.PluginManagerServerURL;
            var savedPort = Config.PluginServerPort;
            ServerURL = _service.BuildFullUrl(savedUrl, savedPort);
            ManifestUrl = Config.PluginManifestUrl;
            _sourceMode = string.Equals(Config.PluginSourceMode, "tcp", StringComparison.OrdinalIgnoreCase)
                ? "tcp"
                : "https";

            SetStatus(R("key_PluginManager_NotConnected"), B("SubtleTextBrush", Brushes.Gray));
            PluginCountText = R("key_PluginManager_NotConnected");

            ConnectCommand = new YF_RelayCommand<object>(_ => _ = Connect(), _ => CanConnect);
            DisconnectCommand = new YF_RelayCommand<object>(_ => Disconnect(), _ => IsConnected);
            DownloadCommand = new YF_RelayCommand<YF_Model.RemotePluginInfo>(plugin => _ = DownloadPlugin(plugin));

            RemotePlugins.CollectionChanged += (_, _) => OnPropertyChanged(nameof(IsEmpty));
        }

        #endregion

        #region 连接/断开（AOP 入口）

        /// <summary>
        /// 连接到插件服务器，获取插件列表
        /// </summary>
        [Log(Level = LogLevel.Info, Message = "连接插件服务器")]
        public virtual async Task Connect()
        {
            var url = _service.NormalizeUrl(CurrentAddress);
            if (string.IsNullOrEmpty(url))
            {
                SetStatus(R("key_PluginManager_EnterAddress"), B("WarningBrush", Brushes.Orange));
                return;
            }

            if (IsTcpMode)
            {
                ServerURL = url;
                Config.PluginManagerServerURL = url;
            }
            else
            {
                ManifestUrl = url;
                Config.PluginManifestUrl = url;
            }
            Config.PluginSourceMode = _sourceMode;
            OnPropertyChanged(nameof(CurrentAddress));

            SetStatus(R("key_PluginManager_Connecting"), B("AccentBrush", Brushes.DodgerBlue));

            try
            {
                var plugins = IsTcpMode
                    ? await _service.FetchPluginListAsync(url)
                    : await _service.FetchPluginListFromManifestAsync(url);

                RemotePlugins.Clear();
                foreach (var p in plugins)
                    RemotePlugins.Add(p);

                IsConnected = true;
                SetStatus(RF("key_PluginManager_Connected", RemotePlugins.Count), B("SuccessBrush", Brushes.Green));
                PluginCountText = RF("key_PluginManager_AvailablePlugins", RemotePlugins.Count);
            }
            catch (HttpRequestException ex)
            {
                SetStatus(RF("key_PluginManager_ConnectFailed", ex.Message), B("DangerBrush", Brushes.Red));
            }
            catch (TaskCanceledException)
            {
                SetStatus(R("key_PluginManager_Timeout"), B("DangerBrush", Brushes.Red));
            }
            catch (Exception ex)
            {
                SetStatus(RF("key_PluginManager_Error", ex.Message), B("DangerBrush", Brushes.Red));
            }
        }

        /// <summary>
        /// 断开连接，取消所有下载并清空列表
        /// </summary>
        [Log(Level = LogLevel.Info, Message = "断开插件服务器")]
        public virtual void Disconnect()
        {
            foreach (var plugin in RemotePlugins)
            {
                plugin.Cts?.Cancel();
                plugin.Cts?.Dispose();
                plugin.Cts = null;
                plugin.IsDownloading = false;
            }

            RemotePlugins.Clear();
            IsConnected = false;
            SetStatus(R("key_PluginManager_NotConnected"), B("SubtleTextBrush", Brushes.Gray));
            PluginCountText = R("key_PluginManager_NotConnected");
            DownloadStatusText = "";
        }

        #endregion

        #region 下载（AOP 入口）

        /// <summary>
        /// 下载指定插件
        /// </summary>
        [Log(Level = LogLevel.Info, Message = "下载插件")]
        public virtual async Task DownloadPlugin(YF_Model.RemotePluginInfo? pluginInfo)
        {
            if (pluginInfo == null) return;

            pluginInfo.IsDownloading = true;
            pluginInfo.DownloadProgress = 0;
            pluginInfo.Cts = new CancellationTokenSource();
            DownloadStatusText = RF("key_PluginManager_Downloading", pluginInfo.PluginName);

            var progress = new Progress<int>(p =>
            {
                _uiDispatcher.InvokeAsync(() => pluginInfo.DownloadProgress = p);
            });

            try
            {
                if (!string.IsNullOrWhiteSpace(pluginInfo.DownloadUrl))
                {
                    await _service.InstallPluginFromUrlAsync(
                        pluginInfo.FolderName,
                        pluginInfo.DownloadUrl,
                        pluginInfo.TotalSize,
                        pluginInfo.Sha256,
                        pluginInfo.Version,
                        pluginInfo.ManifestKeyId,
                        progress,
                        pluginInfo.Cts.Token);
                }
                else
                {
                    await _service.InstallPluginAsync(
                        pluginInfo.FolderName, progress, pluginInfo.Cts.Token);
                }

                await _uiDispatcher.InvokeAsync(() =>
                {
                    pluginInfo.IsDownloading = false;
                    pluginInfo.IsInstalled = true;
                    pluginInfo.DownloadProgress = 100;
                    DownloadStatusText = RF("key_PluginManager_InstallComplete", pluginInfo.PluginName);
                });
            }
            catch (OperationCanceledException)
            {
                await _uiDispatcher.InvokeAsync(() =>
                {
                    pluginInfo.IsDownloading = false;
                    pluginInfo.DownloadProgress = 0;
                    DownloadStatusText = RF("key_PluginManager_DownloadCancelled", pluginInfo.PluginName);
                });
            }
            catch (Exception ex)
            {
                await _uiDispatcher.InvokeAsync(() =>
                {
                    pluginInfo.IsDownloading = false;
                    pluginInfo.DownloadProgress = 0;
                    DownloadStatusText = RF("key_PluginManager_DownloadFailed", ex.Message);
                    _dialogService.ShowError(
                        R("key_PluginManager_Title"),
                        RF("key_PluginManager_DownloadFailed", ex.Message));
                });
            }
            finally
            {
                pluginInfo.Cts?.Dispose();
                pluginInfo.Cts = null;
            }
        }

        #endregion

        #region 模式切换

        /// <summary>
        /// 切换 TCP/HTTPS 来源模式，并刷新地址框和提示。
        /// </summary>
        /// <param name="mode">tcp 或 https</param>
        private void SetSourceMode(string mode)
        {
            string normalized = string.Equals(mode, "tcp", StringComparison.OrdinalIgnoreCase)
                ? "tcp"
                : "https";
            if (string.Equals(_sourceMode, normalized, StringComparison.OrdinalIgnoreCase))
                return;

            _sourceMode = normalized;
            Config.PluginSourceMode = normalized;
            OnPropertyChanged(nameof(IsTcpMode));
            OnPropertyChanged(nameof(IsHttpsMode));
            OnPropertyChanged(nameof(CurrentAddress));
            OnPropertyChanged(nameof(AddressLabel));
            OnPropertyChanged(nameof(ModeHint));

            if (IsConnected)
                Disconnect();
        }

        #endregion

        #region 状态更新

        /// <summary>
        /// 更新状态文本和指示灯颜色
        /// </summary>
        private void SetStatus(string text, Brush color)
        {
            StatusText = text;
            StatusBrush = color;
        }

        #endregion
    }
}
