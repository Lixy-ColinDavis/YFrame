using System;
using System.Collections.ObjectModel;
using System.Linq;
using YF_Manager;
using YFrame.Model;

namespace YFrame.ViewModel;

/// <summary>
/// 插件列表 ViewModel：扫描结果、选中项和重载逻辑。
/// 不依赖 WPF 控件，可在普通单元测试中构造。
/// </summary>
public sealed class PluginListViewModel : ViewModelBase
{
    private readonly PluginService _pluginService;
    private readonly UserControlsService _userControlsService;
    private readonly YF_Manager_Log _logger;
    private PluginsModel? _selectedPlugin;

    /// <summary>创建插件列表 ViewModel。</summary>
    /// <param name="pluginService">插件命令服务</param>
    /// <param name="userControlsService">插件扫描服务</param>
    /// <param name="logger">日志对象</param>
    public PluginListViewModel(
        PluginService pluginService,
        UserControlsService userControlsService,
        YF_Manager_Log logger)
    {
        _pluginService = pluginService;
        _userControlsService = userControlsService;
        _logger = logger;
    }

    /// <summary>插件列表。</summary>
    public ObservableCollection<PluginsModel> Plugins { get; } = new();

    /// <summary>当前选中的插件；变化时触发 <see cref="PluginSelected"/>。</summary>
    public PluginsModel? SelectedPlugin
    {
        get => _selectedPlugin;
        set
        {
            if (!SetProperty(ref _selectedPlugin, value) || value == null)
                return;

            PluginSelected?.Invoke(value.ID);
        }
    }

    /// <summary>用户选中插件时触发，由 Shell 负责关闭工具箱/流程画布。</summary>
    public event Action<string>? PluginSelected;

    /// <summary>从已扫描的插件字典填充列表。</summary>
    public void Load()
    {
        Plugins.Clear();
        foreach (var item in _userControlsService.DctControls.OrderBy(item => item.Key))
        {
            Plugins.Add(new PluginsModel
            {
                Name = item.Value.Name,
                ID = item.Key,
                Status = 0
            });
        }
    }

    /// <summary>重新扫描插件并刷新列表。</summary>
    /// <returns>重新加载后的插件数量</returns>
    public int Reload()
    {
        _pluginService.UnloadCurrentPlugin();
        _userControlsService.ClearAllControls();
        _userControlsService.LoadAndShowUserControl();
        Load();
        SelectedPlugin = null;
        _logger.LogInfo($"插件重新加载完成，共 {Plugins.Count} 个插件");
        return Plugins.Count;
    }

    /// <summary>显示指定插件。</summary>
    /// <param name="pluginId">插件 ID</param>
    public void ShowPlugin(string pluginId)
    {
        _pluginService.ShowPlugin(pluginId);
    }
}
