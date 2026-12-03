using System.Collections.Generic;
using YFrame.Model;

namespace YFrame.Service.Abstractions
{
    /// <summary>
    /// 工具箱元数据目录：ViewModel 只读取工具列表，不接触 WPF 视图工厂。
    /// </summary>
    public interface IToolboxCatalog
    {
        /// <summary>获取全部工具项。</summary>
        IReadOnlyList<ToolItem> GetTools();
    }
}
