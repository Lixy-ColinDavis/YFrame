using System;
using System.Collections.ObjectModel;
using YF_Manager;
using YFrame.Model;
using YFrame.Service.Abstractions;

namespace YFrame.ViewModel;

/// <summary>
/// 工具箱宿主 ViewModel：工具列表、选中项和打开/关闭事件。
/// 不持有 UserControl；工具视图由 MainWindow 的 ToolboxHost 创建。
/// </summary>
public sealed class ToolboxHostViewModel : ViewModelBase
{
    private readonly IToolboxCatalog _toolboxService;
    private readonly YF_Manager_Log _logger;
    private ToolItem? _selectedTool;
    private bool _isToolActive;

    /// <summary>创建工具箱宿主 ViewModel。</summary>
    /// <param name="toolboxService">工具箱注册表</param>
    /// <param name="logger">日志对象</param>
    public ToolboxHostViewModel(IToolboxCatalog toolboxService, YF_Manager_Log logger)
    {
        _toolboxService = toolboxService;
        _logger = logger;
    }

    /// <summary>工具列表。</summary>
    public ObservableCollection<ToolItem> Tools { get; } = new();

    /// <summary>当前选中的工具。</summary>
    public ToolItem? SelectedTool
    {
        get => _selectedTool;
        set
        {
            if (SetProperty(ref _selectedTool, value) && value != null)
                SelectTool(value.ID);
        }
    }

    /// <summary>是否显示工具箱工具。</summary>
    public bool IsToolActive
    {
        get => _isToolActive;
        private set => SetProperty(ref _isToolActive, value);
    }

    /// <summary>请求 View 层打开/关闭工具视图；参数为 null 表示关闭。</summary>
    public event Action<string?>? ToolViewChanged;

    /// <summary>加载工具箱列表。</summary>
    public void Load()
    {
        Tools.Clear();
        foreach (var tool in _toolboxService.GetTools())
            Tools.Add(tool);
    }

    /// <summary>工具打开后触发，由 Shell 切换左侧面板。</summary>
    public event Action? ToolOpened;

    /// <summary>打开指定工具：View 层负责实际创建控件。</summary>
    /// <param name="toolId">工具 ID</param>
    public void SelectTool(string toolId)
    {
        try
        {
            ToolViewChanged?.Invoke(toolId);
            IsToolActive = true;
            ToolOpened?.Invoke();
            _logger.LogInfo($"工具箱工具已打开: {toolId}");
        }
        catch (Exception ex)
        {
            _logger.ErrorInfo("SelectTool", ex.Message);
        }
    }

    /// <summary>关闭当前工具。</summary>
    public void CloseTool()
    {
        ToolViewChanged?.Invoke(null);
        IsToolActive = false;
        _logger.LogInfo("工具箱工具已关闭");
    }

    /// <summary>关闭工具并清除选中项。</summary>
    public void CloseAndClearSelection()
    {
        CloseTool();
        SelectedTool = null;
    }
}
