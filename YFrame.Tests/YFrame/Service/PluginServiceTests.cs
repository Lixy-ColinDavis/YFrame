using YF_Manager;
using YFrame.Model;
using YFrame.Service;

namespace YFrame.Tests.YFrame.Service
{
    /// <summary>
    /// PluginService 单元测试：
    /// 新架构只测试插件元数据、命令路由和事件，不再创建 WPF 控件。
    /// </summary>
    public class PluginServiceTests
    {
        #region 测试基础设施

        private readonly YF_Manager_Log _logger;
        private readonly YF_Messenger _messenger;
        private readonly PluginCatalog _catalog;

        public PluginServiceTests()
        {
            _logger = new YF_Manager_Log("PluginService测试", "Test", new YF_FileHelper());
            _messenger = new YF_Messenger();
            _catalog = new PluginCatalog(_logger);
        }

        /// <summary>创建插件服务。</summary>
        private PluginService CreateService()
            => new(_logger, _messenger, _catalog);

        /// <summary>向目录添加一个插件描述。</summary>
        private static PluginDescriptor AddPlugin(PluginCatalog catalog, string id, string name)
        {
            var descriptor = new PluginDescriptor
            {
                Id = id,
                Name = name,
                AssemblyPath = id + ".dll"
            };
            catalog.Plugins[id] = descriptor;
            return descriptor;
        }

        /// <summary>创建 Mock 命令处理器，记录接收到的命令。</summary>
        private static I_YF_Command CreateMockCommand(out List<string> receivedCommands)
        {
            var commands = new List<string>();
            receivedCommands = commands;
            return new MockCommand(commands);
        }

        #endregion

        #region 构造函数测试

        /// <summary>构造函数应注册 PluginShownMessage。</summary>
        [Fact]
        public void Constructor_RegistersPluginShownMessage()
        {
            AddPlugin(_catalog, "YF_TestPlugin", "测试插件");
            var service = CreateService();

            _messenger.Send(new PluginShownMessage("YF_TestPlugin"));

            Assert.NotNull(service.CurrentPlugin);
            Assert.Equal("YF_TestPlugin", service.CurrentPlugin!.Id);
        }

        /// <summary>构造函数应注册 HotkeyTriggeredMessage。</summary>
        [Fact]
        public void Constructor_RegistersHotkeyTriggeredMessage()
        {
            AddPlugin(_catalog, "YF_Clicker", "点击器");
            var mockCmd = CreateMockCommand(out var receivedCommands);
            var service = CreateService();
            service.ShowPlugin("YF_Clicker");
            service.AttachCommandHandler(mockCmd);

            _messenger.Send(new HotkeyTriggeredMessage());

            Assert.Contains("Hotkey", receivedCommands);
        }

        /// <summary>构造函数应注册 ScriptCommandMessage。</summary>
        [Fact]
        public void Constructor_RegistersScriptCommandMessage()
        {
            AddPlugin(_catalog, "YF_Test", "测试");
            var mockCmd = CreateMockCommand(out var receivedCommands);
            var service = CreateService();
            service.ShowPlugin("YF_Test");
            service.AttachCommandHandler(mockCmd);

            _messenger.Send(new ScriptCommandMessage("New"));

            Assert.Contains("New", receivedCommands);
        }

        #endregion

        #region ShowPlugin 测试

        /// <summary>插件目录按 ID 排序返回元数据。</summary>
        [Fact]
        public void PluginCatalog_Ordered_ReturnsPluginsById()
        {
            AddPlugin(_catalog, "YF_Zeta", "Z");
            AddPlugin(_catalog, "YF_Alpha", "A");

            var ordered = _catalog.Ordered();

            Assert.Equal(new[] { "YF_Alpha", "YF_Zeta" }, ordered.Select(item => item.Id));
        }

        /// <summary>插件不存在时返回 false。</summary>
        [Fact]
        public void ShowPlugin_ReturnsFalseWhenPluginNotFound()
        {
            var service = CreateService();
            Assert.False(service.ShowPlugin("不存在的插件"));
        }

