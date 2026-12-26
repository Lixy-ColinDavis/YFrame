using System.Windows;
using Xunit;
using YF_Manager;
using YFrame.Service.Abstractions;
using YFrame.Service.Auth;
using YFrame.ViewModel;

namespace YFrame.Tests.YFrame.ViewModel
{
    /// <summary>
    /// 主壳布局 ViewModel 测试。
    /// </summary>
    public sealed class ShellLayoutViewModelTests
    {
        /// <summary>抽屉与面板状态不依赖真实 Window。</summary>
        [Fact]
        public void ToggleAndSwitch_UpdateState()
        {
            var vm = new ShellLayoutViewModel(
                new HotkeyService(),
                new FakeWindowService(),
                new YF_Manager_Log("ShellTests", "Tests"));

            vm.ToggleLeft();
            vm.ToggleRight();
            vm.SwitchLeft(2);

            Assert.False(vm.LeftVisible);
            Assert.False(vm.RightVisible);
            Assert.True(vm.IsWorkflowActive);
        }

        /// <summary>隐藏左侧内容区后，点击左侧竖排选项会重新展开内容区。</summary>
        [Fact]
        public void HideLeftContent_ThenSwitchLeft_ReopensContent()
        {
            var vm = new ShellLayoutViewModel(
                new HotkeyService(),
                new FakeWindowService(),
                new YF_Manager_Log("ShellTests", "Tests"));

            Assert.True(vm.LeftContentVisible);

            vm.HideLeftContent();
            Assert.False(vm.LeftContentVisible);

            // 点击当前激活的竖排选项也要重新展开内容区
            vm.SwitchLeft(0);
            Assert.True(vm.LeftContentVisible);

            // 隐藏后切换其他选项，应切换并展开
            vm.HideLeftContent();
            Assert.False(vm.LeftContentVisible);
            vm.SwitchLeft(2);
            Assert.True(vm.LeftContentVisible);
            Assert.True(vm.IsWorkflowActive);

            // 外部直接设置活动面板（如选中插件、打开工具）也应展开
            vm.HideLeftContent();
            Assert.False(vm.LeftContentVisible);
            vm.ActiveLeftPanel = 1;
            Assert.True(vm.LeftContentVisible);
        }

        /// <summary>隐藏右侧内容区后，点击“日志”竖排选项会重新展开日志与性能监视器。</summary>
        [Fact]
        public void HideRightContent_ThenSwitchRight_ReopensContent()
        {
            var vm = new ShellLayoutViewModel(
                new HotkeyService(),
                new FakeWindowService(),
                new YF_Manager_Log("ShellTests", "Tests"));

            Assert.True(vm.RightContentVisible);

            vm.HideRightContent();
            Assert.False(vm.RightContentVisible);

            vm.SwitchRight(0);
            Assert.True(vm.RightContentVisible);

            vm.HideRightContent();
            Assert.False(vm.RightContentVisible);
            vm.ActiveRightPanel = 0;
            Assert.True(vm.RightContentVisible);
        }

        /// <summary>全屏切换委托给窗口服务。</summary>
        [Fact]
        public void ToggleFullScreen_UsesWindowService()
        {
            var window = new FakeWindowService();
            var vm = new ShellLayoutViewModel(
                new HotkeyService(),
                window,
                new YF_Manager_Log("ShellTests", "Tests"));

            vm.ToggleFullScreen();

            Assert.True(vm.IsFullScreen);
            Assert.True(window.FullScreenToggled);
        }

        /// <summary>测试用窗口服务。</summary>
        private sealed class FakeWindowService : IWindowService
        {
            /// <summary>是否调用过全屏切换。</summary>
            public bool FullScreenToggled { get; private set; }

            public void ShowMainWindow() { }
            public void HideMainWindow() { }
            public void MinimizeMainWindow() { }
            public void ToggleFullScreen() => FullScreenToggled = true;
            public void Shutdown() { }
            public void ShowDialog(Window window) { }
            public void ShowAboutDialog() { }
            public void ShowCheckUpdateDialog() { }
            public AuthSession? ShowLoginDialog() => null;
            public bool ShowUpdatePrompt(string localVersion, string newVersion) => false;
            public void ShowPluginManagerDialog() { }
            public void DragWindow(DependencyObject source) { }
            public string? FindResourceString(string key) => null;
        }
    }
}
