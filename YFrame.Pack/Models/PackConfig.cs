using System.IO;
using System.Text.Json;
using YFrame.Common;

namespace YFrame.Pack.Models;

/// <summary>
/// Pack 工具的本地配置，保存在 exe 同目录，记录最近使用的两个版本包和发布地址。
/// </summary>
public sealed class PackConfig
{
    /// <summary>配置文件固定名称，跟随 YFrame.Pack.exe 所在目录。</summary>
    public const string FileName = "YFrame.Pack.config.json";

    /// <summary>增量包和版本清单的输出目录。</summary>
    public string OutputDirectory { get; set; } = string.Empty;

    /// <summary>最新完整包在服务器上的固定地址。</summary>
    public string CurrentUrl { get; set; } =
        Cos_UpdateDefaults.CurrentUrl(Cos_UpdateDefaults.DefaultEnv);

    /// <summary>增量包在服务器上的固定地址。</summary>
    public string IncrementUrl { get; set; } =
        Cos_UpdateDefaults.IncrementUrl(Cos_UpdateDefaults.DefaultEnv);

    /// <summary>发布包压缩源目录（Release 输出目录）。</summary>
    public string ReleaseSourceDirectory { get; set; } =
        @"..\..\..\..\YFrame\bin\Release\net8.0-windows";

    /// <summary>发布包 ZIP 输出目录，默认 Pack 项目根目录。</summary>
    public string ReleaseArchiveOutputDirectory { get; set; } =
        @"..\..\..\..\YFrame.Pack";

    /// <summary>Version.props 路径。</summary>
    public string VersionPropsPath { get; set; } =
        @"..\..\..\..\Version.props";

    /// <summary>配置文件完整路径。</summary>
    public static string ConfigPath => Path.Combine(AppContext.BaseDirectory, FileName);

    /// <summary>
    /// 从 exe 同目录读取配置；文件不存在或格式损坏时返回默认配置。
    /// </summary>
    /// <returns>可用配置对象</returns>
    public static PackConfig Load()
    {
        try
        {
            if (!File.Exists(ConfigPath)) return CreateDefault();

            string json = File.ReadAllText(ConfigPath);
            var config = JsonSerializer.Deserialize<PackConfig>(json, JsonOptions);
            if (config == null) return CreateDefault();

            // 旧配置可能缺少输出目录，补齐为默认目录
            if (string.IsNullOrWhiteSpace(config.OutputDirectory))
                config.OutputDirectory = "output";

            if (string.IsNullOrWhiteSpace(config.CurrentUrl))
                config.CurrentUrl = CreateDefault().CurrentUrl;
            if (string.IsNullOrWhiteSpace(config.IncrementUrl))
                config.IncrementUrl = CreateDefault().IncrementUrl;

            // 旧配置没有发布包参数时补默认值
            var defaults = new PackConfig();
            if (string.IsNullOrWhiteSpace(config.ReleaseSourceDirectory))
                config.ReleaseSourceDirectory = defaults.ReleaseSourceDirectory;
            if (string.IsNullOrWhiteSpace(config.ReleaseArchiveOutputDirectory))
                config.ReleaseArchiveOutputDirectory = defaults.ReleaseArchiveOutputDirectory;
            if (string.IsNullOrWhiteSpace(config.VersionPropsPath))
                config.VersionPropsPath = defaults.VersionPropsPath;

            // 相对路径统一按 exe 所在目录解析，保证整体移动后仍可用
            config.OutputDirectory = ResolvePath(config.OutputDirectory);
            config.ReleaseSourceDirectory = ResolvePath(config.ReleaseSourceDirectory);
            config.ReleaseArchiveOutputDirectory = ResolvePath(config.ReleaseArchiveOutputDirectory);
            config.VersionPropsPath = ResolvePath(config.VersionPropsPath);
            return config;
        }
        catch
        {
            // 配置损坏不应阻止工具启动，直接回退默认值
            return CreateDefault();
        }
    }

    /// <summary>
    /// 将当前配置写回 exe 同目录。
    /// </summary>
    public void Save()
    {
        try
        {
            string? directory = Path.GetDirectoryName(ConfigPath);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);

            // 落盘时转成相对路径，避免下次移动目录后仍指向旧机器绝对路径
            var portable = new PackConfig
            {
                OutputDirectory = ToPortablePath(OutputDirectory),
                CurrentUrl = CurrentUrl,
                IncrementUrl = IncrementUrl,
                ReleaseSourceDirectory = ToPortablePath(ReleaseSourceDirectory),
                ReleaseArchiveOutputDirectory = ToPortablePath(ReleaseArchiveOutputDirectory),
                VersionPropsPath = ToPortablePath(VersionPropsPath)
            };
            File.WriteAllText(ConfigPath, JsonSerializer.Serialize(portable, JsonOptions));
        }
        catch
        {
            // 配置保存失败不阻断打包，界面日志会提示实际输出结果
        }
    }

    /// <summary>创建默认配置。</summary>
    private static PackConfig CreateDefault()
    {
        var config = new PackConfig
        {
            OutputDirectory = Path.Combine(AppContext.BaseDirectory, "output")
        };
        config.ReleaseSourceDirectory = ResolvePath(config.ReleaseSourceDirectory);
        config.ReleaseArchiveOutputDirectory = ResolvePath(config.ReleaseArchiveOutputDirectory);
        config.VersionPropsPath = ResolvePath(config.VersionPropsPath);
        return config;
    }

    /// <summary>把配置中的相对路径解析为基于 exe 目录的绝对路径。</summary>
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

    /// <summary>把绝对路径转换为相对 exe 目录的可移植路径。</summary>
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

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };
}
