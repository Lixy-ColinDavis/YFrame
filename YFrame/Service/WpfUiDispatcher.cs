using System.Windows;
using System.Threading.Tasks;

namespace YFrame.Service.Abstractions;

/// <summary>
/// WPF UI 线程调度实现。
/// </summary>
public sealed class WpfUiDispatcher : IUiDispatcher
{
    /// <summary>在 UI 线程同步执行。</summary>
    /// <param name="action">待执行操作。</param>
    public void Invoke(System.Action action)
    {
        Application.Current.Dispatcher.Invoke(action);
    }

    /// <summary>在 UI 线程同步执行并返回结果。</summary>
    /// <typeparam name="T">返回值类型。</typeparam>
    /// <param name="func">待执行操作。</param>
    /// <returns>操作结果。</returns>
    public T Invoke<T>(System.Func<T> func)
        => Application.Current.Dispatcher.Invoke(func);

    /// <summary>在 UI 线程异步执行，不等待结果。</summary>
    /// <param name="action">待执行操作。</param>
    public void Post(System.Action action)
    {
        Application.Current.Dispatcher.BeginInvoke(action);
    }

    /// <summary>在 UI 线程异步执行并返回可等待任务。</summary>
    /// <param name="action">待执行操作。</param>
    /// <returns>任务。</returns>
    public Task InvokeAsync(System.Action action)
    {
        return Application.Current.Dispatcher.InvokeAsync(action).Task;
    }
}
