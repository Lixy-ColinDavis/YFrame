using System.Windows.Controls;

namespace YFrame.View.UC.Toolbox
{
    /// <summary>
    /// 键盘宏工具视图：界面交互全部通过 ViewModel 完成，
    /// 全局按键监听与模拟输入由 ViewModel 负责。
    /// </summary>
    public partial class KeyboardMacroTool : UserControl
    {
        /// <summary>
        /// 创建键盘宏工具视图。
        /// </summary>
        public KeyboardMacroTool()
        {
            InitializeComponent();
        }
    }
}
