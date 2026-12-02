using System;
using YF_Manager;
using YFrame.Model;
using YFrame.Service;

namespace YFrame
{
    /// <summary>
    /// 插件应用服务：
    /// 负责插件激活、命令转发、热键路由和回调日志；
    /// 不持有 UserControl/Grid，也不操作 WPF 可视化树。
    /// </summary>
    public class PluginService
    {
        #region 依赖

        private readonly YF_Manager_Log _logger;
        private readonly YF_Messenger _messenger;
        private readonly PluginCatalog _catalog;

        #endregion

        #region 状态

        /// <summary>当前激活插件元数据。</summary>
        public PluginDescriptor? CurrentPlugin { get; private set; }

        /// <summary>当前插件命令处理器，由 View 层创建视图后回填。</summary>
        public I_YF_Command? CurrentCommandHandler { get; private set; }

        /// <summary>插件激活/卸载事件；View 层据此创建或移除视图。</summary>
        public event Action<PluginDescriptor?>? PluginActivated;

        #endregion

        /// <summary>
        /// 创建插件服务。
        /// </summary>
        /// <param name="logger">日志对象</param>
        /// <param name="messenger">消息中介</param>
        /// <param name="catalog">插件元数据目录</param>
        public PluginService(
            YF_Manager_Log logger,
            YF_Messenger messenger,
            PluginCatalog catalog)
        {
            _logger = logger;
            _messenger = messenger;
            _catalog = catalog;

            // 订阅插件显示请求
            _messenger.Register<PluginShownMessage>(msg =>
            {
                ShowPluginInternal(msg.PluginId);
            });

            // 订阅热键触发
            _messenger.Register<HotkeyTriggeredMessage>(_ =>
            {
                OnHotkeyPressedInternal();
            });

            // 订阅脚本命令
            _messenger.Register<ScriptCommandMessage>(msg =>
            {
                ExecuteScriptCommand(msg.Command);
            });

            _logger.LogInfo("PluginService 初始化完成，已订阅插件/热键/脚本消息");
        }

        #region 插件激活

        /// <summary>
        /// 激活指定插件：只更新元数据并通知 View 层，不创建控件。
        /// </summary>
        /// <param name="pluginId">插件 ID</param>
        /// <returns>插件是否存在</returns>
        public bool ShowPlugin(string pluginId)
        {
            return ShowPluginInternal(pluginId);
        }

        /// <summary>
        /// 内部激活逻辑。
        /// </summary>
        /// <param name="pluginId">插件 ID</param>
        /// <returns>是否成功激活</returns>
        private bool ShowPluginInternal(string pluginId)
        {
            try
            {
                if (!_catalog.TryGet(pluginId, out PluginDescriptor? descriptor) || descriptor == null)
                {
                    _logger.ErrorInfo("PluginService.ShowPlugin", $"插件 {pluginId} 未找到");
                    return false;
                }

                CurrentPlugin = descriptor;
                CurrentCommandHandler = null;

                // View 层订阅该事件后创建 PluginHost 内容；Service 不接触 UserControl
                PluginActivated?.Invoke(descriptor);

                _messenger.Send(new LogAppendMessage($"已切换到插件: {pluginId}"));
                return true;
            }
            catch (Exception ex)
            {
                _logger.ErrorInfo("PluginService.ShowPlugin", ex.Message);
                return false;
            }
        }

        /// <summary>
        /// 由 View 层在创建插件视图后回填命令处理器。
        /// </summary>
        /// <param name="handler">插件命令处理器</param>
        public void AttachCommandHandler(I_YF_Command? handler)
        {
            CurrentCommandHandler = handler;
        }

        /// <summary>
        /// 卸载当前插件并通知 View 层清空宿主。
        /// </summary>
        public void UnloadCurrentPlugin()
        {
            CurrentPlugin = null;
            CurrentCommandHandler = null;
            PluginActivated?.Invoke(null);
            _logger.DebugInfo("当前插件已卸载");
        }

        #endregion

        #region 命令转发

        /// <summary>
        /// 向当前激活的插件发送命令。
        /// </summary>
        /// <param name="command">命令名</param>
        /// <param name="parameter">命令参数</param>
        public void SendCommand(string command, object? parameter = null)
        {
            try
            {
                I_YF_Command? handler = CurrentCommandHandler;
                if (handler == null)
                {
                    _logger.CommandInfo("[命令无目标插件] : " + command);
                    return;
                }

                handler.ExecuteCommand(command, parameter);
                _logger.CommandInfo(command);
            }
            catch (Exception ex)
            {
                _logger.ErrorInfo("PluginService.SendCommand", ex.Message);
            }
        }

        #endregion

        #region 热键路由

        /// <summary>Ctrl+Y 热键路由。</summary>
        public void OnHotkeyPressed()
        {
            OnHotkeyPressedInternal();
        }

        /// <summary>向当前插件发送统一 Hotkey 命令。</summary>
        private void OnHotkeyPressedInternal()
        {
            try
            {
                I_YF_Command? handler = CurrentCommandHandler;
                if (handler == null)
                {
                    _logger.LogInfo("热键 Ctrl+Y 触发，但没有激活的插件");
                    return;
                }

                handler.ExecuteCommand("Hotkey");
                _logger.CommandInfo("热键 Ctrl+Y 触发，已向当前插件发送 Hotkey 命令");
            }
            catch (Exception ex)
            {
                _logger.ErrorInfo("PluginService.OnHotkeyPressed", ex.Message);
            }
        }

        #endregion

        #region 脚本操作

        /// <summary>
        /// 向当前插件发送脚本操作命令（New / Open / Save）。
        /// </summary>
        /// <param name="command">命令名</param>
        public void ExecuteScriptCommand(string command)
        {
            try
            {
                I_YF_Command? handler = CurrentCommandHandler;
                if (handler == null)
                {
                    _logger.LogInfo("没有激活的插件，无法执行脚本操作: " + command);
                    return;
                }

                handler.ExecuteCommand(command);
                _logger.LogInfo($"脚本操作 '{command}' 已发送到插件");
            }
            catch (Exception ex)
            {
                _logger.ErrorInfo("PluginService.ExecuteScriptCommand", ex.Message);
            }
        }

        #endregion

        #region 插件回调

        /// <summary>
        /// 处理插件回调并转发到日志面板。
        /// </summary>
        /// <param name="pluginId">插件 ID</param>
        /// <param name="e">回调参数</param>
        public void HandlePluginCallback(string pluginId, PluginEventArgs e)
        {
            try
            {
                string msg = $"[{pluginId}] 命令:{e.Command} 内容:{e.Data} 时间:{e.Timestamp:HH:mm:ss}";
                _logger.LogInfo(msg);
                _messenger.Send(new LogAppendMessage(msg));
            }
            catch (Exception ex)
            {
                _logger.ErrorInfo("PluginService.HandlePluginCallback", ex.Message);
            }
        }

        #endregion
    }
}
