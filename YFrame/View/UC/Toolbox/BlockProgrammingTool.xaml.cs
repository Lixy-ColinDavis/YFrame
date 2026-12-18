using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using YF_Manager;
using YFrame.Model.Toolbox;
using YFrame.ViewModel.Toolbox;

namespace YFrame.View.UC.Toolbox
{
    /// <summary>
    /// 积木键盘宏视图：
    /// 负责积木的结构化渲染、拖拽拼接、画布点击触发和日志滚动；
    /// 脚本执行、键盘钩子和状态由 ViewModel 负责。
    /// </summary>
    public partial class BlockProgrammingTool : UserControl
    {
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        private const int VkLeftButton = 0x01;
        private BlockProgrammingViewModel? _viewModel;
        private BlockNode? _dragNode;
        private DateTime _suppressPaletteClickUntil;
        private bool _dropPending;
        private bool _renderScheduled;
        private bool _manualDragActive;
        private BlockNode? _pendingNode;
        private BlockKind? _pendingKind;
        private UIElement? _dragSource;
        private FrameworkElement? _dragPreview;
        private Border? _dragSourceBlock;
        private readonly List<BlockNode> _dragSegmentNodes = new();
        private readonly List<FrameworkElement> _dragSegmentElements = new();
        private Point _dragStartCanvas;
        private Vector _dragOffset;
        private Point _dragOriginTopLeft;
        private readonly DispatcherTimer _dragTimer;

        /// <summary>创建积木键盘宏视图。</summary>
        public BlockProgrammingTool()
        {
            InitializeComponent();
            DataContextChanged += OnDataContextChanged;
            Loaded += (_, _) => RenderCanvas();

            // 按钮会自己捕获鼠标并处理 MouseUp，这里用 handledEventsToo 确保仍能收到松开事件
            AddHandler(PreviewMouseMoveEvent, new MouseEventHandler(OnManualDragMove), true);
            AddHandler(Mouse.PreviewMouseUpEvent, new MouseButtonEventHandler(OnManualDragUp), true);

            // 兜底：某些按钮模板不会把 MouseUp 传上来，用定时器检测左键释放
            _dragTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(30)
            };
            _dragTimer.Tick += OnDragTimerTick;
        }

        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (_viewModel != null)
            {
                _viewModel.LayoutChanged -= OnLayoutChanged;
            }

            _viewModel = DataContext as BlockProgrammingViewModel;

            if (_viewModel != null)
            {
                _viewModel.LayoutChanged += OnLayoutChanged;
            }

