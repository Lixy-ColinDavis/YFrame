namespace YFrame.Service.Auth
{
    /// <summary>
    /// 登录失败类型，界面根据该类型选择对应的本地化提示。
    /// </summary>
    public enum AuthErrorKind
    {
        /// <summary>没有错误。</summary>
        None,

        /// <summary>YServer 地址未配置或格式无效。</summary>
        InvalidServerUrl,

        /// <summary>用户名或密码错误。</summary>
        InvalidCredentials,

        /// <summary>无法连接服务器或请求超时。</summary>
        Network,

        /// <summary>服务器返回异常状态或响应格式不正确。</summary>
        Server,

        /// <summary>其他未分类错误。</summary>
        Unknown
    }

    /// <summary>
    /// 登录操作结果。
    /// </summary>
    /// <param name="Success">是否登录成功。</param>
    /// <param name="Session">成功时的登录会话。</param>
    /// <param name="Error">失败类型。</param>
    /// <param name="Detail">仅供日志排查的详细原因，不直接显示给用户。</param>
    public sealed record AuthLoginResult(
        bool Success,
        AuthSession? Session,
        AuthErrorKind Error,
        string? Detail)
    {
        /// <summary>构造成功结果。</summary>
        /// <param name="session">登录成功的会话。</param>
        /// <returns>成功结果。</returns>
        public static AuthLoginResult Ok(AuthSession session)
            => new(true, session, AuthErrorKind.None, null);

        /// <summary>构造失败结果。</summary>
        /// <param name="error">失败类型。</param>
        /// <param name="detail">可选详细原因。</param>
        /// <returns>失败结果。</returns>
        public static AuthLoginResult Fail(AuthErrorKind error, string? detail = null)
            => new(false, null, error, detail);
    }
}
