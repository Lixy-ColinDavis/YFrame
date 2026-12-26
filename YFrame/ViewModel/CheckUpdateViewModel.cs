using System;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Input;
using YF_Manager;
using YFrame.Service;
using YFrame.Service.Abstractions;

namespace YFrame.ViewModel;

/// <summary>
/// 检查更新窗口 ViewModel：负责版本检查、状态切换和启动更新器。
/// </summary>
public sealed class CheckUpdateViewModel : ViewModelBase
{
    private readonly IUpdateService _updateService;
    private readonly IWindowService _windowService;
    private readonly IDialogService _dialogService;
    private readonly string _localVersion;

    private string _currentVersionText = string.Empty;
    private string _newVersionText = string.Empty;
    private string _statusText = string.Empty;
    private bool _showForceUpdate;
    private bool _showUpdate;
    private bool _showCloseOnly;

    /// <summary>本地版本展示文本。</summary>
    public string CurrentVersionText
    {
        get => _currentVersionText;
        private set => SetProperty(ref _currentVersionText, value);
    }

    /// <summary>远端版本展示文本。</summary>
    public string NewVersionText
    {
        get => _newVersionText;
        private set => SetProperty(ref _newVersionText, value);
    }

    /// <summary>当前状态提示文本。</summary>
    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    /// <summary>是否显示强制更新按钮。</summary>
    public bool ShowForceUpdate
    {
        get => _showForceUpdate;
        private set => SetProperty(ref _showForceUpdate, value);
    }

    /// <summary>是否显示立即更新按钮。</summary>
    public bool ShowUpdate
    {
        get => _showUpdate;
        private set => SetProperty(ref _showUpdate, value);
    }

    /// <summary>是否显示关闭按钮。</summary>
    public bool ShowCloseOnly
    {
        get => _showCloseOnly;
        private set => SetProperty(ref _showCloseOnly, value);
    }

    /// <summary>立即更新命令。</summary>
    public ICommand UpdateCommand { get; }

    /// <summary>强制更新命令。</summary>
    public ICommand ForceUpdateCommand { get; }

    /// <summary>创建检查更新 ViewModel。</summary>
    /// <param name="updateService">更新服务。</param>
    /// <param name="windowService">窗口与应用生命周期服务。</param>
    /// <param name="dialogService">对话框服务。</param>
    public CheckUpdateViewModel(
        IUpdateService updateService,
        IWindowService windowService,
        IDialogService dialogService)
    {
        _updateService = updateService;
        _windowService = windowService;
        _dialogService = dialogService;

        _localVersion = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.0.0";
        CurrentVersionText = $"当前 {_localVersion}";
        NewVersionText = "最新版本 --";
        StatusText = "正在检查更新...";
        ShowCloseOnly = true;

        UpdateCommand = new YF_RelayCommand(() => StartUpdater(force: false));
        ForceUpdateCommand = new YF_RelayCommand(() => StartUpdater(force: true));
    }

    /// <summary>执行远端版本检查并刷新窗口状态。</summary>
    public async Task CheckAsync()
    {
        SetCheckingState();
        try
        {
            var result = await _updateService.CheckAsync(_localVersion);
            if (result == null)
            {
                SetFailedState("检查更新失败：无法获取远端版本信息，请稍后重试。");
                return;
            }

            NewVersionText = $"最新版本 {result.CurrentVersion}";
            if (result.ShouldPrompt)
            {
                SetUpdateAvailableState($"发现新版本 {result.CurrentVersion}，是否立即更新？");
            }
            else
            {
                SetUpToDateState(
                    $"当前已是最新版本 {result.CurrentVersion}。如需重新应用增量更新，可点击「强制更新」。");
            }
        }
        catch
        {
            SetFailedState("检查更新失败：发生未知错误，请稍后重试。");
        }
    }

    /// <summary>切换为检查中状态。</summary>
    private void SetCheckingState()
    {
        StatusText = "正在检查更新...";
        ShowForceUpdate = false;
        ShowUpdate = false;
        ShowCloseOnly = true;
    }

    /// <summary>切换为已是最新状态。</summary>
    /// <param name="message">状态文本。</param>
    private void SetUpToDateState(string message)
    {
        StatusText = message;
        ShowForceUpdate = true;
        ShowUpdate = false;
        ShowCloseOnly = true;
    }

    /// <summary>切换为发现新版本状态。</summary>
    /// <param name="message">状态文本。</param>
    private void SetUpdateAvailableState(string message)
    {
        StatusText = message;
        ShowForceUpdate = false;
        ShowUpdate = true;
        ShowCloseOnly = true;
    }

    /// <summary>切换为检查失败状态。</summary>
    /// <param name="message">状态文本。</param>
    private void SetFailedState(string message)
    {
        StatusText = message;
        ShowForceUpdate = false;
        ShowUpdate = false;
        ShowCloseOnly = true;
    }

    /// <summary>启动更新器；成功后关闭当前应用以释放文件。</summary>
    /// <param name="force">是否强制更新。</param>
    private void StartUpdater(bool force)
    {
        if (_updateService.TryStartUpdater(out string error, force))
        {
            _windowService.Shutdown();
            return;
        }

        _dialogService.ShowError(
            "YFrame 更新",
            $"无法启动更新程序：\n{error}");
    }
}