        /// <summary>插件存在时返回 true 并设置 CurrentPlugin。</summary>
        [Fact]
        public void ShowPlugin_ReturnsTrueAndSetsCurrentPlugin()
        {
            PluginDescriptor descriptor = AddPlugin(_catalog, "YF_Success", "成功插件");
            var service = CreateService();

            bool result = service.ShowPlugin("YF_Success");

            Assert.True(result);
            Assert.Same(descriptor, service.CurrentPlugin);
        }

        /// <summary>激活插件时触发 PluginActivated 事件。</summary>
        [Fact]
        public void ShowPlugin_RaisesPluginActivated()
        {
            AddPlugin(_catalog, "YF_Event", "事件插件");
            var service = CreateService();
            PluginDescriptor? activated = null;
            service.PluginActivated += descriptor => activated = descriptor;

            service.ShowPlugin("YF_Event");

            Assert.NotNull(activated);
            Assert.Equal("YF_Event", activated!.Id);
        }

        /// <summary>卸载插件时清空当前插件并触发 null 事件。</summary>
        [Fact]
        public void UnloadCurrentPlugin_ClearsStateAndRaisesNull()
        {
            AddPlugin(_catalog, "YF_Unload", "卸载插件");
            var service = CreateService();
            service.ShowPlugin("YF_Unload");
            service.AttachCommandHandler(CreateMockCommand(out _));

            PluginDescriptor? activated = new PluginDescriptor();
            service.PluginActivated += descriptor => activated = descriptor;
            service.UnloadCurrentPlugin();

            Assert.Null(service.CurrentPlugin);
            Assert.Null(service.CurrentCommandHandler);
            Assert.Null(activated);
        }

        #endregion

        #region 命令转发

        /// <summary>向当前插件转发命令。</summary>
        [Fact]
        public void SendCommand_ExecutesOnCurrentPlugin()
        {
            AddPlugin(_catalog, "YF_Target", "目标");
            var mockCmd = CreateMockCommand(out var receivedCommands);
            var service = CreateService();
            service.ShowPlugin("YF_Target");
            service.AttachCommandHandler(mockCmd);

            service.SendCommand("自定义命令", 12345);

            Assert.Contains("自定义命令", receivedCommands);
        }

        /// <summary>无激活插件时不抛异常。</summary>
        [Fact]
        public void SendCommand_HandlesNullPlugin()
        {
            var service = CreateService();
            var exception = Record.Exception(() => service.SendCommand("无目标"));
            Assert.Null(exception);
        }

        /// <summary>命令处理器为空时不抛异常。</summary>
        [Fact]
        public void SendCommand_HandlesNullCommandHandler()
        {
            AddPlugin(_catalog, "YF_NoHandler", "无处理器");
            var service = CreateService();
            service.ShowPlugin("YF_NoHandler");

            var exception = Record.Exception(() => service.SendCommand("测试命令"));
            Assert.Null(exception);
        }

        #endregion

        #region 热键路由

        /// <summary>无激活插件时热键不抛异常。</summary>
        [Fact]
        public void OnHotkeyPressed_DoesNotThrowWhenNoPlugin()
        {
            var service = CreateService();
            var exception = Record.Exception(() => service.OnHotkeyPressed());
            Assert.Null(exception);
        }

        /// <summary>热键向当前插件发送统一 Hotkey 命令。</summary>
        [Fact]
        public void OnHotkeyPressed_SendsHotkeyToCurrentPlugin()
        {
            AddPlugin(_catalog, "YF_ScreenOCRTranslate", "OCR");
            var mockCmd = CreateMockCommand(out var receivedCommands);
            var service = CreateService();
            service.ShowPlugin("YF_ScreenOCRTranslate");
            service.AttachCommandHandler(mockCmd);

            service.OnHotkeyPressed();

            Assert.Contains("Hotkey", receivedCommands);
        }