            RenderCanvas();
        }

        /// <summary>
        /// 延迟重绘画布。
        /// 不能在 Drop 回调或 OLE 拖放循环内部同步重建视觉树，
        /// 否则拖拽源会被提前删除，下一次 DoDragDrop 会触发 Dispatcher 嵌套异常。
        /// </summary>
        private void OnLayoutChanged()
        {
            if (_dragNode != null || _manualDragActive || _dropPending)
                return;

            ScheduleRender();
        }

        private void ScheduleRender()
        {
            if (_renderScheduled)
                return;

            _renderScheduled = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _renderScheduled = false;

                if (_dragNode != null || _manualDragActive || _dropPending)
                    return;

                RenderCanvas();
            }), DispatcherPriority.Background);
        }

        /// <summary>重绘全部根脚本。</summary>
        private void RenderCanvas()
        {
            if (BlockCanvas == null)
                return;

            // 拖拽期间绝不重建视觉树，避免删除正在被 OLE 拖放使用的源控件
            if (_dragNode != null || _manualDragActive || _dropPending)
                return;

            BlockCanvas.Children.Clear();

            if (_viewModel != null)
            {
                foreach (var chain in _viewModel.Scripts)
                {
                    FrameworkElement visual = BuildChain(chain);
                    Canvas.SetLeft(visual, chain.X);
                    Canvas.SetTop(visual, chain.Y);
                    BlockCanvas.Children.Add(visual);
                }
            }

            EmptyHint.Visibility = _viewModel == null || _viewModel.Scripts.Count == 0
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        /// <summary>构建一条积木链。</summary>
        private StackPanel BuildChain(BlockChain chain)
        {
            var panel = new StackPanel
            {
                Orientation = Orientation.Vertical,
                Width = double.NaN,
                HorizontalAlignment = HorizontalAlignment.Left
            };

            foreach (var block in chain.Blocks)
                panel.Children.Add(BuildBlock(block));

            return panel;
        }

        /// <summary>构建单个积木的视觉树。</summary>
        private Border BuildBlock(BlockNode node)
        {
            Color color = (Color)ColorConverter.ConvertFromString(node.ColorHex);
            var block = new Border
            {
                Tag = node,
                AllowDrop = true,
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(color),
                Margin = new Thickness(0, 0, 0, 5),
                HorizontalAlignment = HorizontalAlignment.Left,
                Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    BlurRadius = 12,
                    ShadowDepth = 3,
                    Opacity = 0.35,
                    Color = Colors.Black
                }
            };

            var outer = new StackPanel();

            var header = new Border
            {
                Padding = new Thickness(12, 7, 12, 7),
                Background = Brushes.Transparent,
                Cursor = Cursors.SizeAll
            };

            var line = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };

            line.Children.Add(new TextBlock
            {
                Text = node.Icon,
                FontSize = 14,
                Margin = new Thickness(0, 0, 7, 0),
                VerticalAlignment = VerticalAlignment.Center
            });

            line.Children.Add(new TextBlock
            {
                Text = node.Title,
                Foreground = Brushes.White,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            });

            AddParameters(line, node);

            header.Child = line;
            outer.Children.Add(header);

            if (node.Kind == BlockKind.Loop)
            {
                var body = new Border
                {
                    Name = "LoopBody",
                    Tag = node,
                    AllowDrop = true,
                    Margin = new Thickness(16, 0, 8, 8),
                    Padding = new Thickness(8),
                    MinHeight = 42,
                    CornerRadius = new CornerRadius(5),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(90, 0, 0, 0)),
                    BorderThickness = new Thickness(1),
                    Background = new SolidColorBrush(Color.FromArgb(70, 0, 0, 0))
                };

                body.DragOver += Block_DragOver;
                body.Drop += Block_Drop;

                var bodyContent = BuildChain(node.Children);
                if (node.Children.Blocks.Count == 0)
                {
                    bodyContent.Children.Add(new TextBlock
                    {
                        Text = "把积木拖到这里…",
                        FontSize = 11,
                        Foreground = new SolidColorBrush(Color.FromArgb(150, 255, 255, 255)),
                        Margin = new Thickness(4, 8, 4, 8)
                    });
                }

                body.Child = bodyContent;
                outer.Children.Add(body);
            }

            block.Child = outer;
            block.DragOver += Block_DragOver;
            block.Drop += Block_Drop;

            header.PreviewMouseLeftButtonDown += (s, e) =>
            {
                if (IsInputControl(e.OriginalSource))
                    return;

                // 双击删除：立即清掉拖拽状态并重绘，不再等下一次拖拽
                if (e.ClickCount == 2)
                {
                    e.Handled = true;
                    _viewModel?.RemoveNode(node);
                    ResetManualDrag();
                    Dispatcher.BeginInvoke(new Action(RenderCanvas), DispatcherPriority.Background);
                    return;
                }

                _pendingNode = node;
                _pendingKind = null;
                _dragSource = header;
                _dragSourceBlock = block;
                _dragStartCanvas = e.GetPosition(BlockCanvas);
                _dragOriginTopLeft = block.TranslatePoint(new Point(0, 0), BlockCanvas);
                _dragOffset = _dragStartCanvas - _dragOriginTopLeft;
                _dragNode = node;

                _dragSegmentNodes.Clear();
                _dragSegmentNodes.AddRange(
                    _viewModel?.GetFollowingSegment(node) ?? new[] { node });
                _dragSegmentElements.Clear();
                foreach (var segmentNode in _dragSegmentNodes)
                {
                    var element = FindBlockElement(segmentNode);
                    if (element != null)
                        _dragSegmentElements.Add(element);
                }
            };

            return block;
        }

        /// <summary>给积木添加参数控件。</summary>
        private void AddParameters(StackPanel line, BlockNode node)
        {
            switch (node.Kind)
            {
                case BlockKind.WhenKey:
                {
                    var combo = new ComboBox
                    {
                        ItemsSource = _viewModel?.KeyOptions,
                        DisplayMemberPath = nameof(BlockProgrammingViewModel.KeyOption.Display),
                        SelectedValuePath = nameof(BlockProgrammingViewModel.KeyOption.Token),
                        SelectedValue = node.TriggerKey,
                        Width = 104,
                        Height = 25,
                        Margin = new Thickness(8, 0, 0, 0),
                        FontSize = 11.5,
                        VerticalContentAlignment = VerticalAlignment.Center
                    };
                    combo.SelectionChanged += (_, _) =>
                    {
                        if (combo.SelectedValue is string key)
                            node.TriggerKey = key;
                    };
                    line.Children.Add(combo);
                    break;
                }
                case BlockKind.Wait:
                {
                    line.Children.Add(new TextBlock
                    {
                        Text = " ",
                        Foreground = Brushes.White
                    });
                    line.Children.Add(CreateNumberBox(node.WaitValue, value => node.WaitValue = value, 68));
                    var unit = new ComboBox
                    {
                        ItemsSource = new[] { "毫秒 ms", "秒 s" },
                        SelectedIndex = node.WaitInSeconds ? 1 : 0,
                        Width = 82,
                        Height = 25,
                        Margin = new Thickness(5, 0, 0, 0),
                        FontSize = 11.5,
                        VerticalContentAlignment = VerticalAlignment.Center
                    };
                    unit.SelectionChanged += (_, _) =>
                        node.WaitInSeconds = unit.SelectedIndex == 1;
                    line.Children.Add(unit);
                    break;
                }
                case BlockKind.Loop:
                {
                    var mode = new ComboBox
                    {
                        ItemsSource = new[] { "次数", "直到时长" },
                        SelectedIndex = node.LoopUntilDuration ? 1 : 0,
                        Width = 86,
                        Height = 25,
                        Margin = new Thickness(8, 0, 0, 0),
                        FontSize = 11.5,
                        VerticalContentAlignment = VerticalAlignment.Center
                    };

                    var countBox = CreateNumberBox(
                        node.LoopCount,
                        value => node.LoopCount = Math.Max(0, value),
                        54);
                    countBox.Margin = new Thickness(5, 0, 0, 0);

                    var countLabel = new TextBlock
                    {
                        Text = " 次 (0=无限)",
                        Foreground = new SolidColorBrush(Color.FromArgb(210, 255, 255, 255)),
                        FontSize = 11,
                        VerticalAlignment = VerticalAlignment.Center
                    };

                    var durationBox = CreateDoubleBox(
                        node.LoopDurationSeconds,
                        value => node.LoopDurationSeconds = Math.Max(0, value),
                        58);
                    durationBox.Margin = new Thickness(5, 0, 0, 0);

                    var durationLabel = new TextBlock
                    {
                        Text = " 秒",
                        Foreground = Brushes.White,
                        FontSize = 11.5,
                        VerticalAlignment = VerticalAlignment.Center
                    };

                    void RefreshLoopMode()
                    {
                        bool until = mode.SelectedIndex == 1;
                        node.LoopUntilDuration = until;
                        countBox.Visibility = until ? Visibility.Collapsed : Visibility.Visible;
                        countLabel.Visibility = until ? Visibility.Collapsed : Visibility.Visible;
                        durationBox.Visibility = until ? Visibility.Visible : Visibility.Collapsed;
                        durationLabel.Visibility = until ? Visibility.Visible : Visibility.Collapsed;
                    }

                    mode.SelectionChanged += (_, _) => RefreshLoopMode();

                    line.Children.Add(new TextBlock
                    {
                        Text = " ",
                        Foreground = Brushes.White
                    });
                    line.Children.Add(mode);
                    line.Children.Add(countBox);
                    line.Children.Add(countLabel);
                    line.Children.Add(durationBox);
                    line.Children.Add(durationLabel);
                    RefreshLoopMode();
                    break;
                }
                case BlockKind.Random:
                {
                    line.Children.Add(new TextBlock { Text = " ", Foreground = Brushes.White });
                    line.Children.Add(CreateNumberBox(node.RandomMin, value => node.RandomMin = value, 58));
                    line.Children.Add(new TextBlock
                    {
                        Text = " ~ ",
                        Foreground = Brushes.White,
                        VerticalAlignment = VerticalAlignment.Center
                    });
                    line.Children.Add(CreateNumberBox(node.RandomMax, value => node.RandomMax = value, 58));
                    break;
                }
                case BlockKind.PressKey:
                {
                    var combo = new ComboBox
                    {
                        ItemsSource = _viewModel?.KeyOptions,
                        DisplayMemberPath = nameof(BlockProgrammingViewModel.KeyOption.Display),
                        SelectedValuePath = nameof(BlockProgrammingViewModel.KeyOption.Token),
                        SelectedValue = node.PressKey,
                        Width = 76,
                        Height = 25,
                        Margin = new Thickness(8, 0, 0, 0),
                        FontSize = 11.5,
                        VerticalContentAlignment = VerticalAlignment.Center
                    };
                    combo.SelectionChanged += (_, _) =>
                    {
                        if (combo.SelectedValue is string key)
                            node.PressKey = key;
                    };
                    line.Children.Add(new TextBlock
                    {
                        Text = " 按键 ",
                        Foreground = Brushes.White,
                        VerticalAlignment = VerticalAlignment.Center
                    });
                    line.Children.Add(combo);
                    break;
                }
            }
        }

        /// <summary>创建数字输入框，失焦时回写模型。</summary>
        private static TextBox CreateNumberBox(int value, Action<int> setter, double width)
        {
            var box = new TextBox
            {
                Text = value.ToString(),
                Width = width,
                Height = 25,
                FontSize = 11.5,
                Padding = new Thickness(4, 0, 4, 0),
                VerticalContentAlignment = VerticalAlignment.Center,
                BorderThickness = new Thickness(1)
            };

            // 输入框跟随主题，避免白色主题下白底白字
            box.SetResourceReference(Control.BackgroundProperty, "PanelBrush");
            box.SetResourceReference(Control.ForegroundProperty, "TextBrush");
            box.SetResourceReference(Control.BorderBrushProperty, "BorderBrush");
            box.SetResourceReference(TextBoxBase.CaretBrushProperty, "TextBrush");

            box.LostFocus += (_, _) =>
            {
                if (int.TryParse(box.Text, out int result))
                    setter(result);
                else
                    box.Text = value.ToString();
            };

            return box;
        }

        /// <summary>创建小数输入框，失焦时回写模型。</summary>
        private static TextBox CreateDoubleBox(double value, Action<double> setter, double width)
        {
            var box = new TextBox
            {
                Text = value.ToString("0.###"),
                Width = width,
                Height = 25,
                FontSize = 11.5,
                Padding = new Thickness(4, 0, 4, 0),
                VerticalContentAlignment = VerticalAlignment.Center,
                BorderThickness = new Thickness(1)
            };

            // 输入框跟随主题，避免白色主题下白底白字
            box.SetResourceReference(Control.BackgroundProperty, "PanelBrush");
            box.SetResourceReference(Control.ForegroundProperty, "TextBrush");
            box.SetResourceReference(Control.BorderBrushProperty, "BorderBrush");
            box.SetResourceReference(TextBoxBase.CaretBrushProperty, "TextBrush");

            box.LostFocus += (_, _) =>
            {
                if (double.TryParse(box.Text, out double result))
                    setter(result);
                else
                    box.Text = value.ToString("0.###");
            };

            return box;
        }

        private static bool IsInputControl(object? source)
            => source is DependencyObject dependency &&
               (FindParent<TextBox>(dependency) != null ||
                FindParent<ComboBox>(dependency) != null ||
                FindParent<CheckBox>(dependency) != null);

        private static T? FindParent<T>(DependencyObject? child) where T : DependencyObject
        {
            while (child != null)
            {
                if (child is T target)
                    return target;

                child = VisualTreeHelper.GetParent(child);
            }

            return null;
        }

        #region 拖拽

        private void Palette_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed || sender is not Button button ||
                _manualDragActive || _dropPending)
                return;

            if (button.Tag is not string tag ||
                !Enum.TryParse(tag, out BlockKind kind))
                return;

            _pendingKind = kind;
            _pendingNode = null;
            _dragSource = button;
            _dragSourceBlock = null;
            _dragStartCanvas = e.GetPosition(BlockCanvas);
            _dragOffset = new Vector(0, 0);
        }

        /// <summary>手动拖拽移动：积木预览跟随鼠标，不再使用 OLE DragDrop。</summary>
        private void OnManualDragMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                if (_manualDragActive)
                    FinishManualDrag(e.GetPosition(BlockCanvas), e.GetPosition(PalettePanel));
                else
                    CancelManualDrag();
                return;
            }

            if (_pendingNode == null && _pendingKind == null)
                return;

            Point position = e.GetPosition(BlockCanvas);

            if (!_manualDragActive)
            {
                Vector delta = position - _dragStartCanvas;
                if (Math.Abs(delta.X) < 4 && Math.Abs(delta.Y) < 4)
                    return;

                StartManualDrag(position);
            }

            UpdateDragPreview(position);
        }

        /// <summary>松开鼠标：按当前落点完成移动或拼接。</summary>
        private void OnManualDragUp(object sender, MouseButtonEventArgs e)
        {
            if (!_manualDragActive)
            {
                CancelManualDrag();
                return;
            }

            FinishManualDrag(e.GetPosition(BlockCanvas), e.GetPosition(PalettePanel));
        }

        /// <summary>定时兜底：按钮捕获鼠标时 MouseUp 可能传不到 UserControl。</summary>
        private void OnDragTimerTick(object? sender, EventArgs e)
        {
            if (!_manualDragActive)
            {
                _dragTimer.Stop();
                return;
            }

            Point position = Mouse.GetPosition(BlockCanvas);
            UpdateDragPreview(position);

            // WPF 的 Mouse.LeftButton 在按钮捕获时可能滞后，用 Win32 状态兜底
            bool leftDown = (GetAsyncKeyState(VkLeftButton) & 0x8000) != 0;
            if (!leftDown || Mouse.LeftButton == MouseButtonState.Released)
                FinishManualDrag(position, Mouse.GetPosition(PalettePanel));
        }

        /// <summary>提交拖拽结果：按落点移动、拼接或删除。</summary>
        private void FinishManualDrag(Point position, Point palettePosition)
        {
            if (!_manualDragActive)
                return;

            var viewModel = _viewModel;

            try
            {
                if (viewModel == null)
                    return;

                bool overPalette = IsPointerOverPalette(palettePosition);

                if (overPalette)
                {
                    if (_pendingNode != null)
                        viewModel.RemoveNode(_pendingNode);
                    return;
                }

                var hit = FindDropTarget(position);
                BlockNode? target = hit.Node;
                bool intoLoop = target != null && target.Kind == BlockKind.Loop &&
                                (hit.Element?.Name == "LoopBody" ||
                                 (hit.Element != null &&
                                  position.Y > hit.Element.TranslatePoint(new Point(0, 0), BlockCanvas).Y + 42));

                if (_pendingNode != null)
                {
                    if (target != null)
                    {
                        viewModel.MoveNodeTree(_pendingNode, target, intoLoop, 0, 0);
                    }
                    else
                    {
                        // 按鼠标实际位移移动整棵子树：新左上是原左上 + delta
                        double x = _dragOriginTopLeft.X + (position.X - _dragStartCanvas.X);
                        double y = _dragOriginTopLeft.Y + (position.Y - _dragStartCanvas.Y);
                        viewModel.MoveNodeTree(_pendingNode, null, false, x, y);
                    }
                }
                else if (_pendingKind is BlockKind kind)
                {
                    var node = viewModel.CreateNode(kind);

                    if (target != null && intoLoop)
                    {
                        viewModel.InsertIntoLoop(target, node);
                    }
                    else if (target != null && !node.IsHat)
                    {
                        viewModel.InsertAfter(target, node);
                    }
                    else if (node.IsHat || viewModel.Scripts.Count == 0)
                    {
                        viewModel.AddRoot(kind, position.X, position.Y);
                    }
                    else
                    {
                        // 空白处不自动接龙：保持为独立积木，用户再拖到目标上拼接
                        viewModel.AddRoot(kind, position.X, position.Y);
                    }
                }
            }
            finally
            {
                EndManualDrag();
            }
        }

        /// <summary>开始手动拖拽：创建跟随鼠标的预览块。</summary>
        private void StartManualDrag(Point position)
        {
            _manualDragActive = true;
            _suppressPaletteClickUntil = DateTime.UtcNow.AddMilliseconds(700);

            if (_pendingNode != null && _dragSourceBlock != null)
            {
                var stack = new StackPanel
                {
                    Opacity = 0.82,
                    IsHitTestVisible = false
                };

                foreach (var sourceElement in _dragSegmentElements)
                {
                    stack.Children.Add(new Border
                    {
                        Width = sourceElement.ActualWidth,
                        Height = sourceElement.ActualHeight,
                        Background = new VisualBrush(sourceElement)
                        {
                            Stretch = Stretch.None,
                            AlignmentX = AlignmentX.Left,
                            AlignmentY = AlignmentY.Top
                        }
                    });
                    sourceElement.Opacity = 0.3;
                }

                if (stack.Children.Count == 0)
                {
                    stack.Children.Add(new Border
                    {
                        Width = _dragSourceBlock.ActualWidth,
                        Height = _dragSourceBlock.ActualHeight,
                        Background = new VisualBrush(_dragSourceBlock)
                    });
                    _dragSourceBlock.Opacity = 0.3;
                }

                _dragPreview = stack;
                BlockCanvas.Children.Add(_dragPreview);
                Canvas.SetLeft(_dragPreview, _dragOriginTopLeft.X);
                Canvas.SetTop(_dragPreview, _dragOriginTopLeft.Y);
            }
            else if (_pendingKind is BlockKind kind)
            {
                var previewNode = new BlockNode { Kind = kind };
                var color = (Color)ColorConverter.ConvertFromString(previewNode.ColorHex);
                _dragPreview = new Border
                {
                    Width = 180,
                    Height = 38,
                    CornerRadius = new CornerRadius(8),
                    Background = new SolidColorBrush(color),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(170, 255, 255, 255)),
                    BorderThickness = new Thickness(1),
                    Opacity = 0.9,
                    IsHitTestVisible = false,
                    Child = new TextBlock
                    {
                        Text = previewNode.Icon + "  " + previewNode.Title,
                        Foreground = Brushes.White,
                        FontSize = 12,
                        FontWeight = FontWeights.SemiBold,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(12, 0, 8, 0)
                    }
                };
                BlockCanvas.Children.Add(_dragPreview);
                Canvas.SetLeft(_dragPreview, position.X);
                Canvas.SetTop(_dragPreview, position.Y);
            }

            Mouse.Capture(this);
            _dragTimer.Start();
        }

        /// <summary>让预览块跟随鼠标。</summary>
        private void UpdateDragPreview(Point position)
        {
            if (_dragPreview == null)
                return;

            Canvas.SetLeft(_dragPreview, position.X - _dragOffset.X);
            Canvas.SetTop(_dragPreview, position.Y - _dragOffset.Y);
        }

        /// <summary>结束拖拽并清理预览、鼠标捕获和状态。</summary>
        private void EndManualDrag()
        {
            // 先标记结束，避免 Mouse.Capture(null) 触发的事件重新进入 FinishManualDrag
            _manualDragActive = false;
            _dragTimer.Stop();
            Mouse.Capture(null);
            _pendingNode = null;
            _pendingKind = null;
            _dragSource = null;

            if (_dragPreview != null)
            {
                BlockCanvas.Children.Remove(_dragPreview);
                _dragPreview = null;
            }

            foreach (var element in _dragSegmentElements)
                element.Opacity = 1;
            _dragSegmentElements.Clear();
            _dragSegmentNodes.Clear();

            if (_dragSourceBlock != null)
            {
                _dragSourceBlock.Opacity = 1;
                _dragSourceBlock = null;
            }

            _dragNode = null;
            _suppressPaletteClickUntil = DateTime.UtcNow.AddMilliseconds(400);
            ScheduleRender();
        }

        private void CancelManualDrag()
        {
            if (_manualDragActive)
                EndManualDrag();
            else
            {
                _pendingNode = null;
                _pendingKind = null;
                _dragSource = null;
                _dragSourceBlock = null;
                _dragNode = null;
            }
        }

        private (BlockNode? Node, FrameworkElement? Element) FindBlockAt(Point point)
        {
            var hit = VisualTreeHelper.HitTest(BlockCanvas, point);
            var current = hit?.VisualHit as DependencyObject;

            while (current != null)
            {
                if (current is FrameworkElement element && element.Tag is BlockNode node)
                {
                    // 忽略正在拖拽的整段积木，避免把子树放到自己身上
                    if (!_dragSegmentElements.Contains(element) &&
                        !_dragSegmentNodes.Contains(node))
                        return (node, element);
                }

                current = VisualTreeHelper.GetParent(current);
            }

            return (null, null);
        }

        private FrameworkElement? FindBlockElement(BlockNode node)
            => FindBlockElements(BlockCanvas).FirstOrDefault(e => e.Tag == node);

        /// <summary>
        /// 找落点：优先精确命中；否则找指针附近最近的积木，
        /// 让拖离后的积木靠近链尾时也能重新接上。
        /// </summary>
        private (BlockNode? Node, FrameworkElement? Element) FindDropTarget(Point point)
        {
            var exact = FindBlockAt(point);
            if (exact.Node != null)
                return exact;

            (BlockNode? Node, FrameworkElement? Element) best = (null, null);
            double bestDistance = 48;

            foreach (var element in FindBlockElements(BlockCanvas))
            {
                if (element == _dragSourceBlock ||
                    _dragSegmentElements.Contains(element) ||
                    element.Tag is not BlockNode node ||
                    _dragSegmentNodes.Contains(node))
                    continue;

                try
                {
                    Rect rect = element.TransformToAncestor(BlockCanvas)
                        .TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));

                    double dx = point.X < rect.Left ? rect.Left - point.X :
                                point.X > rect.Right ? point.X - rect.Right : 0;
                    double dy = point.Y < rect.Top ? rect.Top - point.Y :
                                point.Y > rect.Bottom ? point.Y - rect.Bottom : 0;
                    double distance = Math.Sqrt(dx * dx + dy * dy);

                    if (distance < bestDistance)
                    {
                        bestDistance = distance;
                        best = (node, element);
                    }
                }
                catch (InvalidOperationException)
                {
                    // 元素不在同一视觉树时忽略
                }
            }

            return best;
        }

        private static IEnumerable<FrameworkElement> FindBlockElements(DependencyObject root)
        {
            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is FrameworkElement element && element.Tag is BlockNode)
                    yield return element;

                foreach (var nested in FindBlockElements(child))
                    yield return nested;
            }
        }
        private bool IsPointerOverPalette(Point palettePoint)
        {
            return PalettePanel != null &&
                   palettePoint.X >= 0 &&
                   palettePoint.Y >= 0 &&
                   palettePoint.X <= PalettePanel.ActualWidth &&
                   palettePoint.Y <= PalettePanel.ActualHeight;
        }

        private void ResetManualDrag()
        {
            _dragTimer.Stop();
            Mouse.Capture(null);
            _manualDragActive = false;
            _pendingNode = null;
            _pendingKind = null;
            _dragNode = null;
            _dragSource = null;

            foreach (var element in _dragSegmentElements)
                element.Opacity = 1;
            _dragSegmentElements.Clear();
            _dragSegmentNodes.Clear();

            if (_dragPreview != null)
            {
                BlockCanvas.Children.Remove(_dragPreview);
                _dragPreview = null;
            }

            _dragSourceBlock = null;
        }

        private void Palette_Click(object sender, RoutedEventArgs e)
        {
            // 拖拽结束后 WPF 仍可能补发 Click，必须忽略，否则会生成第二个积木
            if (DateTime.UtcNow < _suppressPaletteClickUntil || sender is not Button button)
                return;

            if (button.Tag is not string tag ||
                !Enum.TryParse(tag, out BlockKind kind))
                return;

            _viewModel?.AddRoot(kind, 40 + _viewModel.Scripts.Count * 16, 40 + _viewModel.Scripts.Count * 24);
        }

        private void Block_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = DragDropEffects.Move;
            e.Handled = true;
        }

        private void BlockCanvas_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = DragDropEffects.Move;
            e.Handled = true;
        }

        private void BlockCanvas_Drop(object sender, DragEventArgs e)
        {
            if (_viewModel == null || !e.Data.GetDataPresent(typeof(BlockDragData)))
                return;

            var data = (BlockDragData)e.Data.GetData(typeof(BlockDragData))!;
            Point position = e.GetPosition(BlockCanvas);
            var viewModel = _viewModel;
            e.Handled = true;
            _dropPending = true;

            // Drop 回调中不能同步修改/重建树，必须等 OLE 拖放循环退出
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (viewModel == null)
                    return;

                try
                {
                    if (data.FromPalette && data.NewKind is BlockKind kind)
                    {
                        var node = viewModel.CreateNode(kind);
                        if (node.IsHat || viewModel.Scripts.Count == 0)
                        {
                            viewModel.AddRoot(kind, position.X, position.Y);
                        }
                        else
                        {
                            // 非帽子积木落到空白处时追加到最近的根脚本，
                            // 避免看起来已拼接、实际却是多个独立脚本。
                            var chain = viewModel.Scripts
                                .OrderBy(c => Math.Abs(c.X - position.X) + Math.Abs(c.Y - position.Y))
                                .First();
                            viewModel.AppendToChain(chain, node);
                        }
                    }
                    else if (data.Node != null)
                    {
                        viewModel.MoveNode(data.Node, null, false, position.X, position.Y);
                    }
                }
                finally
                {
                    _dropPending = false;
                    ScheduleRender();
                }
            }), DispatcherPriority.Background);
        }

        private void Block_Drop(object sender, DragEventArgs e)
        {
            if (_viewModel == null ||
                sender is not FrameworkElement targetElement ||
                targetElement.Tag is not BlockNode target ||
                !e.Data.GetDataPresent(typeof(BlockDragData)))
                return;

            var data = (BlockDragData)e.Data.GetData(typeof(BlockDragData))!;
            bool intoLoop = target.Kind == BlockKind.Loop &&
                            (targetElement.Name == "LoopBody" ||
                             e.GetPosition(targetElement).Y > 42);
            Point targetPosition = targetElement.TranslatePoint(new Point(0, 0), BlockCanvas);
            var viewModel = _viewModel;

            e.Handled = true;
            _dropPending = true;

            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (viewModel == null)
                    return;

                try
                {
                    if (data.FromPalette && data.NewKind is BlockKind kind)
                    {
                        var node = viewModel.CreateNode(kind);
                        if (intoLoop)
                            viewModel.InsertIntoLoop(target, node);
                        else if (node.IsHat)
                            viewModel.AddRoot(kind, targetPosition.X + 24, targetPosition.Y + 8);
                        else
                            viewModel.InsertAfter(target, node);
                    }
                    else if (data.Node != null)
                    {
                        viewModel.MoveNode(data.Node, target, intoLoop, 0, 0);
                    }
                }
                finally
                {
                    _dropPending = false;
                    ScheduleRender();
                }
            }), DispatcherPriority.Background);
        }

        private void BlockCanvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource == BlockCanvas)
                _viewModel?.TriggerCanvasClick();
        }

        #endregion

        private void ClearCanvas_Click(object sender, RoutedEventArgs e)
            => _viewModel?.Clear();

        /// <summary>拖拽数据：来自工具箱的新积木，或画布中的已有积木。</summary>
        private sealed record BlockDragData(BlockNode? Node, BlockKind? NewKind, bool FromPalette);
    }
}
