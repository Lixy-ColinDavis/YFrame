using System.Threading.Tasks;
using YFrame.Service.Abstractions;

namespace YFrame.Service;

/// <summary>
/// 更新服务的可注入适配器，内部仍复用原静态更新实现。
/// </summary>
public sealed class UpdateServiceAdapter : IUpdateService
{
    /// <summary>检查远端版本。</summary>
    /// <param name="localVersion">本地版本号。</param>
    /// <param name="versionUrl">可选的版本清单地址。</param>
    /// <returns>检查结果；失败时返回 null。</returns>
    public Task<UpdateCheckResult?> CheckAsync(string localVersion, string? versionUrl = null)
        => UpdateService.CheckAsync(localVersion, versionUrl);

    /// <summary>记录跳过当前版本。</summary>
    /// <param name="currentVersion">远端当前版本号。</param>
    public void SaveSkip(string currentVersion) => UpdateService.SaveSkip(currentVersion);

    /// <summary>启动更新器。</summary>
    /// <param name="error">失败原因。</param>
    /// <param name="force">是否强制更新。</param>
    /// <returns>启动成功返回 true。</returns>
    public bool TryStartUpdater(out string error, bool force = false)
        => UpdateService.TryStartUpdater(out error, force);
}
