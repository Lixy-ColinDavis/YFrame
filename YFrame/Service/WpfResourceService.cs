using System.Windows;
using YFrame.Service.Abstractions;

namespace YFrame.Service;

/// <summary>
/// WPF 资源与本地化文本服务实现。
/// </summary>
public sealed class WpfResourceService : IResourceService
{
    /// <summary>尝试读取本地化字符串。</summary>
    /// <param name="key">资源键。</param>
    /// <returns>本地化文本；不存在时返回 null。</returns>
    public string? TryGetString(string key)
        => Application.Current?.TryFindResource(key) as string;

    /// <summary>读取本地化字符串。</summary>
    /// <param name="key">资源键。</param>
    /// <returns>本地化文本；不存在时返回资源键本身。</returns>
    public string GetString(string key)
        => TryGetString(key) ?? key;

    /// <summary>读取本地化字符串并格式化。</summary>
    /// <param name="key">资源键。</param>
    /// <param name="args">格式化参数。</param>
    /// <returns>格式化后的文本。</returns>
    public string Format(string key, params object[] args)
        => string.Format(GetString(key), args);

    /// <summary>读取主题等资源对象。</summary>
    /// <typeparam name="T">资源对象类型。</typeparam>
    /// <param name="key">资源键。</param>
    /// <returns>资源对象；不存在或类型不匹配时返回 null。</returns>
    public T? GetResource<T>(string key) where T : class
        => Application.Current?.TryFindResource(key) as T;
}
