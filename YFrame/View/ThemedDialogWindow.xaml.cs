using System;
using System.Windows;
using System.Windows.Input;

namespace YFrame.View
{
    /// <summary>
    /// 与主界面主题一致的自定义确认/提示弹窗，替代系统原生 MessageBox。
    /// 窗口无原生标题栏，使用主题画刷、圆角卡片、品牌标识和自定义按钮。
    /// </summary>
    public partial class ThemedDialogWindow : Window
    {
        /// <summary>
        /// 创建自定义弹窗；具体标题、正文和按钮由静态方法配置。
        /// </summary>
        public ThemedDialogWindow()
        {
            InitializeComponent();
            Loaded += (_, _) =>
            {
                // 让主操作按钮默认获得焦点，便于直接回车确认。
                ConfirmButton.Focus();
            };
        }

        /// <summary>
        /// 显示确认弹窗。
        /// </summary>
        /// <param name="owner">弹窗所属窗口。</param>
        /// <param name="title">标题文本。</param>
        /// <param name="message">正文文本。</param>
        /// <param name="confirmText">确认按钮文本。</param>
        /// <returns>用户点击确认返回 true；取消、关闭或按 Esc 返回 false。</returns>
        public static bool ShowConfirm(
            Window? owner,
            string title,
            string message,
            string confirmText)
        {
            var dialog = new ThemedDialogWindow();
            dialog.Configure(owner, title, message, confirmText, isConfirm: true);
            return dialog.ShowDialog() == true;
        }

        /// <summary>
        /// 显示单按钮提示弹窗。
        /// </summary>
        /// <param name="owner">弹窗所属窗口。</param>
        /// <param name="title">标题文本。</param>
        /// <param name="message">正文文本。</param>
        public static void ShowInfo(Window? owner, string title, string message)
        {
            var dialog = new ThemedDialogWindow();
            dialog.Configure(owner, title, message, null, isConfirm: false);
            dialog.ShowDialog();
        }

        /// <summary>
        /// 配置弹窗标题、正文、按钮文字和显示模式。
        /// </summary>
        /// <param name="owner">弹窗所属窗口；为空时居中到屏幕。</param>
        /// <param name="title">标题文本。</param>
        /// <param name="message">正文文本。</param>
        /// <param name="confirmText">确认按钮文本；为空时使用“确定”。</param>
        /// <param name="isConfirm">true 显示取消/确认按钮；false 只显示确认按钮。</param>
        private void Configure(
            Window? owner,
            string title,
            string message,
            string? confirmText,
            bool isConfirm)
        {
            Owner = owner;
            WindowStartupLocation = owner is null
                ? WindowStartupLocation.CenterScreen
                : WindowStartupLocation.CenterOwner;
            Title = title;
            TitleText.Text = title;
            MessageText.Text = message;
            CancelButton.Visibility = isConfirm ? Visibility.Visible : Visibility.Collapsed;
            ConfirmButton.Content = string.IsNullOrWhiteSpace(confirmText)
                ? R("key_DialogOk")
                : confirmText;
            ConfirmButton.IsDefault = true;
        }

        /// <summary>
        /// 从应用语言资源读取文本。
        /// </summary>
        /// <param name="key">资源键名。</param>
        /// <returns>本地化文本；找不到时返回键名本身。</returns>
        private static string R(string key)
            => Application.Current?.TryFindResource(key) as string ?? key;

        /// <summary>
        /// 拖动标题区域移动无边框弹窗。
        /// </summary>
        /// <param name="sender">标题区域。</param>
        /// <param name="e">鼠标事件参数。</param>
        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                try
                {
                    DragMove();
                }
                catch (InvalidOperationException)
                {
                    // 鼠标在拖拽开始前释放时忽略即可，不影响弹窗。
                }
            }
        }

        /// <summary>
        /// 右上角关闭按钮：按取消处理。
        /// </summary>
        /// <param name="sender">按钮。</param>
        /// <param name="e">点击事件参数。</param>
        private void CloseButton_Click(object sender, RoutedEventArgs e)
            => CloseWithResult(false);

        /// <summary>
        /// 取消按钮：关闭弹窗并返回取消。
        /// </summary>
        /// <param name="sender">按钮。</param>
        /// <param name="e">点击事件参数。</param>
        private void CancelButton_Click(object sender, RoutedEventArgs e)
            => CloseWithResult(false);

        /// <summary>
        /// 确认按钮：关闭弹窗并返回确认。
        /// </summary>
        /// <param name="sender">按钮。</param>
        /// <param name="e">点击事件参数。</param>
        private void ConfirmButton_Click(object sender, RoutedEventArgs e)
            => CloseWithResult(true);

        /// <summary>
        /// 关闭弹窗并设置对话框返回值；只有 ShowDialog 显示时才能设置 DialogResult。
        /// </summary>
        /// <param name="result">确认返回 true；取消返回 false。</param>
        private void CloseWithResult(bool result)
        {
            DialogResult = result;
            Close();
        }

        /// <summary>
        /// 按 Esc 时按取消关闭弹窗，避免残留模态窗口。
        /// </summary>
        /// <param name="sender">弹窗。</param>
        /// <param name="e">键盘事件参数。</param>
        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                CloseWithResult(false);
            }
        }
    }
}
