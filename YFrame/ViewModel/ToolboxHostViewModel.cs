using System;
using System.Collections.ObjectModel;
using System.Windows.Controls;
using YF_Manager;
using YFrame.Model;

namespace YFrame.ViewModel;

/// <summary>
/// 工具箱宿主 ViewModel：工具列表、选中项和当前工具视图。
/// 工具视图仍由 View 层提供，ViewModel 不创建 WPF 控件。
/// </summary>
public sealed class ToolboxHostViewModel : ViewModelBase
{
    private readonly ToolboxService _toolboxService;
    private readonly YF_Manager_Log _logger;
    private ToolItem? _selectedTool;
    private UserControl? _activeToolView;
    private bool _isToolActive;

    /// <summary>创建工具箱宿主 ViewModel。</summary>
    /// <param name="toolboxService">工具箱注册表</param>
    /// <param name="logger">日志对象</param>
    public ToolboxHostViewModel(ToolboxService toolboxService, YF_Manager_Log logger)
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

    /// <summary>当前打开的工具视图；视图对象由工具箱注册表提供。</summary>
    public UserControl? ActiveToolView
    {
        get => _activeToolView;
        private set => SetProperty(ref _activeToolView, value);
    }

    /// <summary>是否显示工具箱工具。</summary>
    public bool IsToolActive
    {
        get => _isToolActive;
        private set => SetProperty(ref _isToolActive, value);
    }

    /// <summary>加载工具箱列表。</summary>
    public void Load()
    {
        Tools.Clear();
        foreach (var tool in _toolboxService.GetTools())
            Tools.Add(tool);
    }

    /// <summary>工具打开后触发，由 Shell 切换左侧面板。</summary>
    public event Action? ToolOpened;

    /// <summary>打开指定工具。</summary>
    /// <param name="toolId">工具 ID</param>
    public void SelectTool(string toolId)
    {
        try
        {
            UserControl? view = _toolboxService.OpenTool(toolId);
            if (view == null)
            {
                _logger.ErrorInfo("SelectTool", $"工具箱中不存在该工具: {toolId}");
                return;
            }

            ActiveToolView = view;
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
        ActiveToolView = null;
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
