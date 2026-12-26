using System.Threading;
using System.Threading.Tasks;
using YFrame.Model;
using YFrame.Service.Abstractions;

namespace YFrame.Service.Hardware;

/// <summary>
/// 硬件上报服务的可注入适配器，内部仍复用原静态 YServer 上传实现。
/// </summary>
public sealed class HardwareReportServiceAdapter : IHardwareReportService
{
    /// <summary>上传一次硬件快照。</summary>
    /// <param name="snapshot">硬件快照。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>上传任务。</returns>
    public Task UploadAsync(
        HardwareInfoSnapshot snapshot,
        CancellationToken cancellationToken = default)
        => HardwareReportService.UploadAsync(snapshot, cancellationToken);
}
