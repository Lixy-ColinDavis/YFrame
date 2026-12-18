using System.Windows;
using Xunit;
using YF_Manager;
using YFrame.Service.Abstractions;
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
            public void ShowPluginManagerDialog() { }
            public void DragWindow(DependencyObject source) { }
            public string? FindResourceString(string key) => null;
        }
    }
}
