using System;
using System.Collections.Generic;
using YF_Manager;

namespace YFrame.Model
{
    /// <summary>
    /// 兼容保留的插件数据模型：只保存元数据和命令处理器，
    /// 不再持有 UserControl；插件视图由 View 层 PluginHost 创建。
    /// </summary>
    public class CtrlDataModel
    {
        /// <summary>插件名称。</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>插件命令处理器。</summary>
        public I_YF_Command? CommandHandler { get; set; }

        /// <summary>插件 ID。</summary>
        public string PluginId { get; set; } = string.Empty;

        /// <summary>插件参数。</summary>
        public Dictionary<string, object> Parameters { get; set; } = new();
    }
}
