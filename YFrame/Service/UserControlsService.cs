using System;

namespace YFrame
{
    /// <summary>
    /// 兼容占位：旧插件加载服务已由 PluginCatalog + WpfPluginViewFactory 替代。
    /// 保留类型名，避免旧扩展代码直接编译失败。
    /// </summary>
    [Obsolete("请使用 PluginCatalog 读取元数据，使用 WpfPluginViewFactory 创建视图。")]
    public sealed class UserControlsService
    {
    }
}
