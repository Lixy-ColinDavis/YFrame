using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;
using YF_Manager;

namespace YFrame.Service.Device;

/// <summary>
/// 向 YServer 记录当前登录用户正在使用本机。
/// 由硬件检测成功后触发；登录/自动登录本身不调用本服务。
/// 服务端从 Token 解析用户 id，客户端只上报设备名称，不发送用户 id。
/// </summary>
public static class DeviceUsageService
{
    /// <summary>设备使用记录接口路径。</summary>
    private const string UsagePath = "api/v1/device/usage";

    /// <summary>进程内复用的 HTTP 客户端。</summary>
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(15)
    };

    /// <summary>
    /// 上报当前登录用户在本机上的使用记录。
    /// 失败只写日志，不影响登录、自动登录和工作流同步。
    /// </summary>
    /// <param name="token">当前登录 Token。</param>
    /// <param name="deviceName">可选的设备名称；为空时使用当前计算机名。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public static async Task RecordAsync(
        string token,
        string? deviceName = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
            return;

        string resolvedDeviceName = string.IsNullOrWhiteSpace(deviceName)
            ? Environment.MachineName.Trim()
            : deviceName.Trim();
        if (resolvedDeviceName.Length == 0)
            return;

        string configured = (Config.HardwareServerUrl ?? string.Empty).Trim();
        if (!Uri.TryCreate(configured, UriKind.Absolute, out Uri? baseUri)
            || (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps))
        {
            YF_Manager_Main.logger?.ErrorInfo(
                "DeviceUsage",
                "HardwareServerUrl 配置无效，跳过设备使用记录。");
            return;
        }

        try
        {
            string requestUrl = $"{configured.TrimEnd('/')}/{UsagePath}";
            using var request = new HttpRequestMessage(HttpMethod.Post, requestUrl)
            {
                Content = JsonContent.Create(new { deviceName = resolvedDeviceName })
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            using HttpResponseMessage response = await Http
                .SendAsync(request, cancellationToken)
                .ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                YF_Manager_Main.logger?.ErrorInfo(
                    "DeviceUsage",
                    "设备使用记录失败：登录已失效。");
                return;
            }

            if (!response.IsSuccessStatusCode)
            {
                string body = await response.Content
                    .ReadAsStringAsync(cancellationToken)
                    .ConfigureAwait(false);
                if (body.Length > 500)
                    body = body[..500];
                YF_Manager_Main.logger?.ErrorInfo(
                    "DeviceUsage",
                    $"设备使用记录失败 HTTP {(int)response.StatusCode}：{body}");
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            YF_Manager_Main.logger?.ErrorInfo(
                "DeviceUsage",
                "设备使用记录异常：" + ex.Message);
        }
    }
}
