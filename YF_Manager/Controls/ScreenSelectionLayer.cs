using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace YF_Manager.Controls
{
    /// <summary>
    /// 选区完成事件参数：区域为控件局部 DIP 坐标。
    /// </summary>
    public sealed class ScreenSelectionEventArgs : EventArgs
    {
        /// <summary>创建选区事件参数。</summary>
        /// <param name="region">控件局部 DIP 坐标下的选区</param>
        public ScreenSelectionEventArgs(Rect region)
        {
            Region = region;
        }

        /// <summary>控件局部 DIP 坐标下的选区。</summary>
        public Rect Region { get; }
    }

    /// <summary>
    /// 可复用的屏幕选区交互层：
    /// 统一提供半透明遮罩、拖拽矩形、ESC 取消、右键取消、最小选区判断和尺寸提示。
    /// 不负责截图背景、DPI 换算、物理像素转换和插件业务；这些由使用方处理。
    /// </summary>
    public class ScreenSelectionLayer : Grid
    {
        #region 视觉元素

        /// <summary>遮罩层：整屏半透明，可镂空当前选区。</summary>
        private readonly Path _mask = new()
        {
            IsHitTestVisible = false,
            Stretch = Stretch.None
        };

        /// <summary>承载选区和尺寸提示的画布，背景透明以接收鼠标事件。</summary>
        private readonly Canvas _canvas = new()
        {
            Background = Brushes.Transparent
        };

        /// <summary>选区边框。</summary>
        private readonly Rectangle _selectionRect = new()
        {
            IsHitTestVisible = false,
            StrokeThickness = 1.5,
            Visibility = Visibility.Collapsed
        };

        /// <summary>选区尺寸提示容器。</summary>
        private readonly Border _sizeHint = new()
        {
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(7, 3, 7, 3),
            Background = new SolidColorBrush(Color.FromArgb(204, 0, 0, 0)),
            BorderThickness = new Thickness(1)
        };

        /// <summary>选区尺寸提示文本。</summary>
        private readonly TextBlock _sizeHintText = new()
        {
            Foreground = Brushes.White,
            FontSize = 12,
            Text = "0 × 0"
        };

        #endregion

        #region 交互状态

        /// <summary>拖拽起点（控件局部 DIP 坐标）。</summary>
        private Point _startPoint;

        /// <summary>当前选区（控件局部 DIP 坐标）。</summary>
        private Rect _currentRegion = Rect.Empty;

        /// <summary>是否正在拖拽。</summary>
        private bool _dragging;

        /// <summary>宿主窗口，用于 ESC 和关闭。</summary>
        private Window? _hostWindow;

        #endregion

        #region 配置属性

        /// <summary>遮罩画刷，默认半透明黑色。</summary>
        public Brush MaskBrush
        {
            get => _mask.Fill;
            set => _mask.Fill = value;
        }

        /// <summary>选区边框画刷。</summary>
        public Brush SelectionStroke
        {
            get => _selectionRect.Stroke;
            set
            {
                _selectionRect.Stroke = value;
                _sizeHint.BorderBrush = value;
            }
        }

        /// <summary>选区填充画刷。</summary>
        public Brush SelectionFill
        {
            get => _selectionRect.Fill;
            set => _selectionRect.Fill = value;
        }

        /// <summary>是否在选区内镂空遮罩，使选区透出背景。</summary>
        public bool MaskOutsideSelection { get; set; } = true;

        /// <summary>是否显示选区尺寸提示。</summary>
        public bool ShowSizeHint
        {
            get => _sizeHint.Visibility == Visibility.Visible;
            set
            {
                if (!value)
                    _sizeHint.Visibility = Visibility.Collapsed;
            }
        }

        /// <summary>最小有效选区边长（DIP），小于该值视为误触。</summary>
        public double MinimumSelectionSize { get; set; } = 2;

        /// <summary>是否允许右键取消。</summary>
        public bool AllowRightClickCancel { get; set; } = true;

        /// <summary>选区完成后是否关闭宿主窗口，默认 true。</summary>
        public bool CloseWindowOnComplete { get; set; } = true;

        /// <summary>取消后是否关闭宿主窗口，默认 true。</summary>
        public bool CloseWindowOnCancel { get; set; } = true;

        /// <summary>尺寸提示格式化函数；参数为控件局部选区，返回显示文本。</summary>
        public Func<Rect, string>? SizeHintFormatter { get; set; }

        #endregion

        #region 结果属性

        /// <summary>是否已完成有效选区。</summary>
        public bool HasSelection { get; private set; }

        /// <summary>选区结果（控件局部 DIP 坐标）。</summary>
        public Rect SelectedRegion { get; private set; } = Rect.Empty;

        #endregion

        #region 事件

        /// <summary>开始拖拽时触发，使用方可据此隐藏自己的提示面板。</summary>
        public event EventHandler? SelectionStarted;

        /// <summary>选区完成时触发；事件参数为控件局部 DIP 选区。</summary>
        public event EventHandler<ScreenSelectionEventArgs>? SelectionCompleted;

        /// <summary>取消时触发。</summary>
        public event EventHandler? SelectionCancelled;

        /// <summary>选区被复位（过小误触或取消）时触发，使用方可恢复提示面板。</summary>
        public event EventHandler? SelectionReset;

        #endregion

        /// <summary>
        /// 创建选区交互层。
        /// </summary>
        public ScreenSelectionLayer()
        {
            Background = Brushes.Transparent;
            ClipToBounds = true;
            Focusable = true;
            Cursor = Cursors.Cross;

            MaskBrush = new SolidColorBrush(Color.FromArgb(140, 0, 0, 0));
            SelectionStroke = new SolidColorBrush(Color.FromRgb(233, 69, 96));
            SelectionFill = new SolidColorBrush(Color.FromArgb(34, 233, 69, 96));
            _sizeHint.BorderBrush = SelectionStroke;

            // 遮罩在底层，画布接收鼠标并承载选区和尺寸提示
            Children.Add(_mask);
            Children.Add(_canvas);
            _canvas.Children.Add(_selectionRect);
            _sizeHint.Child = _sizeHintText;
            _canvas.Children.Add(_sizeHint);

            _canvas.MouseLeftButtonDown += OnMouseLeftButtonDown;
            _canvas.MouseMove += OnMouseMove;
            _canvas.MouseLeftButtonUp += OnMouseLeftButtonUp;
            _canvas.MouseRightButtonDown += OnMouseRightButtonDown;
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
            SizeChanged += (_, _) => UpdateMask();
        }

        #region 生命周期

        /// <summary>
        /// 加载后挂接宿主窗口的 ESC 键，保证窗口内任意焦点都能取消。
        /// </summary>
        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            _hostWindow = Window.GetWindow(this);
            if (_hostWindow != null)
                _hostWindow.PreviewKeyDown += OnHostPreviewKeyDown;

            ResetSelection();
        }

        /// <summary>
        /// 卸载时解除宿主窗口事件，避免重复打开时多次订阅。
        /// </summary>
        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            if (_hostWindow != null)
                _hostWindow.PreviewKeyDown -= OnHostPreviewKeyDown;
            _hostWindow = null;
        }

        /// <summary>
        /// 宿主窗口 ESC：取消选区并关闭覆盖层。
        /// </summary>
        private void OnHostPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape)
                return;

            e.Handled = true;
            Cancel();
        }

        #endregion

        #region 鼠标交互

        /// <summary>
        /// 鼠标左键按下：记录起点、捕获鼠标并开始显示选区。
        /// </summary>
        private void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _dragging = true;
            _startPoint = e.GetPosition(_canvas);
            _currentRegion = new Rect(_startPoint, new Size(0, 0));
            _canvas.CaptureMouse();
            _selectionRect.Visibility = Visibility.Visible;
            SelectionStarted?.Invoke(this, EventArgs.Empty);
            UpdateVisuals();
        }

        /// <summary>
        /// 鼠标移动：把起点和当前点归一化为非负矩形。
        /// </summary>
        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            if (!_dragging)
                return;

            Point current = e.GetPosition(_canvas);
            _currentRegion = new Rect(
                Math.Min(_startPoint.X, current.X),
                Math.Min(_startPoint.Y, current.Y),
                Math.Abs(current.X - _startPoint.X),
                Math.Abs(current.Y - _startPoint.Y));

            UpdateVisuals();
        }

        /// <summary>
        /// 鼠标左键抬起：有效选区则输出结果，过小则复位等待重新框选。
        /// </summary>
        private void OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!_dragging)
                return;

            _dragging = false;
            _canvas.ReleaseMouseCapture();

            if (_currentRegion.Width < MinimumSelectionSize ||
                _currentRegion.Height < MinimumSelectionSize)
            {
                ResetSelection();
                return;
            }

            HasSelection = true;
            SelectedRegion = _currentRegion;
            SelectionCompleted?.Invoke(this, new ScreenSelectionEventArgs(SelectedRegion));

            if (CloseWindowOnComplete)
                _hostWindow?.Close();
        }

        /// <summary>
        /// 右键取消选区。
        /// </summary>
        private void OnMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (AllowRightClickCancel)
                Cancel();
        }

        #endregion

        #region 视觉刷新

        /// <summary>
        /// 只刷新遮罩几何，供控件尺寸变化时使用。
        /// </summary>
        private void UpdateMask()
        {
            var full = new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight));
            if (MaskOutsideSelection && _currentRegion.Width > 0 && _currentRegion.Height > 0)
            {
                var hole = new RectangleGeometry(_currentRegion);
                _mask.Data = new CombinedGeometry(GeometryCombineMode.Exclude, full, hole);
            }
            else
            {
                _mask.Data = full;
            }
        }

        /// <summary>
        /// 刷新选区边框、遮罩镂空和尺寸提示。
        /// </summary>
        private void UpdateVisuals()
        {
            // 选区边框跟随归一化矩形
            Canvas.SetLeft(_selectionRect, _currentRegion.X);
            Canvas.SetTop(_selectionRect, _currentRegion.Y);
            _selectionRect.Width = _currentRegion.Width;
            _selectionRect.Height = _currentRegion.Height;

            // 遮罩：整屏减去选区；未启用镂空时保持整屏遮罩
            UpdateMask();

            // 尺寸提示：默认显示 DIP 宽高，使用方可替换为物理像素格式
            if (ShowSizeHint)
            {
                _sizeHintText.Text = SizeHintFormatter?.Invoke(_currentRegion)
                    ?? $"{Math.Round(_currentRegion.Width)} × {Math.Round(_currentRegion.Height)}";

                double hintTop = _currentRegion.Y - 30;
                if (hintTop < 0)
                    hintTop = _currentRegion.Y + 6;

                Canvas.SetLeft(_sizeHint, _currentRegion.X);
                Canvas.SetTop(_sizeHint, hintTop);
                _sizeHint.Visibility = Visibility.Visible;
            }
        }

        #endregion

        #region 公共控制

        /// <summary>
        /// 复位交互状态：隐藏选区与尺寸提示，恢复整屏遮罩。
        /// </summary>
        public void ResetSelection()
        {
            _dragging = false;
            _currentRegion = Rect.Empty;
            HasSelection = false;
            SelectedRegion = Rect.Empty;
            _selectionRect.Visibility = Visibility.Collapsed;
            _sizeHint.Visibility = Visibility.Collapsed;

            _mask.Data = new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight));
            SelectionReset?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// 取消当前选区并触发取消事件。
        /// </summary>
        public void Cancel()
        {
            ResetSelection();
            SelectionCancelled?.Invoke(this, EventArgs.Empty);

            if (CloseWindowOnCancel)
                _hostWindow?.Close();
        }

        #endregion
    }
}
