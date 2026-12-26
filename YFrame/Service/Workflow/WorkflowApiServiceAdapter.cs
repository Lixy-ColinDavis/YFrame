using System.Threading;
using System.Threading.Tasks;
using YFrame.Service.Abstractions;

namespace YFrame.Service.Workflow;

/// <summary>
/// 工作流同步服务的可注入适配器，内部仍复用原静态 HTTP 客户端。
/// </summary>
public sealed class WorkflowApiServiceAdapter : IWorkflowApiService
{
    /// <summary>上传当前用户工作流。</summary>
    /// <param name="token">当前登录 Token。</param>
    /// <param name="workflowJson">完整工作流 JSON。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>上传结果。</returns>
    public Task<WorkflowSyncResult> UploadAsync(
        string token,
        string workflowJson,
        CancellationToken cancellationToken = default)
        => WorkflowApiService.UploadAsync(token, workflowJson, cancellationToken);

    /// <summary>下载当前用户工作流。</summary>
    /// <param name="token">当前登录 Token。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>下载结果。</returns>
    public Task<WorkflowSyncResult> DownloadAsync(
        string token,
        CancellationToken cancellationToken = default)
        => WorkflowApiService.DownloadAsync(token, cancellationToken);
}
