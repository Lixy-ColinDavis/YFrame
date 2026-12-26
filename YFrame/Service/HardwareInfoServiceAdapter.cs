using YFrame.Model;
using YFrame.Service.Abstractions;

namespace YFrame.Service;

/// <summary>
/// 硬件信息读取服务的可注入适配器，内部仍复用原静态 WMI 采集实现。
/// </summary>
public sealed class HardwareInfoServiceAdapter : IHardwareInfoService
{
    /// <summary>读取一次当前计算机的硬件静态信息。</summary>
    /// <returns>硬件快照。</returns>
    public HardwareInfoSnapshot Load() => HardwareInfoService.Load();
}
