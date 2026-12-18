using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using YF_Manager;
using YFrame.Model;

namespace YFrame.Service
{
    /// <summary>
    /// 插件目录：扫描插件目录并读取 I_YF_Detail 元数据。
    /// 只负责元数据，不创建 UserControl，也不操作任何 WPF 可视化树。
    /// </summary>
    /// <remarks>
    /// 插件程序集必须通过 Assembly.LoadFrom 加载到默认加载上下文，
    /// 否则插件的 MainControl 在 InitializeComponent 中通过 Application.LoadComponent
    /// 解析 BAML 资源时会失败（WPF 无法从独立 AssemblyLoadContext 解析 XAML 资源）。
    /// </remarks>
    public sealed class PluginCatalog
    {
        private readonly YF_Manager_Log _logger;

        /// <summary>插件 ID → 插件描述（线程安全）。</summary>
        public ConcurrentDictionary<string, PluginDescriptor> Plugins { get; } =
            new(StringComparer.OrdinalIgnoreCase);

        /// <summary>创建插件目录。</summary>
        /// <param name="logger">日志对象</param>
        public PluginCatalog(YF_Manager_Log logger)
        {
            _logger = logger;
        }

        /// <summary>
        /// 扫描 plugins 目录并刷新插件元数据。
        /// 采用「构建新表 → 原子替换」而非「Clear 后填充」，
        /// 避免与 Ordered()/TryGet 并发访问时出现集合被修改的异常。
        /// </summary>
        public void Scan()
        {
            string root = Path.Combine(AppContext.BaseDirectory, "plugins");
            if (!Directory.Exists(root))
            {
                Directory.CreateDirectory(root);
                return;
            }

            var newPlugins = new ConcurrentDictionary<string, PluginDescriptor>(StringComparer.OrdinalIgnoreCase);

            foreach (string directory in Directory.GetDirectories(root))
            {
                foreach (string dllPath in Directory.GetFiles(directory, "YF_*.dll"))
                {
                    string pluginName = Path.GetFileNameWithoutExtension(dllPath);
                    if (string.Equals(pluginName, "YF_Manager", StringComparison.OrdinalIgnoreCase))
                        continue;

                    try
                    {
                        PluginDescriptor? descriptor = LoadDescriptor(pluginName, dllPath);
                        if (descriptor != null)
                            newPlugins[descriptor.Id] = descriptor;
                    }
                    catch (Exception ex)
                    {
                        _logger.ErrorInfo("PluginCatalog.Scan", $"{pluginName}: {ex.Message}");
                    }
                }
            }

            // 原子替换插件表，保证并发读取看到的是完整一致的快照
            Plugins.Clear();
            foreach (KeyValuePair<string, PluginDescriptor> kv in newPlugins)
                Plugins[kv.Key] = kv.Value;

            _logger.LogInfo($"插件目录扫描完成，共 {Plugins.Count} 个插件");
        }

        /// <summary>
        /// 加载单个插件并读取元数据构造描述。
        /// </summary>
        /// <param name="pluginName">DLL 文件名（不含扩展名），作为默认命名空间</param>
        /// <param name="dllPath">DLL 完整路径</param>
        /// <returns>插件描述；无法解析时返回 null</returns>
        private static PluginDescriptor? LoadDescriptor(string pluginName, string dllPath)
        {
            // 必须使用 Assembly.LoadFrom 加载到默认加载上下文，
            // 保证插件 MainControl 的 InitializeComponent 能通过 Application.LoadComponent 解析 BAML 资源。
            Assembly assembly = Assembly.LoadFrom(dllPath);
            Type? viewModelType = assembly.GetType($"{pluginName}.MainControlViewModel");
            if (viewModelType == null)
                return null;

            // 仅为读取 I_YF_Detail 元数据而实例化 ViewModel；实例不长期持有。
            // 无无参构造函数或构造抛异常时，无法读取元数据，跳过该插件。
            object? viewModel;
            try
            {
                viewModel = Activator.CreateInstance(viewModelType);
            }
            catch
            {
                return null;
            }

            if (viewModel is not I_YF_Detail detail)
                return null;

            return new PluginDescriptor
            {
                Id = detail.YF_ID,
                Name = detail.YF_Name,
                AssemblyPath = dllPath,
                Assembly = assembly,
                ViewModelType = viewModelType
            };
        }

        /// <summary>按插件 ID 获取描述。</summary>
        /// <param name="pluginId">插件 ID</param>
        /// <param name="descriptor">输出描述</param>
        /// <returns>是否存在</returns>
        public bool TryGet(string pluginId, out PluginDescriptor? descriptor)
            => Plugins.TryGetValue(pluginId, out descriptor);

        /// <summary>返回按 ID 排序的插件描述。</summary>
        public IReadOnlyList<PluginDescriptor> Ordered()
            => Plugins.Values.OrderBy(item => item.Id, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
