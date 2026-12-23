using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using YF_Manager;

namespace YFrame.Service.Workflow;

/// <summary>
/// 工作流同步相关错误的分类，界面根据分类显示本地化提示。
/// </summary>
public enum WorkflowSyncError
{
    /// <summary>没有错误。</summary>
    None,

    /// <summary>Token 缺失或已失效。</summary>
    Unauthorized,

    /// <summary>YServer 地址无效。</summary>
    InvalidServerUrl,

    /// <summary>网络异常或请求超时。</summary>
    Network,

    /// <summary>服务器返回异常状态。</summary>
    Server,

    /// <summary>其他未分类错误。</summary>
    Unknown
}

/// <summary>
/// 工作流同步操作结果。
/// </summary>
/// <param name="Success">是否成功。</param>
/// <param name="Json">下载成功时返回的工作流 JSON；服务器没有记录时为 null。</param>
/// <param name="Error">失败类型。</param>
/// <param name="Detail">仅用于日志排查的详细原因。</param>
public sealed record WorkflowSyncResult(
    bool Success,
    string? Json,
    WorkflowSyncError Error,
    string? Detail)
{
    /// <summary>构造成功结果。</summary>
    /// <param name="json">下载得到的工作流 JSON，上传成功时可为 null。</param>
    /// <returns>成功结果。</returns>
    public static WorkflowSyncResult Ok(string? json = null)
        => new(true, json, WorkflowSyncError.None, null);

    /// <summary>构造失败结果。</summary>
    /// <param name="error">失败类型。</param>
    /// <param name="detail">可选详细原因。</param>
    /// <returns>失败结果。</returns>
    public static WorkflowSyncResult Fail(WorkflowSyncError error, string? detail = null)
        => new(false, null, error, detail);
}

/// <summary>
/// 访问 YServer 工作流同步接口的 HTTP 客户端。
/// 上传和下载都使用当前登录 Token，每个用户只读写自己的工作流。
/// </summary>
public static class WorkflowApiService
{
    /// <summary>工作流同步接口路径。</summary>
    private const string WorkflowPath = "api/v1/workflow";

    /// <summary>进程内复用的工作流同步 HTTP 客户端。</summary>
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(20)
    };

    /// <summary>
    /// 上传当前用户的完整工作流文档。
    /// </summary>
    /// <param name="token">当前登录 Token。</param>
    /// <param name="workflowJson">完整 WorkflowDocument JSON。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>上传结果。</returns>
    public static async Task<WorkflowSyncResult> UploadAsync(
        string token,
        string workflowJson,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
            return WorkflowSyncResult.Fail(WorkflowSyncError.Unauthorized);
        if (!TryGetBaseUri(out Uri baseUri))
            return WorkflowSyncResult.Fail(WorkflowSyncError.InvalidServerUrl);

        try
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Put,
                BuildEndpointUri(baseUri, WorkflowPath))
            {
                Content = new StringContent(workflowJson, Encoding.UTF8, "application/json")
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            using HttpResponseMessage response = await Http
                .SendAsync(request, cancellationToken)
                .ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.Unauthorized)
                return WorkflowSyncResult.Fail(WorkflowSyncError.Unauthorized);
            if (!response.IsSuccessStatusCode)
                return WorkflowSyncResult.Fail(
                    WorkflowSyncError.Server,
                    $"HTTP {(int)response.StatusCode}");

            return WorkflowSyncResult.Ok();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (HttpRequestException ex)
        {
            LogError("上传工作流网络异常", ex);
            return WorkflowSyncResult.Fail(WorkflowSyncError.Network, ex.Message);
        }
        catch (TaskCanceledException ex)
        {
            LogError("上传工作流请求超时", ex);
            return WorkflowSyncResult.Fail(WorkflowSyncError.Network, ex.Message);
        }
        catch (Exception ex)
        {
            LogError("上传工作流异常", ex);
            return WorkflowSyncResult.Fail(WorkflowSyncError.Unknown, ex.Message);
        }
    }

    /// <summary>
    /// 下载当前用户的工作流文档。
    /// 服务器没有记录时返回成功且 Json 为 null，调用方应保留本地工作流。
    /// </summary>
    /// <param name="token">当前登录 Token。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>下载结果。</returns>
    public static async Task<WorkflowSyncResult> DownloadAsync(
        string token,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
            return WorkflowSyncResult.Fail(WorkflowSyncError.Unauthorized);
        if (!TryGetBaseUri(out Uri baseUri))
            return WorkflowSyncResult.Fail(WorkflowSyncError.InvalidServerUrl);

        try
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                BuildEndpointUri(baseUri, WorkflowPath));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            using HttpResponseMessage response = await Http
                .SendAsync(request, cancellationToken)
                .ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.Unauthorized)
                return WorkflowSyncResult.Fail(WorkflowSyncError.Unauthorized);
            if (response.StatusCode == HttpStatusCode.NotFound)
                return WorkflowSyncResult.Ok(null);
            if (!response.IsSuccessStatusCode)
                return WorkflowSyncResult.Fail(
                    WorkflowSyncError.Server,
                    $"HTTP {(int)response.StatusCode}");

            string json = await response.Content
                .ReadAsStringAsync(cancellationToken)
                .ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(json))
                return WorkflowSyncResult.Fail(WorkflowSyncError.Server, "工作流响应为空。");

            return WorkflowSyncResult.Ok(json);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (HttpRequestException ex)
        {
            LogError("下载工作流网络异常", ex);
            return WorkflowSyncResult.Fail(WorkflowSyncError.Network, ex.Message);
        }
        catch (TaskCanceledException ex)
        {
            LogError("下载工作流请求超时", ex);
            return WorkflowSyncResult.Fail(WorkflowSyncError.Network, ex.Message);
        }
        catch (Exception ex)
        {
            LogError("下载工作流异常", ex);
            return WorkflowSyncResult.Fail(WorkflowSyncError.Unknown, ex.Message);
        }
    }

    /// <summary>
    /// 读取并校验配置的 YServer 基础地址。
    /// </summary>
    /// <param name="baseUri">解析成功时输出基础地址。</param>
    /// <returns>配置有效返回 true。</returns>
    private static bool TryGetBaseUri(out Uri baseUri)
    {
        string configured = (Config.HardwareServerUrl ?? string.Empty).Trim();
        if (!Uri.TryCreate(configured, UriKind.Absolute, out Uri? parsed)
            || (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps))
        {
            baseUri = null!;
            return false;
        }

        baseUri = parsed;
        return true;
    }

    /// <summary>
    /// 在基础地址后拼接工作流接口路径，保留反向代理前缀。
    /// </summary>
    /// <param name="baseUri">YServer 基础地址。</param>
    /// <param name="relativePath">接口相对路径。</param>
    /// <returns>完整请求地址。</returns>
    private static Uri BuildEndpointUri(Uri baseUri, string relativePath)
    {
        return new Uri($"{baseUri.AbsoluteUri.TrimEnd('/')}/{relativePath}");
    }

    /// <summary>
    /// 记录工作流同步异常；日志不包含 Token 和工作流正文。
    /// </summary>
    /// <param name="message">日志说明。</param>
    /// <param name="ex">异常对象。</param>
    private static void LogError(string message, Exception ex)
    {
        YF_Manager_Main.logger?.ErrorInfo("WorkflowSync", $"{message}: {ex.Message}");
    }
}
