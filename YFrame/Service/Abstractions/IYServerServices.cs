using System.Threading;
using System.Threading.Tasks;
using YFrame.Model;
using YFrame.Service.Auth;
using YFrame.Service.Workflow;

namespace YFrame.Service.Abstractions;

/// <summary>
/// YServer 认证接口，供登录 ViewModel、主窗口 ViewModel 和启动流程使用。
/// </summary>
public interface IAuthApiService
{
    /// <summary>使用用户名和密码登录。</summary>
    /// <param name="username">用户名。</param>
    /// <param name="password">明文密码。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>登录结果。</returns>
    Task<AuthLoginResult> LoginAsync(
        string username,
        string password,
        CancellationToken cancellationToken = default);

    /// <summary>校验已保存的 Token，服务端明确判定无效时返回 null。</summary>
    /// <param name="token">原始 Token。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>有效会话；401 时返回 null。</returns>
    Task<AuthSession?> ValidateTokenAsync(
        string token,
        CancellationToken cancellationToken = default);

    /// <summary>通知 YServer 退出当前 Token，失败不抛出异常。</summary>
    /// <param name="token">原始 Token。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>退出请求任务。</returns>
    Task LogoutAsync(
        string token,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// 自动登录 Token 的本地存储抽象。
/// </summary>
public interface IAuthTokenStore
{
    /// <summary>读取本地保存的自动登录数据。</summary>
    /// <returns>自动登录数据；不存在或读取失败时返回空对象。</returns>
    StoredAuthToken Load();

    /// <summary>保存自动登录数据。</summary>
    /// <param name="payload">完整自动登录数据。</param>
    /// <returns>保存成功返回 true。</returns>
    bool Save(StoredAuthToken payload);

    /// <summary>清空本地自动登录数据。</summary>
    void Clear();
}

/// <summary>
/// 当前进程的登录会话服务，隔离 ViewModel 对静态 AuthSession 的直接依赖。
/// </summary>
public interface IAuthSessionService
{
    /// <summary>当前登录会话；未登录时为 null。</summary>
    AuthSession? Current { get; set; }
}

/// <summary>
/// YServer 工作流同步接口。
/// </summary>
public interface IWorkflowApiService
{
    /// <summary>上传当前用户的完整工作流文档。</summary>
    /// <param name="token">当前登录 Token。</param>
    /// <param name="workflowJson">完整工作流 JSON。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>上传结果。</returns>
    Task<WorkflowSyncResult> UploadAsync(
        string token,
        string workflowJson,
        CancellationToken cancellationToken = default);

    /// <summary>下载当前用户的工作流文档。</summary>
    /// <param name="token">当前登录 Token。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>下载结果；服务器没有记录时成功且 Json 为 null。</returns>
    Task<WorkflowSyncResult> DownloadAsync(
        string token,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// 版本检查与更新器启动服务。
/// </summary>
public interface IUpdateService
{
    /// <summary>检查远端版本。</summary>
    /// <param name="localVersion">本地版本号。</param>
    /// <param name="versionUrl">可选的版本清单地址。</param>
    /// <returns>检查结果；无法获取时返回 null。</returns>
    Task<UpdateCheckResult?> CheckAsync(string localVersion, string? versionUrl = null);

    /// <summary>记录用户跳过当前版本。</summary>
    /// <param name="currentVersion">远端当前版本号。</param>
    void SaveSkip(string currentVersion);

    /// <summary>启动更新器。</summary>
    /// <param name="error">失败原因。</param>
    /// <param name="force">是否强制更新。</param>
    /// <returns>更新器启动成功返回 true。</returns>
    bool TryStartUpdater(out string error, bool force = false);
}

/// <summary>
/// 硬件静态信息读取服务。
/// </summary>
public interface IHardwareInfoService
{
    /// <summary>读取一次当前计算机的硬件静态信息。</summary>
    /// <returns>硬件快照。</returns>
    HardwareInfoSnapshot Load();
}

/// <summary>
/// 硬件信息上报服务。
/// </summary>
public interface IHardwareReportService
{
    /// <summary>上传一次硬件快照。</summary>
    /// <param name="snapshot">硬件快照。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>上传任务。</returns>
    Task UploadAsync(
        HardwareInfoSnapshot snapshot,
        CancellationToken cancellationToken = default);
}