        /// <summary>任意插件都发送统一 Hotkey 命令，不区分插件。</summary>
        [Fact]
        public void OnHotkeyPressed_DoesNotDistinguishPlugin()
        {
            AddPlugin(_catalog, "YF_Clicker", "点击器");
            var mockCmd = CreateMockCommand(out var receivedCommands);
            var service = CreateService();
            service.ShowPlugin("YF_Clicker");
            service.AttachCommandHandler(mockCmd);

            service.OnHotkeyPressed();

            Assert.Contains("Hotkey", receivedCommands);
        }

        #endregion

        #region 脚本操作

        /// <summary>New 命令转发到插件。</summary>
        [Fact]
        public void ExecuteScriptCommand_New_ForwardsToPlugin()
        {
            AddPlugin(_catalog, "YF_KMScript", "脚本");
            var mockCmd = CreateMockCommand(out var receivedCommands);
            var service = CreateService();
            service.ShowPlugin("YF_KMScript");
            service.AttachCommandHandler(mockCmd);

            service.ExecuteScriptCommand("New");

            Assert.Contains("New", receivedCommands);
        }

        /// <summary>Open 命令转发到插件。</summary>
        [Fact]
        public void ExecuteScriptCommand_Open_ForwardsToPlugin()
        {
            AddPlugin(_catalog, "YF_KMScript", "脚本");
            var mockCmd = CreateMockCommand(out var receivedCommands);
            var service = CreateService();
            service.ShowPlugin("YF_KMScript");
            service.AttachCommandHandler(mockCmd);

            service.ExecuteScriptCommand("Open");

            Assert.Contains("Open", receivedCommands);
        }

        /// <summary>Save 命令转发到插件，不做命令名转换。</summary>
        [Fact]
        public void ExecuteScriptCommand_Save_ForwardsToPlugin()
        {
            AddPlugin(_catalog, "YF_KMScript", "脚本");
            var mockCmd = CreateMockCommand(out var receivedCommands);
            var service = CreateService();
            service.ShowPlugin("YF_KMScript");
            service.AttachCommandHandler(mockCmd);

            service.ExecuteScriptCommand("Save");

            Assert.Contains("Save", receivedCommands);
        }

        /// <summary>无激活插件时执行脚本命令不抛异常。</summary>
        [Fact]
        public void ExecuteScriptCommand_HandlesNullPlugin()
        {
            var service = CreateService();
            var exception = Record.Exception(() => service.ExecuteScriptCommand("New"));
            Assert.Null(exception);
        }

        #endregion

        #region 插件回调

        /// <summary>处理插件回调并把消息发送到 Mediator。</summary>
        [Fact]
        public void HandlePluginCallback_SendsLogMessage()
        {
            string? capturedMessage = null;
            _messenger.Register<LogAppendMessage>(msg => capturedMessage = msg.Text);
            var service = CreateService();

            var eventArgs = new PluginEventArgs
            {
                PluginId = "YF_Test",
                Command = "测试命令",
                Data = "测试数据",
                Timestamp = new DateTime(2026, 7, 24, 10, 30, 0)
            };

            service.HandlePluginCallback("YF_Test", eventArgs);

            Assert.NotNull(capturedMessage);
            Assert.Contains("YF_Test", capturedMessage);
            Assert.Contains("测试命令", capturedMessage);
            Assert.Contains("测试数据", capturedMessage);
            Assert.Contains("10:30:00", capturedMessage);
        }

        #endregion

        #region Mock

        private sealed class MockCommand : I_YF_Command
        {
            private readonly List<string> _receivedCommands;

            public MockCommand(List<string> receivedCommands)
            {
                _receivedCommands = receivedCommands;
            }

#pragma warning disable CS0067
            public event EventHandler<PluginEventArgs>? OnPluginCallback;
#pragma warning restore CS0067

            public void ExecuteCommand(string command, object? parameter = null)
            {
                _receivedCommands.Add(command);
            }
        }

        #endregion
    }
}
