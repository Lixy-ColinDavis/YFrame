using System.IO;
using System.Text;
using YFrame.Service.Abstractions;

namespace YFrame.Service;

/// <summary>
/// 基于 System.IO 的文件系统服务实现。
/// </summary>
public sealed class SystemFileSystemService : IFileSystemService
{
    /// <summary>判断文件是否存在。</summary>
    /// <param name="path">文件路径。</param>
    /// <returns>存在返回 true。</returns>
    public bool Exists(string path) => File.Exists(path);

    /// <summary>读取文件大小和最后修改时间。</summary>
    /// <param name="path">文件路径。</param>
    /// <returns>文件信息；读取失败时返回 null。</returns>
    public FileSystemFileInfo? GetFileInfo(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return new FileSystemFileInfo(info.Length, info.LastWriteTime);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>确保目录存在。</summary>
    /// <param name="path">目录路径。</param>
    public void CreateDirectory(string path) => Directory.CreateDirectory(path);

    /// <summary>把文本写入文件，使用无 BOM UTF-8。</summary>
    /// <param name="path">目标路径。</param>
    /// <param name="contents">文件内容。</param>
    public void WriteAllText(string path, string contents)
        => File.WriteAllText(path, contents, new UTF8Encoding(false));

    /// <summary>移动文件。</summary>
    /// <param name="sourceFileName">源路径。</param>
    /// <param name="destFileName">目标路径。</param>
    /// <param name="overwrite">是否覆盖目标。</param>
    public void Move(string sourceFileName, string destFileName, bool overwrite)
        => File.Move(sourceFileName, destFileName, overwrite);

    /// <summary>读取文件文本。</summary>
    /// <param name="path">文件路径。</param>
    /// <returns>文件内容。</returns>
    public string ReadAllText(string path) => File.ReadAllText(path, Encoding.UTF8);
}
