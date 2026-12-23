using System;

namespace YFrame.Service.Auth
{
    /// <summary>
    /// 保存在本机 DPAPI 文件中的自动登录数据。
    /// </summary>
    public sealed class StoredAuthToken
    {
        /// <summary>服务端签发的原始 Token；仅本机当前 Windows 用户可解密。</summary>
        public string? Token { get; set; }

        /// <summary>上次登录的用户名，用于自动登录失败后预填登录窗口。</summary>
        public string? Username { get; set; }

        /// <summary>Token 过期时间；过期后不再发起自动登录请求。</summary>
        public DateTimeOffset? ExpiresAt { get; set; }
    }
}
