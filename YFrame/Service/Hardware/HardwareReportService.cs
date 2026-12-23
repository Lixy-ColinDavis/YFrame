using System;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;
using YF_Manager;
using YFrame.Model;
using YFrame.Service.Auth;
using YFrame.Service.Device;
using YFrame.Service.Telemetry;

namespace YFrame.Service.Hardware;

/// <summary>
/// 将硬件扫描结果上报到 YServer 的硬件上传接口。
/// 硬件上传接口本身不需要鉴权；上传成功后如果当前已登录，再调用设备使用记录接口写入 last_user_id。
/// 上传失败只记录日志，不抛给硬件页面，避免影响本地扫描结果。
/// </summary>
public static class HardwareReportService
{
    /// <summary>YServer 提供的唯一写入接口路径。</summary>
    private const string UploadPath = "api/v1/hardware/upload";

    /// <summary>进程内复用的 HTTP 客户端，超时时间避免网络异常时长时间挂起。</summary>
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(15)
    };

    /// <summary>
    /// 上传一次硬件快照。
    /// 设备名称由服务端用于判断新增还是更新；上传失败只记录日志，不抛出异常。
    /// </summary>
    /// <param name="snapshot">硬件扫描快照。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public static async Task UploadAsync(
        HardwareInfoSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        string serverUrl = (Config.HardwareServerUrl ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(serverUrl))
        {
            DebugWrite("未配置 HardwareServerUrl，跳过硬件信息上报。");
            return;
        }

        // 只接受完整的 http/https 地址，避免把非法配置拼成相对路径后请求到错误目标。
        if (!Uri.TryCreate(serverUrl, UriKind.Absolute, out Uri? baseUri)
            || (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps))
        {
            YF_Manager_Main.logger?.ErrorInfo(
                "HardwareUpload",
                $"HardwareServerUrl 配置无效：{serverUrl}");
            return;
        }

        // 服务器地址允许带反向代理前缀；这里保留原有路径，只在末尾追加固定上传路径。
        string requestUrl = $"{serverUrl.TrimEnd('/')}/{UploadPath}";
        if (!Uri.TryCreate(requestUrl, UriKind.Absolute, out Uri? uploadUri))
        {
            YF_Manager_Main.logger?.ErrorInfo(
                "HardwareUpload",
                $"硬件上传地址无效：{requestUrl}");
            return;
        }

        using Activity? activity = TelemetryService.StartActivity("hardware.upload");
        activity?.SetTag("hardware.server_url", baseUri.ToString());

        try
        {
            string deviceName = BuildDeviceName(snapshot);
            activity?.SetTag("hardware.device_name", deviceName);

            // 字段名与 YServer 的 HardwareUploadRequest 保持一致；
            // 客户端不发送任何 API Key 或自定义鉴权头。
            var payload = new
            {
                deviceName,
                cpu = BuildCpu(snapshot),
                gpu = BuildGpu(snapshot),
                memory = BuildMemory(snapshot),
                disk = BuildDisk(snapshot)
            };

            using var request = new HttpRequestMessage(HttpMethod.Post, uploadUri)
            {
                Content = JsonContent.Create(payload)
            };

            using HttpResponseMessage response = await Http
                .SendAsync(request, cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                string body = await response.Content
                    .ReadAsStringAsync(cancellationToken)
                    .ConfigureAwait(false);
                if (body.Length > 1000)
                {
                    body = body[..1000];
                }

                activity?.SetTag("hardware.success", false);
                activity?.SetTag("hardware.http_status", (int)response.StatusCode);
                activity?.SetTag("hardware.error", body);
                activity?.SetStatus(
                    ActivityStatusCode.Error,
                    $"YServer 上传失败 HTTP {(int)response.StatusCode}");

                YF_Manager_Main.logger?.ErrorInfo(
                    "HardwareUpload",
                    $"YServer 上传失败 HTTP {(int)response.StatusCode}：{body}");
            }
            else
            {
                activity?.SetTag("hardware.success", true);

                // 硬件检测成功上报后才绑定最后使用用户；未登录时只保留硬件信息，不改 device.last_user_id。
                AuthSession? session = AuthSession.Current;
                if (session is not null)
                {
                    await DeviceUsageService
                        .RecordAsync(session.Token, deviceName, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex)
        {
            // 网络、服务器异常都不能影响本地硬件扫描页面。
            activity?.SetTag("hardware.success", false);
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);

            YF_Manager_Main.logger?.ErrorInfo("HardwareUpload", ex.Message);
        }
    }

    /// <summary>构造设备名称，优先使用 WMI 计算机名。</summary>
    /// <param name="snapshot">硬件扫描快照。</param>
    /// <returns>用于服务端匹配记录的设备名称。</returns>
    private static string BuildDeviceName(HardwareInfoSnapshot snapshot)
    {
        string name = snapshot.System.ComputerName;
        return string.IsNullOrWhiteSpace(name) ? Environment.MachineName : name;
    }

    /// <summary>构造 CPU 摘要文本。</summary>
    /// <param name="snapshot">硬件扫描快照。</param>
    /// <returns>包含型号、核心数和主频的 CPU 摘要。</returns>
    private static string BuildCpu(HardwareInfoSnapshot snapshot)
    {
        var cpu = snapshot.Cpu;
        if (string.IsNullOrWhiteSpace(cpu.Name))
        {
            return "未知";
        }

        string frequency = cpu.ClockMHz > 0 ? $" @ {cpu.ClockMHz}MHz" : string.Empty;
        return $"{cpu.Name} ({cpu.Cores}C/{cpu.Threads}T){frequency}";
    }

    /// <summary>构造全部 GPU 名称，多显卡用分隔符连接。</summary>
    /// <param name="snapshot">硬件扫描快照。</param>
    /// <returns>用“ | ”连接的 GPU 名称摘要。</returns>
    private static string BuildGpu(HardwareInfoSnapshot snapshot)
    {
        string names = string.Join(" | ", snapshot.Gpus
            .Select(g => g.Name)
            .Where(name => !string.IsNullOrWhiteSpace(name)));
        return string.IsNullOrWhiteSpace(names) ? "未检测到" : names;
    }

    /// <summary>构造内存容量与内存条数量摘要。</summary>
    /// <param name="snapshot">硬件扫描快照。</param>
    /// <returns>容量（GB）及内存条数量的摘要文本。</returns>
    private static string BuildMemory(HardwareInfoSnapshot snapshot)
    {
        double totalGb = snapshot.Memory.TotalBytes / 1024d / 1024d / 1024d;
        int moduleCount = snapshot.Memory.Modules.Count;
        return moduleCount > 0
            ? $"{totalGb:F1} GB ({moduleCount} 条)"
            : $"{totalGb:F1} GB";
    }

    /// <summary>构造全部磁盘摘要，多磁盘用分隔符连接。</summary>
    /// <param name="snapshot">硬件扫描快照。</param>
    /// <returns>每块磁盘的型号、容量、接口和介质摘要；未检测到时返回“未检测到”。</returns>
    private static string BuildDisk(HardwareInfoSnapshot snapshot)
    {
        if (snapshot.Disks.Count == 0)
        {
            return "未检测到";
        }

        return string.Join(" | ", snapshot.Disks.Select(disk =>
        {
            double sizeGb = disk.SizeBytes / 1024d / 1024d / 1024d;
            string bus = !string.IsNullOrWhiteSpace(disk.BusTypeText)
                ? disk.BusTypeText
                : disk.InterfaceType;
            string media = !string.IsNullOrWhiteSpace(disk.MediaTypeText)
                ? disk.MediaTypeText
                : disk.MediaType;
            string model = string.IsNullOrWhiteSpace(disk.Model) ? "未知型号" : disk.Model;
            return $"{model} {sizeGb:F1}GB {bus} {media}".Trim();
        }));
    }

    /// <summary>输出调试信息，便于定位未配置或缺少字段的情况。</summary>
    /// <param name="message">调试消息。</param>
    private static void DebugWrite(string message)
    {
        System.Diagnostics.Debug.WriteLine($"[HardwareReport] {message}");
    }
}
