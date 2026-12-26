using YFrame.Service.Abstractions;

namespace YFrame.Service.Auth;

/// <summary>
/// 基于 Windows DPAPI 的自动登录 Token 存储适配器。
/// </summary>
public sealed class DpapiAuthTokenStore : IAuthTokenStore
{
    /// <summary>读取本地自动登录数据。</summary>
    /// <returns>自动登录数据；读取失败时返回空对象。</returns>
    public StoredAuthToken Load() => AuthTokenStore.Load();

    /// <summary>保存本地自动登录数据。</summary>
    /// <param name="payload">自动登录数据。</param>
    /// <returns>保存成功返回 true。</returns>
    public bool Save(StoredAuthToken payload) => AuthTokenStore.Save(payload);

    /// <summary>清空本地自动登录数据。</summary>
    public void Clear() => AuthTokenStore.Clear();
}
