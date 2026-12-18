using System;
using System.IO;
using System.Runtime.CompilerServices;
using YFrame.Common;

namespace YF_Manager
{
    /// <summary>
    /// 全局配置类，从 Config/config.conf 文件读取配置值
    /// 文件不存在时自动创建并使用默认值
    /// </summary>
    public class Config
    {
        /// <summary>
        /// 配置助手实例（懒加载，首次访问时初始化并加载配置文件）
        /// </summary>
        private static YF_ConfigHelper? _helper;
        private static YF_ConfigHelper Helper =>
            _helper ??= YF_ConfigHelper.Instance;

        /// <summary>
        /// 辅助方法 —— 自动获取调用者的属性名作为配置键
        /// </summary>
        private static string Get(string defaultValue, [CallerMemberName] string propertyName = "")
            => Helper.Get(propertyName, defaultValue);

        /// <summary>
        /// 辅助方法 —— 自动获取调用者的属性名作为配置键并持久化到文件
        /// </summary>
        private static void Set(string value, [CallerMemberName] string propertyName = "")
            => Helper.Set(propertyName, value);

        /// <summary>
        /// PaddlOCR 模型根路径
        /// </summary>
        public static string Paddlepath
        {
            get => Get(@"plugins\YF_ScreenOCRTranslate\inference");
            set => Set(value);
        }

        /// <summary>
        /// AI助手 模型根路径
        /// </summary>
        public static string AIModelpath
        {
            get => Get(@"plugins\YF_AIHelper\Model\Qwen3.5-9B-DeepSeek-V4-Flash-Q4_K_M.gguf");
            set => Set(value);
        }

