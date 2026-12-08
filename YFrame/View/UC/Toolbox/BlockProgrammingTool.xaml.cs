using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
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
        private BlockProgrammingViewModel? _viewModel;
        private BlockNode? _dragNode;
        private Point _dragStart;
        private bool _dragStarted;
        private bool _paletteDragActive;
        private DateTime _suppressPaletteClickUntil;
        private bool _dropPending;
        private bool _renderPending;
        private bool _renderScheduled;
        private bool _dragOperationActive;

        /// <summary>创建积木键盘宏视图。</summary>
        public BlockProgrammingTool()
        {
            InitializeComponent();
            DataContextChanged += OnDataContextChanged;
            Loaded += (_, _) => RenderCanvas();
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
            if (_dragNode != null || _paletteDragActive || _dropPending)
            {
                _renderPending = true;
                return;
            }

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

                if (_dragNode != null || _paletteDragActive || _dropPending)
                {
                    _renderPending = true;
                    return;
                }

                RenderCanvas();
                _renderPending = false;
            }), DispatcherPriority.Background);
        }

        /// <summary>重绘全部根脚本。</summary>
        private void RenderCanvas()
        {
            if (BlockCanvas == null)
                return;

            // 拖拽期间绝不重建视觉树，避免删除正在被 OLE 拖放使用的源控件
            if (_dragNode != null || _paletteDragActive || _dropPending)
            {
                _renderPending = true;
                return;
            }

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

                _dragNode = node;
                _dragStart = e.GetPosition(this);
                _dragStarted = false;
            };

            header.MouseMove += (s, e) =>
            {
                if (_dragNode != node || e.LeftButton != MouseButtonState.Pressed || _dragStarted ||
                    _dragOperationActive || _dropPending)
                    return;

                Vector delta = e.GetPosition(this) - _dragStart;
                if (Math.Abs(delta.X) < 4 && Math.Abs(delta.Y) < 4)
                    return;

                _dragStarted = true;
                _dragOperationActive = true;
                try
                {
                    DragDrop.DoDragDrop(header, new BlockDragData(node, null, false), DragDropEffects.Move);
                }
                catch (InvalidOperationException ex)
                {
                    YF_Manager_Main.logger?.ErrorInfo("BlockProgrammingTool.Drag", ex.Message);
                }
                finally
                {
                    _dragOperationActive = false;
                    _dragNode = null;
                    _dragStarted = false;
                    if (_renderPending)
                        ScheduleRender();
                }
            };

            header.MouseLeftButtonDown += (s, e) =>
            {
                if (e.ClickCount != 2 || IsInputControl(e.OriginalSource))
                    return;

                e.Handled = true;
                _viewModel?.RemoveNode(node);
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
                Background = new SolidColorBrush(Color.FromArgb(70, 0, 0, 0)),
                Foreground = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromArgb(80, 0, 0, 0)),
                BorderThickness = new Thickness(1)
            };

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
                Background = new SolidColorBrush(Color.FromArgb(70, 0, 0, 0)),
                Foreground = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromArgb(80, 0, 0, 0)),
                BorderThickness = new Thickness(1)
            };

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

        private void Palette_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed || sender is not Button button ||
                _paletteDragActive || _dragOperationActive || _dropPending)
                return;

            if (button.Tag is not string tag ||
                !Enum.TryParse(tag, out BlockKind kind))
                return;

            _paletteDragActive = true;
            _dragOperationActive = true;
            _suppressPaletteClickUntil = DateTime.UtcNow.AddMilliseconds(700);

            try
            {
                DragDrop.DoDragDrop(button, new BlockDragData(null, kind, true), DragDropEffects.Move);
            }
            catch (InvalidOperationException ex)
            {
                YF_Manager_Main.logger?.ErrorInfo("BlockProgrammingTool.Drag", ex.Message);
            }
            finally
            {
                _dragOperationActive = false;
                _paletteDragActive = false;
                _suppressPaletteClickUntil = DateTime.UtcNow.AddMilliseconds(700);
                if (_renderPending)
                    ScheduleRender();
            }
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
                    _renderPending = true;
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
                    _renderPending = true;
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
