using System;
using System.Windows;
using YFrame.Service.Abstractions;

namespace YFrame.Service;

/// <summary>
/// WPF 应用生命周期服务实现。
/// </summary>
public sealed class WpfApplicationLifetime : IApplicationLifetime
{
    /// <summary>应用即将退出时触发。</summary>
    public event EventHandler? Exit;

    /// <summary>创建服务并订阅 WPF 应用退出事件。</summary>
    public WpfApplicationLifetime()
    {
        if (Application.Current is not null)
        {
            Application.Current.Exit += OnApplicationExit;
        }
    }

    /// <summary>请求关闭应用。</summary>
    public void Shutdown() => Application.Current?.Shutdown();

    /// <summary>把 WPF 退出事件转换为普通事件参数。</summary>
    /// <param name="sender">事件源。</param>
    /// <param name="e">退出参数。</param>
    private void OnApplicationExit(object sender, ExitEventArgs e)
        => Exit?.Invoke(this, EventArgs.Empty);
}