        /// <summary>
        /// 日志路径。
        /// 配置中可保存相对路径（默认 Log），读取时统一基于程序目录解析为绝对路径，
        /// 避免日志位置随进程当前工作目录变化。
        /// </summary>
        public static string LogPath
        {
            get
            {
                string configured = Get(@"Log");
                return Path.IsPathRooted(configured)
                    ? Path.GetFullPath(configured)
                    : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, configured));
            }
            set => Set(value);
        }

        /// <summary>
        /// 脚本保存路径
        /// </summary>
        public static string ScriptPath
        {
            get => Get(@"Config\Script");
            set => Set(value);
        }

        /// <summary>
        /// 插件路径
        /// </summary>
        public static string PluginPath
        {
            get => Get(@"Plugins");
            set => Set(value);
        }

        /// <summary>
        /// 服务端端口
        /// </summary>
        public static string TcpHelper_Port_Server
        {
            get => Get("8021");
            set => Set(value);
        }

        /// <summary>
        /// 客户端端口
        /// </summary>
        public static string TcpHelper_Port_Client
        {
            get => Get("8022");
            set => Set(value);
        }

        /// <summary>
        /// 插件服务器端口
        /// </summary>
        public static string PluginServerPort
        {
            get => Get("9000");
            set => Set(value);
        }

        /// <summary>
        /// 插件管理器上次连接的服务器地址（不含端口，端口由 PluginServerPort 独立管理）
        /// </summary>
        public static string PluginManagerServerURL
        {
            get => Get("http://127.0.0.1");
            set => Set(value);
        }

        /// <summary>
        /// 插件来源模式：tcp 或 https。默认使用 COS 清单。
        /// </summary>
        public static string PluginSourceMode
        {
            get => Get("https");
            set => Set(value);
        }

        /// <summary>
        /// HTTPS 插件清单地址，默认使用 COS YFrame/plugins/plugins.json。
        /// </summary>
        public static string PluginManifestUrl
        {
            get => Get("https://yfcos-1256976024.cos.ap-beijing.myqcloud.com/YFrame/plugins/plugins.json");
            set => Set(value);
        }

        /// <summary>是否启用腾讯云 APM OpenTelemetry 上报。</summary>
        public static bool ApmEnabled
        {
            // 默认开启：键缺失时的 fallback 必须与 YF_ConfigHelper.LoadDefaults() 的 "true" 保持一致，
            // 避免配置文件中缺少该键时被意外静默关闭
            get => string.Equals(Get("true"), "true", StringComparison.OrdinalIgnoreCase);
            set => Set(value ? "true" : "false");
        }

        /// <summary>APM 服务名。</summary>
        public static string ApmServiceName
        {
            get => Get("YFrame");
            set => Set(value);
        }

        /// <summary>APM 部署环境，例如 uat/pdt。</summary>
        public static string ApmEnvironment
        {
            get => Get("uat");
            set => Set(value);
        }

        /// <summary>是否启用 CloudBase 硬件信息上传。</summary>
        public static bool CloudBaseEnabled
        {
            // 默认开启：键缺失时的 fallback 必须与 YF_ConfigHelper.LoadDefaults() 的 "true" 保持一致，
            // 避免配置文件中缺少该键时被意外静默关闭
            get => string.Equals(Get("true"), "true", StringComparison.OrdinalIgnoreCase);
            set => Set(value ? "true" : "false");
        }

        /// <summary>CloudBase 环境 ID。</summary>
        public static string CloudBaseEnvId
        {
            get => Get("worldwide-scorpion-d3c6y1e374741");
            set => Set(value);
        }

        /// <summary>CloudBase PostgreSQL 硬件表名。</summary>
        public static string CloudBaseHardwareTable
        {
            get => Get("yframe_hardware");
            set => Set(value);
        }

        /// <summary>CloudBase PostgreSQL 硬件 upsert RPC 名称。</summary>
        public static string CloudBaseHardwareRpc
        {
            get => Get("upsert_yframe_hardware");
            set => Set(value);
        }

        /// <summary>
        /// 全局屏幕缩放比例（百分比文本，100-200）
        /// 由框架工具栏统一设置（热键监控 / 打开日志右侧），截图类插件读取后做坐标换算
        /// </summary>
        public static string ScreenScale
        {
            get => Get("125");
            set => Set(value);
        }

        /// <summary>
        /// 屏幕缩放因子（百分比/100，如 125），供截图类插件做 DIP 与物理像素坐标换算
        /// </summary>
        public static double ScreenScaleFactor
        {
            get
            {
                // 解析配置值并做范围钳制（100-200），非法时回退默认 1.25
                if (int.TryParse(ScreenScale, out int scale))
                    return Math.Clamp(scale, 100, 200) / 100.0;
                return 125;
            }
        }

        /// <summary>
        /// 当前主题文件相对路径（下次启动时恢复）
        /// 例如 Common/Themes/CloudWhiteTheme.xaml
        /// </summary>
        public static string Theme
        {
            get => Get(@"Common/Themes/CloudWhiteTheme.xaml");
            set => Set(value);
        }

        /// <summary>唯一默认 COS 更新根地址，实际地址由 Env 拼接。</summary>
        public static string DefaultUpdateBaseUrl => Cos_UpdateDefaults.BaseUrl;

        /// <summary>
        /// 更新环境：uat（默认）或 pdt。
        /// 配置文件中以明文 Env=uat / Env=pdt 保存。
        /// </summary>
        public static string Env
        {
            get => Cos_UpdateDefaults.NormalizeEnv(Get(Cos_UpdateDefaults.DefaultEnv));
            set => Set(Cos_UpdateDefaults.NormalizeEnv(value));
        }

        /// <summary>
        /// COS 更新根地址（明文配置）。
        /// 项目为开源项目，COS 成本很低，无安全与经济风险。
        /// </summary>
        public static string UpdateBaseUrl
        {
            get
            {
                string value = Get(DefaultUpdateBaseUrl).Trim().TrimEnd('/');
                return string.IsNullOrWhiteSpace(value) ? DefaultUpdateBaseUrl : value;
            }
            set => Set((value ?? string.Empty).Trim().TrimEnd('/'));
        }

        /// <summary>当前环境的版本清单地址。</summary>
        public static string UpdateVersionUrl =>
            $"{UpdateBaseUrl}/{Env}/YF_Version.json";

        /// <summary>当前环境的完整包地址。</summary>
        public static string UpdateCurrentUrl =>
            $"{UpdateBaseUrl}/{Env}/current.zip";

        /// <summary>当前环境的增量包地址。</summary>
        public static string UpdateIncrementUrl =>
            $"{UpdateBaseUrl}/{Env}/increment.zip";

        /// <summary>
        /// 穿透服务器IP地址
        /// </summary>
        public static string NetServerIP
        {
            get => Get("123.57.246.122");
            set => Set(value);
        }

        /// <summary>
        /// 穿透服务器端口
        /// </summary>
        public static string NetServerPort
        {
            get => Get("8888");
            set => Set(value);
        }

        /// <summary>
        /// 本地目标转发端口
        /// </summary>
        public static string NetGameServerPort
        {
            get => Get("8211");
            set => Set(value);
        }


        /// <summary>
        /// 本地目标转发端口
        /// </summary>
        public static string NetUserName
        {
            get => Get(Environment.UserName);
            set => Set(value);
        }
    }
}
