using Xunit;
using YF_Manager;
using YFrame.ViewModel;

namespace YFrame.Tests.YFrame.ViewModel
{
    /// <summary>
    /// 状态栏 ViewModel 测试。
    /// </summary>
    public sealed class StatusBarViewModelTests
    {
        /// <summary>CPU/内存文本更新不依赖 WPF 窗口。</summary>
        [Fact]
        public void ShowCpuMemory_UpdatesText()
        {
            var logger = new YF_Manager_Log("StatusBarTests", "Tests");
            var service = new LogService(logger, YF_Messenger.Instance);
            var vm = new StatusBarViewModel(service);

            vm.ShowCpuMemory("12.5", "8.2");

            Assert.Equal("12.5%", vm.Txt_Cpu);
            Assert.Equal("8.2GB", vm.Txt_Memory);
        }

        /// <summary>清空日志后绑定文本同步更新。</summary>
        [Fact]
        public void ClearLog_UpdatesLogText()
        {
            var logger = new YF_Manager_Log("StatusBarTests", "Tests");
            var service = new LogService(logger, YF_Messenger.Instance);
            var vm = new StatusBarViewModel(service);
            service.AppendLog("line");

            vm.ClearLog();

            Assert.Empty(vm.LogText);
        }
    }
}
