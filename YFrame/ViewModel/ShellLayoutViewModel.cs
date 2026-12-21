using System;
using System.Collections.Generic;
using YF_Manager;
using YFrame.Service.Abstractions;

namespace YFrame.ViewModel;

/// <summary>
/// 主壳布局 ViewModel：抽屉、面板、全屏、缩放和热键状态。
/// </summary>
public sealed class ShellLayoutViewModel : ViewModelBase
{
    private readonly HotkeyService _hotkeyService;
    private readonly IWindowService _windowService;
    private readonly YF_Manager_Log _logger;
    private bool _leftVisible = true;
    private bool _rightVisible = true;
    private bool _leftContentVisible = true;
    private bool _rightContentVisible = true;
    private int _activeLeftPanel;
    private int _activeRightPanel;
    private string _screenScaleText = "125";
    private bool _isFullScreen;
    private bool _isHotkeyEnabled;

    /// <summary>创建主壳布局 ViewModel。</summary>
    /// <param name="hotkeyService">热键服务</param>
    /// <param name="windowService">主窗口服务</param>
    /// <param name="logger">日志对象</param>
    public ShellLayoutViewModel(
        HotkeyService hotkeyService,
        IWindowService windowService,
        YF_Manager_Log logger)
    {
        _hotkeyService = hotkeyService;
        _windowService = windowService;
        _logger = logger;
    }

    /// <summary>左侧抽屉是否显示。</summary>
    public bool LeftVisible
    {
        get => _leftVisible;
        set => SetProperty(ref _leftVisible, value);
    }

    /// <summary>右侧抽屉是否显示。</summary>
    public bool RightVisible
    {
        get => _rightVisible;
        set => SetProperty(ref _rightVisible, value);
    }

    /// <summary>左侧内容区是否显示；为 false 时只保留左侧三个竖排选项。</summary>
    public bool LeftContentVisible
    {
        get => _leftContentVisible;
        set => SetProperty(ref _leftContentVisible, value);
    }

    /// <summary>右侧内容区是否显示；为 false 时只保留右侧“日志”竖排选项。</summary>
    public bool RightContentVisible
    {
        get => _rightContentVisible;
        set => SetProperty(ref _rightContentVisible, value);
    }

    /// <summary>左侧激活页：0=插件，1=工具箱，2=工作任务。</summary>
    public int ActiveLeftPanel
    {
        get => _activeLeftPanel;
        set
        {
            if (SetProperty(ref _activeLeftPanel, value))
                OnPropertyChanged(nameof(IsWorkflowActive));

            // 选中/切换左侧面板后内容区应处于展开状态
            LeftContentVisible = true;
        }
    }

    /// <summary>右侧激活页：0=日志，1=参数。</summary>
    public int ActiveRightPanel
    {
        get => _activeRightPanel;
        set
        {
            SetProperty(ref _activeRightPanel, value);

            // 选中/切换右侧面板后内容区应处于展开状态
            RightContentVisible = true;
        }
    }

    /// <summary>是否显示工作任务画布。</summary>
    public bool IsWorkflowActive => ActiveLeftPanel == 2;

    /// <summary>缩放下拉框预设值。</summary>
    public List<string> ScreenScaleOptions { get; } = new() { "100", "125", "150", "175", "200" };

    /// <summary>屏幕缩放文本。</summary>
    public string ScreenScaleText    {
        get => _screenScaleText;
        set
        {
            if (int.TryParse(value, out int scale) && scale is >= 100 and <= 200)
            {
                if (_screenScaleText == scale.ToString())
                    return;

                _screenScaleText = scale.ToString();
                OnPropertyChanged();
                YF_Manager.Config.ScreenScale = _screenScaleText;
                _logger.LogInfo($"屏幕缩放比例已设置为: {_screenScaleText}%");
            }
        }
    }

