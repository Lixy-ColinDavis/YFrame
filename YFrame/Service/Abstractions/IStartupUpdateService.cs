using System.Threading.Tasks;

namespace YFrame.Service.Abstractions;

/// <summary>
/// 应用启动阶段的版本检查服务。
/// </summary>
public interface IStartupUpdateService
{
    /// <summary>检查远端版本并按用户选择启动更新器。</summary>
    /// <returns>true 表示继续启动主窗口；false 表示已启动更新器并应关闭当前应用。</returns>
    Task<bool> CheckForUpdatesAsync();
}
