using System.Threading;
using System.Threading.Tasks;
using YFrame.Model;
using YFrame.Service.Hardware;

namespace YFrame.Service.CloudBase;

/// <summary>
/// 兼容旧调用入口：硬件信息上报已从 CloudBase 迁移到 YServer。
/// 新代码请直接调用 <see cref="HardwareReportService"/>；
/// 保留这个类只是为了兼容可能仍在引用旧类型名的代码，内部不再读取 API Key。
/// </summary>
[Obsolete("硬件信息上报已迁移到 YServer，请改用 HardwareReportService.UploadAsync。")]
public static class CloudBaseHardwareService
{
    /// <summary>
    /// 将硬件扫描结果转发到新的 YServer 上报服务。
    /// </summary>
    /// <param name="snapshot">硬件扫描快照。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>上报任务的异步结果；失败时内部已记录日志，不会抛出。</returns>
    public static Task UploadAsync(
        HardwareInfoSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        return HardwareReportService.UploadAsync(snapshot, cancellationToken);
    }
}
