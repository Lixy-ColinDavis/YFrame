using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using YF_Manager.Controls;

namespace YFrame.View.UC.Toolbox
{
    /// <summary>
    /// 取色器选区覆盖窗：
    /// 通用遮罩、拖拽矩形、ESC 和右键取消由 YF_Manager.Controls.ScreenSelectionLayer 提供；
    /// 本类只保留主屏范围、提示文案和 Config.ScreenScale 物理像素换算。
    /// </summary>
    public class ColorPickerOverlayWindow : Window
    {
        /// <summary>通用选区交互层。</summary>
        private readonly ScreenSelectionLayer _selector;

        /// <summary>选区完成回调（物理像素坐标）。</summary>
        private readonly Action<Rect> _onRegionSelected;

        /// <summary>取消回调。</summary>
        private readonly Action _onCancelled;

        /// <summary>防止关闭事件与选区事件重复回调。</summary>
        private bool _notified;

        /// <summary>
        /// 创建并展示选区覆盖窗。
        /// </summary>
        /// <param name="onRegionSelected">框选完成回调（物理像素坐标）</param>
        /// <param name="onCancelled">按 ESC 或右键取消回调</param>
        public ColorPickerOverlayWindow(Action<Rect> onRegionSelected, Action onCancelled)
        {
            _onRegionSelected = onRegionSelected;
            _onCancelled = onCancelled;

            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = 0;
            Top = 0;
            Width = SystemParameters.PrimaryScreenWidth;
            Height = SystemParameters.PrimaryScreenHeight;
            Cursor = Cursors.Cross;

            _selector = new ScreenSelectionLayer
            {
                MaskBrush = new SolidColorBrush(Color.FromArgb(110, 0, 0, 0)),
                SelectionStroke = Brushes.Red,
                SelectionFill = new SolidColorBrush(Color.FromArgb(20, 255, 0, 0)),
                MaskOutsideSelection = true,
                ShowSizeHint = false,
                MinimumSelectionSize = 1,
                CloseWindowOnComplete = false,
                CloseWindowOnCancel = false
            };

            var hint = new TextBlock
            {
                Text = Application.Current?.TryFindResource("key_Toolbox_OverlayHint") as string
                       ?? "拖拽框选截图区域 · ESC 取消",
                FontSize = 14,
                Foreground = Brushes.White,
                Background = new SolidColorBrush(Color.FromArgb(180, 30, 30, 30)),
                Padding = new Thickness(14, 7, 14, 7),
                Margin = new Thickness(16, 14, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                IsHitTestVisible = false
            };

            var root = new Grid { Background = Brushes.Transparent };
            root.Children.Add(_selector);
            root.Children.Add(hint);
            Content = root;

            _selector.SelectionStarted += (_, _) => hint.Visibility = Visibility.Collapsed;
            _selector.SelectionReset += (_, _) => hint.Visibility = Visibility.Visible;
            _selector.SelectionCompleted += OnSelectionCompleted;
            _selector.SelectionCancelled += OnSelectionCancelled;
            Closed += OnClosedOnce;
        }

        /// <summary>
        /// 把共享层返回的 DIP 选区按配置缩放因子换算成物理像素并回调。
        /// </summary>
        private void OnSelectionCompleted(object? sender, ScreenSelectionEventArgs e)
        {
            if (_notified)
                return;

            _notified = true;
            double factor = GetScreenScaleFactor();
            var physical = new Rect(
                e.Region.X * factor,
                e.Region.Y * factor,
                e.Region.Width * factor,
                e.Region.Height * factor);

            // 先关闭覆盖层再回调，避免取色器截图截到遮罩层本身
            Close();
            _onRegionSelected?.Invoke(physical);
        }

        /// <summary>
        /// 取消选区时只回调一次。
        /// </summary>
        private void OnSelectionCancelled(object? sender, EventArgs e)
        {
            if (_notified)
                return;

            _notified = true;
            Close();
            _onCancelled?.Invoke();
        }

        /// <summary>
        /// 窗口被 Alt+F4 等非选区方式关闭时，仍通知调用方已取消。
        /// </summary>
        private void OnClosedOnce(object? sender, EventArgs e)
        {
            if (_notified)
                return;

            _notified = true;
            _onCancelled?.Invoke();
        }

        /// <summary>
        /// 读取配置中的屏幕缩放因子（百分比/100，默认 125，范围 100-200）。
        /// </summary>
        private static double GetScreenScaleFactor()
        {
            if (int.TryParse(YF_Manager.Config.ScreenScale, out int scale))
                return Math.Clamp(scale, 100, 200) / 100.0;

            return 1.25;
        }
    }
}
