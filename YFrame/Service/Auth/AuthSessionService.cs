using YFrame.Service.Abstractions;

namespace YFrame.Service.Auth;

/// <summary>
/// 当前进程登录会话服务，包装现有静态 AuthSession.Current。
/// </summary>
public sealed class AuthSessionService : IAuthSessionService
{
    /// <summary>当前登录会话；未登录时为 null。</summary>
    public AuthSession? Current
    {
        get => AuthSession.Current;
        set => AuthSession.Current = value;
    }
}
