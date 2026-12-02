using System;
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
    public sealed class PluginCatalog
    {
        private readonly YF_Manager_Log _logger;

        /// <summary>插件 ID → 插件描述。</summary>
        public Dictionary<string, PluginDescriptor> Plugins { get; } =
            new(StringComparer.OrdinalIgnoreCase);

        /// <summary>创建插件目录。</summary>
        /// <param name="logger">日志对象</param>
        public PluginCatalog(YF_Manager_Log logger)
        {
            _logger = logger;
        }

        /// <summary>
        /// 扫描 plugins 目录并刷新插件元数据。
        /// </summary>
        public void Scan()
        {
            Plugins.Clear();
            string root = Path.Combine(AppContext.BaseDirectory, "plugins");
            if (!Directory.Exists(root))
            {
                Directory.CreateDirectory(root);
                return;
            }

            foreach (string directory in Directory.GetDirectories(root))
            {
                foreach (string dllPath in Directory.GetFiles(directory, "YF_*.dll"))
                {
                    string pluginName = Path.GetFileNameWithoutExtension(dllPath);
                    if (string.Equals(pluginName, "YF_Manager", StringComparison.OrdinalIgnoreCase))
                        continue;

                    try
                    {
                        Assembly assembly = Assembly.LoadFrom(dllPath);
                        Type? viewModelType = assembly.GetType($"{pluginName}.MainControlViewModel");
                        if (viewModelType == null)
                            continue;

                        object? viewModel = Activator.CreateInstance(viewModelType);
                        if (viewModel is not I_YF_Detail detail)
                            continue;

                        var descriptor = new PluginDescriptor
                        {
                            Id = detail.YF_ID,
                            Name = detail.YF_Name,
                            AssemblyPath = dllPath,
                            Assembly = assembly,
                            ViewModelType = viewModelType
                        };
                        Plugins[descriptor.Id] = descriptor;
                    }
                    catch (Exception ex)
                    {
                        _logger.ErrorInfo("PluginCatalog.Scan", $"{pluginName}: {ex.Message}");
                    }
                }
            }

            _logger.LogInfo($"插件目录扫描完成，共 {Plugins.Count} 个插件");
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
