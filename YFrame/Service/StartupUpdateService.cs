using System;
using System.Reflection;
using System.Threading.Tasks;
using YF_Manager;
using YFrame.Service.Abstractions;

namespace YFrame.Service;

/// <summary>
/// 应用启动阶段更新检查服务：只负责判断是否需要更新和启动更新器，窗口和提示通过服务抽象完成。
/// </summary>
public sealed class StartupUpdateService : IStartupUpdateService
{
    private readonly IUpdateService _updateService;
    private readonly IWindowService _windowService;
    private readonly IDialogService _dialogService;
    private readonly YF_Manager_Log _logger;

    /// <summary>创建启动更新检查服务。</summary>
    /// <param name="updateService">更新服务。</param>
    /// <param name="windowService">窗口服务。</param>
    /// <param name="dialogService">对话框服务。</param>
    /// <param name="logger">日志服务。</param>
    public StartupUpdateService(
        IUpdateService updateService,
        IWindowService windowService,
        IDialogService dialogService,
        YF_Manager_Log logger)
    {
        _updateService = updateService;
        _windowService = windowService;
        _dialogService = dialogService;
        _logger = logger;
    }

    /// <summary>检查远端版本并按用户选择启动更新器。</summary>
    /// <returns>true 表示继续启动主窗口；false 表示应关闭当前应用。</returns>
    public async Task<bool> CheckForUpdatesAsync()
    {
        try
        {
            string localVersion = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.0.0";
            UpdateCheckResult? update = await _updateService.CheckAsync(localVersion);
            if (update == null || !update.ShouldPrompt)
                return true;

            bool accepted = _windowService.ShowUpdatePrompt(localVersion, update.CurrentVersion);
            if (accepted)
            {
                if (_updateService.TryStartUpdater(out string error))
                    return false;

                _dialogService.ShowError(
                    "YFrame 更新",
                    $"无法启动更新程序：\n{error}");
                return true;
            }

            // 用户选择“不更新”：记录远端版本和三天截止时间。
            _updateService.SaveSkip(update.CurrentVersion);
            return true;
        }
        catch (Exception ex)
        {
            // 更新流程异常不能阻断主程序启动。
            _logger.ErrorInfo("CheckForUpdatesAsync", ex.Message);
            return true;
        }
    }
}