    /// <summary>是否全屏。</summary>
    public bool IsFullScreen
    {
        get => _isFullScreen;
        private set => SetProperty(ref _isFullScreen, value);
    }

    /// <summary>热键是否开启。</summary>
    public bool IsHotkeyEnabled
    {
        get => _isHotkeyEnabled;
        private set
        {
            if (SetProperty(ref _isHotkeyEnabled, value))
                OnPropertyChanged(nameof(HotkeyStatusText));
        }
    }

    /// <summary>热键状态文本。</summary>
    public string HotkeyStatusText => IsHotkeyEnabled ? "已开启" : "已关闭";

    /// <summary>从配置加载屏幕缩放。</summary>
    public void LoadScreenScale()
    {
        int screenScale = 125;
        if (int.TryParse(YF_Manager.Config.ScreenScale, out int saved))
            screenScale = Math.Clamp(saved, 100, 200);

        _screenScaleText = screenScale.ToString();
        OnPropertyChanged(nameof(ScreenScaleText));
    }

    /// <summary>切换左侧抽屉。</summary>
    public void ToggleLeft()
    {
        LeftVisible = !LeftVisible;
        _logger.LogInfo("左侧边栏-" + (LeftVisible ? "开" : "关"));
    }

    /// <summary>切换右侧抽屉。</summary>
    public void ToggleRight()
    {
        RightVisible = !RightVisible;
        _logger.LogInfo("右侧边栏-" + (RightVisible ? "开" : "关"));
    }

    /// <summary>切换左侧面板；点击竖排选项时同时展开内容区。</summary>
    /// <param name="index">面板索引</param>
    public void SwitchLeft(int index)
    {
        if (index < 0 || index > 2)
            return;

        ActiveLeftPanel = index;
    }

    /// <summary>切换右侧面板；点击竖排选项时同时展开内容区。</summary>
    /// <param name="index">面板索引</param>
    public void SwitchRight(int index)
    {
        if (index < 0 || index > 1)
            return;

        ActiveRightPanel = index;
    }

    /// <summary>隐藏左侧内容区，只保留左侧三个竖排选项。</summary>
    public void HideLeftContent()
    {
        if (!LeftContentVisible)
            return;

        LeftContentVisible = false;
        _logger.LogInfo("左侧边栏内容-隐藏");
    }

    /// <summary>隐藏右侧内容区（日志与性能监视器），只保留右侧“日志”竖排选项。</summary>
    public void HideRightContent()
    {
        if (!RightContentVisible)
            return;

        RightContentVisible = false;
        _logger.LogInfo("右侧边栏内容-隐藏");
    }

    /// <summary>切换全屏。</summary>
    public void ToggleFullScreen()
    {
        try
        {
            _windowService.ToggleFullScreen();
            IsFullScreen = !IsFullScreen;
            _logger.LogInfo(IsFullScreen ? "进入全屏模式" : "退出全屏模式");
        }
        catch (Exception ex)
        {
            _logger.ErrorInfo("ToggleFullScreen", ex.Message);
        }
    }

    /// <summary>切换全局热键。</summary>
    public void ToggleHotkey()
    {
        try
        {
            if (!IsHotkeyEnabled)
            {
                if (_hotkeyService.Register())
                {
                    IsHotkeyEnabled = true;
                    _logger.LogInfo("全局热键 Ctrl+Y 注册成功");
                }
                else
                {
                    _logger.ErrorInfo("ToggleHotkey", "全局热键 Ctrl+Y 注册失败");
                }
            }
            else
            {
                if (_hotkeyService.Unregister())
                {
                    IsHotkeyEnabled = false;
                    _logger.LogInfo("全局热键 Ctrl+Y 注销成功");
                }
                else
                {
                    _logger.ErrorInfo("ToggleHotkey", "全局热键 Ctrl+Y 注销失败");
                }
            }
        }
        catch (Exception ex)
        {
            _logger.ErrorInfo("ToggleHotkey", ex.Message);
        }
    }
}
