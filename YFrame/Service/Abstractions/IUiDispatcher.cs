namespace YFrame.Service.Abstractions;

/// <summary>
/// UI 线程调度抽象，便于 ViewModel 在非 WPF 环境中测试。
/// </summary>
public interface IUiDispatcher
{
    /// <summary>在 UI 线程同步执行。</summary>
    /// <param name="action">待执行操作</param>
    void Invoke(System.Action action);

    /// <summary>在 UI 线程同步执行并返回结果。</summary>
    /// <typeparam name="T">返回值类型</typeparam>
    /// <param name="func">待执行操作</param>
    /// <returns>操作结果</returns>
    T Invoke<T>(System.Func<T> func);

    /// <summary>在 UI 线程异步执行，不等待结果。</summary>
    /// <param name="action">待执行操作</param>
    void Post(System.Action action);

    /// <summary>在 UI 线程异步执行并返回可等待任务。</summary>
    /// <param name="action">待执行操作</param>
    /// <returns>任务</returns>
    System.Threading.Tasks.Task InvokeAsync(System.Action action);
}
