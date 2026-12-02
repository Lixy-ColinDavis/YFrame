using System;
using System.Reflection;

namespace YFrame.Model
{
    /// <summary>
    /// 插件元数据描述：只描述插件是谁、入口程序集和 ViewModel 类型，
    /// 不持有 UserControl/Grid，供 ViewModel 和 Service 层使用。
    /// </summary>
    public sealed class PluginDescriptor
    {
        /// <summary>插件标识，必须与插件目录名一致。</summary>
        public string Id { get; init; } = string.Empty;

        /// <summary>插件显示名称。</summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>入口程序集完整路径。</summary>
        public string AssemblyPath { get; init; } = string.Empty;

        /// <summary>已加载的入口程序集。</summary>
        public Assembly? Assembly { get; init; }

        /// <summary>插件 ViewModel 类型，供 WPF 视图工厂创建实例。</summary>
        public Type? ViewModelType { get; init; }
    }
}
