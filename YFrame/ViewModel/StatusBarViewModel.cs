using YF_Manager;

namespace YFrame.ViewModel;

/// <summary>
/// 状态栏 ViewModel：CPU、内存和日志文本。
/// </summary>
public sealed class StatusBarViewModel : ViewModelBase
{
    private readonly LogService _logService;
    private string _txtCpu = "--%";
    private string _txtMemory = "--GB";
    private string _logText = string.Empty;

    /// <summary>创建状态栏 ViewModel。</summary>
    /// <param name="logService">日志服务</param>
    public StatusBarViewModel(LogService logService)
    {
        _logService = logService;
        _logService.OnLogTextChanged = text => LogText = text;
    }

    /// <summary>CPU 使用率文本。</summary>
    public string Txt_Cpu
    {
        get => _txtCpu;
        set => SetProperty(ref _txtCpu, value);
    }

    /// <summary>内存使用文本。</summary>
    public string Txt_Memory
    {
        get => _txtMemory;
        set => SetProperty(ref _txtMemory, value);
    }

    /// <summary>日志面板文本。</summary>
    public string LogText
    {
        get => _logText;
        set => SetProperty(ref _logText, value);
    }

    /// <summary>更新性能指标。</summary>
    /// <param name="cpu">CPU 百分比</param>
    /// <param name="memory">内存 GB</param>
    public void ShowCpuMemory(string cpu, string memory)
    {
        Txt_Cpu = cpu + "%";
        Txt_Memory = memory + "GB";
    }

    /// <summary>清空日志面板文本。</summary>
    public void ClearLog()
    {
        LogText = _logService.ClearLog();
    }
}
