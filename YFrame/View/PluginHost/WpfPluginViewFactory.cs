using System;
using System.Collections.Generic;
using System.Reflection;
using System.Windows.Controls;
using YF_Manager;
using YFrame.Model;

namespace YFrame.View.PluginHost
{
    /// <summary>
    /// 一次插件视图创建结果：View 只存在于 View 层，CommandHandler 交给 PluginService 使用。
    /// </summary>
    public sealed class PluginViewInstance
    {
        /// <summary>插件主视图。</summary>
        public UserControl? View { get; init; }

        /// <summary>插件命令处理器。</summary>
        public I_YF_Command? CommandHandler { get; init; }
    }

    /// <summary>
    /// WPF 插件视图工厂：
    /// 按约定加载 {PluginId}.MainControl，并设置 DataContext；
    /// 插件 Service/ViewModel 不再直接创建或持有控件。
    /// </summary>
    public sealed class WpfPluginViewFactory
    {
        private readonly YF_Manager_Log _logger;
        private readonly Action<string, PluginEventArgs> _onPluginCallback;
        private readonly HashSet<I_YF_Command> _subscribed =
            new(ReferenceEqualityComparer.Instance);

        /// <summary>创建视图工厂。</summary>
        /// <param name="logger">日志对象</param>
        /// <param name="onPluginCallback">插件回调转发</param>
        public WpfPluginViewFactory(
            YF_Manager_Log logger,
            Action<string, PluginEventArgs> onPluginCallback)
        {
            _logger = logger;
            _onPluginCallback = onPluginCallback;
        }

        /// <summary>
        /// 为指定插件创建 View 和命令处理器。
        /// </summary>
        /// <param name="descriptor">插件描述</param>
        /// <returns>视图实例；创建失败返回 null</returns>
        public PluginViewInstance? Create(PluginDescriptor descriptor)
        {
            try
            {
                Assembly assembly = descriptor.Assembly
                    ?? Assembly.LoadFrom(descriptor.AssemblyPath);
                Type? viewType = assembly.GetType($"{descriptor.Id}.MainControl");
                if (viewType == null || !typeof(UserControl).IsAssignableFrom(viewType))
                {
                    _logger.ErrorInfo("WpfPluginViewFactory.Create",
                        $"{descriptor.Id} 未找到 MainControl");
                    return null;
                }

                var view = (UserControl?)Activator.CreateInstance(viewType);
                if (view == null)
                    return null;

                // 插件 MainControl 构造时通常已经设置 DataContext；没有时再创建 ViewModel
                object? dataContext = view.DataContext;
                if (dataContext is not I_YF_Detail && descriptor.ViewModelType != null)
                {
                    dataContext = Activator.CreateInstance(descriptor.ViewModelType);
                    view.DataContext = dataContext;
                }

                var commandHandler = dataContext as I_YF_Command;
                Subscribe(commandHandler);

                return new PluginViewInstance
                {
                    View = view,
                    CommandHandler = commandHandler
                };
            }
            catch (Exception ex)
            {
                // TargetInvocationException 只暴露「调用目标抛异常」这一句，
                // 真正原因在 InnerException；展开后记录，便于定位插件构造失败原因。
                Exception real = ex;
                while (real is System.Reflection.TargetInvocationException && real.InnerException != null)
                    real = real.InnerException;
                _logger.ErrorInfo("WpfPluginViewFactory.Create",
                    $"{descriptor.Id}: {real.GetType().Name}: {real.Message}");
                return null;
            }
        }

        /// <summary>为插件命令对象订阅回调；静态单例只订阅一次。</summary>
        /// <param name="handler">插件命令处理器</param>
        private void Subscribe(I_YF_Command? handler)
        {
            if (handler == null || !_subscribed.Add(handler))
                return;

            string pluginId = (handler as I_YF_Detail)?.YF_ID ?? string.Empty;
            handler.OnPluginCallback += (_, e) => _onPluginCallback(pluginId, e);
        }
    }
}
