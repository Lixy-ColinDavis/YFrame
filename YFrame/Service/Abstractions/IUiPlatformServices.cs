using System;
using System.Threading.Tasks;

namespace YFrame.Service.Abstractions;

/// <summary>
/// 应用资源与本地化文本服务，隔离 ViewModel 对 Application.Current 的直接访问。
/// </summary>
public interface IResourceService
{
    /// <summary>尝试读取本地化字符串。</summary>
    /// <param name="key">资源键。</param>
    /// <returns>本地化文本；不存在时返回 null。</returns>
    string? TryGetString(string key);

    /// <summary>读取本地化字符串。</summary>
    /// <param name="key">资源键。</param>
    /// <returns>本地化文本；不存在时返回资源键本身。</returns>
    string GetString(string key);

    /// <summary>读取本地化字符串并格式化。</summary>
    /// <param name="key">资源键。</param>
    /// <param name="args">格式化参数。</param>
    /// <returns>格式化后的文本。</returns>
    string Format(string key, params object[] args);

    /// <summary>读取主题等资源对象。</summary>
    /// <typeparam name="T">资源对象类型。</typeparam>
    /// <param name="key">资源键。</param>
    /// <returns>资源对象；不存在或类型不匹配时返回 null。</returns>
    T? GetResource<T>(string key) where T : class;
}

/// <summary>
/// 剪贴板服务，隔离 ViewModel 对 Clipboard 的直接访问。
/// </summary>
public interface IClipboardService
{
    /// <summary>把文本复制到剪贴板。</summary>
    /// <param name="text">待复制的文本。</param>
    void SetText(string text);
}

/// <summary>
/// 文件选择对话框服务，隔离 ViewModel 对 OpenFileDialog 的直接访问。
/// </summary>
public interface IFileDialogService
{
    /// <summary>打开单文件选择对话框。</summary>
    /// <param name="title">对话框标题。</param>
    /// <param name="filter">文件过滤条件。</param>
    /// <returns>选中的文件路径；取消时返回 null。</returns>
    string? ShowOpenFile(string title, string filter);
}

/// <summary>
/// 文件系统服务，隔离 ViewModel 对 System.IO 的直接访问。
/// </summary>
public interface IFileSystemService
{
    /// <summary>判断文件是否存在。</summary>
    /// <param name="path">文件路径。</param>
    /// <returns>存在返回 true。</returns>
    bool Exists(string path);

    /// <summary>读取文件大小和最后修改时间。</summary>
    /// <param name="path">文件路径。</param>
    /// <returns>文件信息；读取失败时返回 null。</returns>
    FileSystemFileInfo? GetFileInfo(string path);

    /// <summary>确保目录存在。</summary>
    /// <param name="path">目录路径。</param>
    void CreateDirectory(string path);

    /// <summary>把文本写入文件，使用无 BOM UTF-8。</summary>
    /// <param name="path">目标路径。</param>
    /// <param name="contents">文件内容。</param>
    void WriteAllText(string path, string contents);

    /// <summary>移动文件。</summary>
    /// <param name="sourceFileName">源路径。</param>
    /// <param name="destFileName">目标路径。</param>
    /// <param name="overwrite">是否覆盖目标。</param>
    void Move(string sourceFileName, string destFileName, bool overwrite);

    /// <summary>读取文件文本。</summary>
    /// <param name="path">文件路径。</param>
    /// <returns>文件内容。</returns>
    string ReadAllText(string path);
}

/// <summary>
/// 文件系统返回的文件信息。
/// </summary>
/// <param name="Length">文件字节数。</param>
/// <param name="LastWriteTime">最后修改时间。</param>
public sealed record FileSystemFileInfo(long Length, System.DateTime LastWriteTime);

/// <summary>
/// 应用生命周期服务，隔离 ViewModel 对 Application.Current.Exit 的直接访问。
/// </summary>
public interface IApplicationLifetime
{
    /// <summary>应用即将退出时触发。</summary>
    event EventHandler? Exit;

    /// <summary>请求关闭应用。</summary>
    void Shutdown();
}

/// <summary>
/// 全局键盘钩子服务，隔离 ViewModel 对 Win32 低级键盘钩子的直接访问。
/// </summary>
public interface IGlobalKeyboardHookService
{
    /// <summary>物理按键按下时触发，参数为统一后的按键标识。</summary>
    event Action<string>? KeyPressed;

    /// <summary>安装全局键盘钩子。</summary>
    /// <returns>安装成功返回 true。</returns>
    bool Start();

    /// <summary>卸载全局键盘钩子并清理按键状态。</summary>
    void Stop();
}

/// <summary>
/// 键盘输入模拟服务，隔离 ViewModel 对 SendInput 的直接访问。
/// </summary>
public interface IInputSimulatorService
{
    /// <summary>模拟按下并释放一个虚拟键。</summary>
    /// <param name="virtualKey">虚拟键码。</param>
    void SendKey(ushort virtualKey);
}
