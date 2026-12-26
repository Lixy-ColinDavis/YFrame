using System.Threading;
using System.Threading.Tasks;
using YFrame.Service.Abstractions;

namespace YFrame.Service.Auth;

/// <summary>
/// 认证服务的可注入适配器，内部仍复用原静态 HTTP 客户端。
/// </summary>
public sealed class AuthApiServiceAdapter : IAuthApiService
{
    /// <summary>登录。</summary>
    /// <param name="username">用户名。</param>
    /// <param name="password">明文密码。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>登录结果。</returns>
    public Task<AuthLoginResult> LoginAsync(
        string username,
        string password,
        CancellationToken cancellationToken = default)
        => AuthApiService.LoginAsync(username, password, cancellationToken);

    /// <summary>校验 Token。</summary>
    /// <param name="token">原始 Token。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>有效会话；401 时返回 null。</returns>
    public Task<AuthSession?> ValidateTokenAsync(
        string token,
        CancellationToken cancellationToken = default)
        => AuthApiService.ValidateTokenAsync(token, cancellationToken);

    /// <summary>退出当前 Token。</summary>
    /// <param name="token">原始 Token。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>退出请求任务。</returns>
    public Task LogoutAsync(
        string token,
        CancellationToken cancellationToken = default)
        => AuthApiService.LogoutAsync(token, cancellationToken);
}
