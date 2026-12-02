using System.IO;
using System.Text.Json;

namespace YFrame.upload.cos.Models;

/// <summary>
/// 上传器本地配置，保存 Pack 输出根目录、密钥 CSV 路径和 COS 基础参数。
/// </summary>
public sealed class UploadSettings
{
    /// <summary>Pack 输出根目录，例如 ...\YFrame.Pack\bin\Release\net8.0-windows\output。</summary>
    public string PackOutputRoot { get; set; } = "output";

    /// <summary>SecretKey.csv 路径。</summary>
    public string SecretKeyFile { get; set; } =
        @"..\..\..\..\SigningKeys\coskey\SecretKey.csv";

    /// <summary>COS 存储桶。</summary>
    public string Bucket { get; set; } = "yfcos-1256976024";

    /// <summary>COS 地域。</summary>
    public string Region { get; set; } = "ap-beijing";

    /// <summary>发布环境：uat 或 pdt。</summary>
    public string Environment { get; set; } = "uat";

    /// <summary>本地插件目录，下面每个子文件夹对应一个插件。</summary>
    public string PluginSourceRoot { get; set; } =
        @"..\..\..\..\YFrame\bin\Release\net8.0-windows\plugins";

    /// <summary>插件 ZIP 和清单的本地输出目录。</summary>
    public string PluginZipOutputRoot { get; set; } = "PluginPackages";

    /// <summary>COS 上的插件目录前缀。</summary>
    public string PluginRemotePrefix { get; set; } = "YFrame/plugins/file";

    /// <summary>插件包和清单的公开访问根地址。</summary>
    public string PluginBaseUrl { get; set; } =
        "https://yfcos-1256976024.cos.ap-beijing.myqcloud.com/YFrame/plugins/file";

    /// <summary>COS 上 plugins.json 的独立目录前缀。</summary>
    public string PluginManifestRemotePrefix { get; set; } = "YFrame/plugins";

    /// <summary>plugins.json 的公开访问根地址。</summary>
    public string PluginManifestBaseUrl { get; set; } =
        "https://yfcos-1256976024.cos.ap-beijing.myqcloud.com/YFrame/plugins";

    /// <summary>插件配置清单文件名。</summary>
    public string PluginManifestFileName { get; set; } = "plugins.json";

    /// <summary>插件清单签名私钥 PEM 路径；私钥不得上传或提交。</summary>
    public string PluginPrivateKeyFile { get; set; } =
        @"..\..\..\..\SigningKeys\plugins\plugin-manifest-2026-01.private.pem";

    /// <summary>插件清单签名 KeyId，必须与客户端内置公钥匹配。</summary>
    public string PluginKeyId { get; set; } = "plugin-2026-01";

    /// <summary>
    /// 已勾选的插件目录名。null 表示旧配置尚未初始化，默认全选；
    /// 空集合表示用户明确取消全部勾选。
    /// </summary>
    public List<string>? SelectedPlugins { get; set; }

    /// <summary>把配置中的相对路径解析为基于上传器目录的绝对路径。</summary>
    public void ResolvePaths()
    {
        PackOutputRoot = ResolvePath(PackOutputRoot);
        SecretKeyFile = ResolvePath(SecretKeyFile);
        PluginSourceRoot = ResolvePath(PluginSourceRoot);
        PluginZipOutputRoot = ResolvePath(PluginZipOutputRoot);
        PluginPrivateKeyFile = ResolvePath(PluginPrivateKeyFile);
    }

    /// <summary>生成用于落盘的相对路径副本。</summary>
    /// <returns>可移植配置副本</returns>
    public UploadSettings ToPortable()
    {
        return new UploadSettings
        {
            PackOutputRoot = ToPortablePath(PackOutputRoot),
            SecretKeyFile = ToPortablePath(SecretKeyFile),
            Bucket = Bucket,
            Region = Region,
            Environment = Environment,
            PluginSourceRoot = ToPortablePath(PluginSourceRoot),
            PluginZipOutputRoot = ToPortablePath(PluginZipOutputRoot),
            PluginRemotePrefix = PluginRemotePrefix,
            PluginBaseUrl = PluginBaseUrl,
            PluginManifestRemotePrefix = PluginManifestRemotePrefix,
            PluginManifestBaseUrl = PluginManifestBaseUrl,
            PluginManifestFileName = PluginManifestFileName,
            PluginPrivateKeyFile = ToPortablePath(PluginPrivateKeyFile),
            PluginKeyId = PluginKeyId,
            SelectedPlugins = SelectedPlugins
        };
    }

    /// <summary>解析单个配置路径。</summary>
    /// <param name="path">配置路径</param>
    /// <returns>绝对路径</returns>
    private static string ResolvePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return path;

        return Path.IsPathRooted(path)
            ? Path.GetFullPath(path)
            : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, path));
    }

    /// <summary>把绝对路径转换为相对上传器目录的路径。</summary>
    /// <param name="path">绝对或相对路径</param>
    /// <returns>相对路径；跨盘时保留绝对路径</returns>
    private static string ToPortablePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return path;

        string absolute = ResolvePath(path);
        string relative = Path.GetRelativePath(AppContext.BaseDirectory, absolute);
        return Path.IsPathRooted(relative) ? absolute : relative;
    }
}

/// <summary>
/// 本地配置文件读写服务。
/// </summary>
public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    /// <summary>配置文件路径。</summary>
    public string FilePath { get; } = Path.Combine(
        AppContext.BaseDirectory, "Config", "upload.settings.json");

    /// <summary>读取配置；不存在或损坏时返回默认配置。</summary>
    /// <returns>上传设置</returns>
    public UploadSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                var defaults = new UploadSettings();
                defaults.ResolvePaths();
                return defaults;
            }

            string json = File.ReadAllText(FilePath);
            var settings = JsonSerializer.Deserialize<UploadSettings>(json, JsonOptions)
                           ?? new UploadSettings();
            settings.ResolvePaths();
            return settings;
        }
        catch
        {
            var fallback = new UploadSettings();
            fallback.ResolvePaths();
            return fallback;
        }
    }

    /// <summary>保存配置。</summary>
    /// <param name="settings">待保存设置</param>
    public void Save(UploadSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        string json = JsonSerializer.Serialize(settings.ToPortable(), JsonOptions);
        string temp = FilePath + ".tmp";
        File.WriteAllText(temp, json);
        File.Move(temp, FilePath, overwrite: true);
    }
}
