using System;

namespace YFrame.Service.Auth
{
    /// <summary>
    /// 当前进程的登录会话信息。
    /// Token 只在内存和 DPAPI 加密文件中保存，不写入普通配置文件或日志。
    /// </summary>
    public sealed class AuthSession
    {
        /// <summary>当前登录会话；登录或自动登录成功后由 App 设置，退出登录后清空。</summary>
        public static AuthSession? Current { get; set; }

        /// <summary>服务端用户主键。</summary>
        public int UserId { get; init; }

        /// <summary>显示用的用户名。</summary>
        public string Username { get; init; } = string.Empty;

        /// <summary>用户角色，可为空。</summary>
        public string? Role { get; init; }

        /// <summary>访问受保护接口使用的 Bearer Token。</summary>
        public string Token { get; init; } = string.Empty;

        /// <summary>Token 过期时间，由服务端返回。</summary>
        public DateTimeOffset ExpiresAt { get; init; }
    }
}
