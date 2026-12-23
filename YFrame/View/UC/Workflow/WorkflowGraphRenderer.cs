using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using YFrame.Model;

namespace YFrame.View.UC.Workflow;

/// <summary>
/// 流程图画布渲染器：把 <see cref="WorkflowDefinition"/> 绘制成节点视图与贝塞尔连线，
/// 并维护节点视图字典、端口圆点以及拉线过程中的临时连线。
/// 渲染器只负责“绘制”和“把鼠标输入以事件抛出”，不引用 WorkflowBoard 的私有逻辑，
/// 也不直接调用 ViewModel，因此可以脱离具体控件单独实例化与验证。
/// </summary>
public sealed class WorkflowGraphRenderer
{
    /// <summary>节点宽度，统一取自 WorkflowLayout，避免绘制尺寸与命中检测尺寸不一致。</summary>
    private const double NodeWidth = WorkflowLayout.NodeWidth;

    /// <summary>节点高度，统一取自 WorkflowLayout。</summary>
    private const double NodeHeight = WorkflowLayout.NodeHeight;

    /// <summary>节点 Id 的比较器；使用序数比较，避免区域性比较带来的额外开销与差异。</summary>
    private static readonly StringComparer IdComparer = StringComparer.Ordinal;

    private readonly FrameworkElement _resourceHost;
    private readonly Canvas _nodeCanvas;
    private readonly Canvas _edgeCanvas;
    private readonly TextBlock _emptyTip;
    private readonly Dictionary<string, Border> _nodeViews = new(IdComparer);

    private Path? _tempLinkPath;
    private WorkflowNode? _tempLinkSource;

    /// <summary>创建流程图渲染器。</summary>
    /// <param name="resourceHost">资源宿主（通常是 WorkflowBoard），用于 TryFindResource 查找主题画刷</param>
    /// <param name="nodeCanvas">节点层画布，节点视图绘制到该层</param>
    /// <param name="edgeCanvas">连线层画布，连线与临时拉线绘制到该层</param>
    /// <param name="emptyTip">空流程提示文本，由渲染器按节点数量切换可见性</param>
    public WorkflowGraphRenderer(
        FrameworkElement resourceHost,
        Canvas nodeCanvas,
        Canvas edgeCanvas,
        TextBlock emptyTip)
    {
        _resourceHost = resourceHost;
        _nodeCanvas = nodeCanvas;
        _edgeCanvas = edgeCanvas;
        _emptyTip = emptyTip;
    }

    /// <summary>当前渲染的流程；为空表示画布上没有可绘制的流程。</summary>
    public WorkflowDefinition? CurrentFlow { get; private set; }

    /// <summary>节点 Id 到节点视图的字典，供交互控制器做命中检测或局部更新。</summary>
    public IReadOnlyDictionary<string, Border> NodeViews => _nodeViews;

    /// <summary>节点被鼠标按下；参数依次为节点、节点视图、原始鼠标事件。</summary>
    public event Action<WorkflowNode, Border, MouseButtonEventArgs>? NodePointerPressed;

    /// <summary>节点上发生鼠标移动；参数依次为节点、节点视图、原始鼠标事件。</summary>
    public event Action<WorkflowNode, Border, MouseEventArgs>? NodePointerMoved;

    /// <summary>节点上松开鼠标左键；参数依次为节点、节点视图、原始鼠标事件。</summary>
    public event Action<WorkflowNode, Border, MouseButtonEventArgs>? NodePointerReleased;

    /// <summary>鼠标进入节点，主要用于交互控制器记录悬停节点（Delete 删除依赖该状态）。</summary>
    public event Action<WorkflowNode>? NodePointerEntered;

    /// <summary>鼠标离开节点，用于清除悬停状态。</summary>
    public event Action<WorkflowNode>? NodePointerLeft;

    /// <summary>端口被按下；参数依次为端口所属节点、端口方向、原始鼠标事件。</summary>
    public event Action<WorkflowNode, string, MouseButtonEventArgs>? PortPointerPressed;

    /// <summary>连线被鼠标按下；参数依次为连线、原始鼠标事件，由控制器判断是否双击删除。</summary>
    public event Action<WorkflowEdge, MouseButtonEventArgs>? EdgeDoubleClicked;

    /// <summary>一次全量重绘结束；交互控制器借此清除待决的单击计时器。</summary>
    public event Action? GraphRendered;

    /// <summary>重绘全部节点与连线。</summary>
    /// <param name="flow">要绘制的流程；传入 null 时清空画布并显示空提示</param>
    public void RenderGraph(WorkflowDefinition? flow)
    {
        CurrentFlow = flow;

        // 全量重绘：旧的可视元素和临时拉线引用都会失效，先统一清理，避免残留
        _nodeCanvas.Children.Clear();
        _edgeCanvas.Children.Clear();
        _nodeViews.Clear();
        _tempLinkPath = null;
        _tempLinkSource = null;

        if (flow == null)
        {
            _emptyTip.Visibility = Visibility.Visible;
            GraphRendered?.Invoke();
            return;
        }

        _emptyTip.Visibility = flow.Nodes.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        // 先画连线再画节点：两层画布叠加后节点始终盖住连线，视觉层次与原来一致
        foreach (WorkflowEdge edge in flow.Edges)
            DrawEdge(flow, edge);

        foreach (WorkflowNode node in flow.Nodes)
            DrawNode(node);

        GraphRendered?.Invoke();
    }

    /// <summary>重新计算当前流程的全部连线，节点拖动过程中实时调用。</summary>
    public void RefreshEdges()
    {
        _edgeCanvas.Children.Clear();
        // 连线层已清空，临时连线对象不能继续引用，否则后续移除会变成无操作
        _tempLinkPath = null;

        WorkflowDefinition? flow = CurrentFlow;
        if (flow == null)
            return;

        foreach (WorkflowEdge edge in flow.Edges)
            DrawEdge(flow, edge);
    }

    /// <summary>按画布坐标查找最上层命中的节点。</summary>
    /// <param name="point">NodeCanvas 坐标系中的点</param>
    /// <returns>命中的节点；没有命中时返回 null</returns>
    public WorkflowNode? FindNodeAt(Point point)
    {
        // 从后往前找，保证与视觉上的叠放顺序一致（后添加的节点在上层）
        return CurrentFlow?.Nodes.LastOrDefault(node =>
            point.X >= node.X && point.X <= node.X + NodeWidth &&
            point.Y >= node.Y && point.Y <= node.Y + NodeHeight);
    }

    /// <summary>开始绘制从端口拖出的临时虚线。</summary>
    /// <param name="node">拉线起点节点</param>
    /// <param name="direction">起点端口方向（top/bottom/left/right）</param>
    public void BeginTempLink(WorkflowNode node, string direction)
    {
        _tempLinkSource = node;
        Point start = GetPortPoint(node, direction);
        _tempLinkPath = CreateBezierPath(start, start, direction, direction,
            FindBrush("AccentBrush", Brushes.Cyan), 2);
        _tempLinkPath.StrokeDashArray = new DoubleCollection { 5, 5 };
        _edgeCanvas.Children.Add(_tempLinkPath);
    }

    /// <summary>把临时虚线的终点更新到鼠标位置。</summary>
    /// <param name="end">鼠标在 NodeCanvas 坐标系中的位置</param>
    /// <param name="fromDirection">起点端口方向，用于计算起点锚点与控制点</param>
    public void UpdateTempLink(Point end, string fromDirection)
    {
        if (_tempLinkSource == null)
            return;

        Point start = GetPortPoint(_tempLinkSource, fromDirection);
        if (_tempLinkPath != null)
            _edgeCanvas.Children.Remove(_tempLinkPath);

        // 终点方向固定按 left 计算，让虚线从鼠标位置向左回弯，手感与原来一致
        _tempLinkPath = CreateBezierPath(start, end, fromDirection, "left",
            FindBrush("AccentBrush", Brushes.Cyan), 2);
        _tempLinkPath.StrokeDashArray = new DoubleCollection { 5, 5 };
        // 临时线不能参与命中检测，否则会挡住下面节点/连线的鼠标事件
        _tempLinkPath.IsHitTestVisible = false;
        _edgeCanvas.Children.Add(_tempLinkPath);
    }

    /// <summary>结束拉线并移除临时虚线。</summary>
    public void EndTempLink()
    {
        if (_tempLinkPath != null)
            _edgeCanvas.Children.Remove(_tempLinkPath);

        _tempLinkPath = null;
        _tempLinkSource = null;
    }

    /// <summary>根据节点与端口方向计算连接点坐标。</summary>
    /// <param name="node">目标节点</param>
    /// <param name="direction">端口方向（top/bottom/left/right）</param>
    /// <returns>NodeCanvas 坐标系中的端口中心点</returns>
    public static Point GetPortPoint(WorkflowNode node, string direction) => direction switch
    {
        "top" => new Point(node.X + NodeWidth / 2, node.Y),
        "bottom" => new Point(node.X + NodeWidth / 2, node.Y + NodeHeight),
        "left" => new Point(node.X, node.Y + NodeHeight / 2),
        _ => new Point(node.X + NodeWidth, node.Y + NodeHeight / 2)
    };

    /// <summary>按落点选择节点最近的端口方向。</summary>
    /// <param name="node">目标节点</param>
    /// <param name="point">落点坐标</param>
    /// <returns>最近的方向：right/left/bottom/top</returns>
    public static string NearestDirection(WorkflowNode node, Point point)
    {
        double centerX = node.X + NodeWidth / 2;
        double centerY = node.Y + NodeHeight / 2;
        double dx = point.X - centerX;
        double dy = point.Y - centerY;

        // 水平位移更大时取左右端口，否则取上下端口，保证连线从视觉上最近的一侧接入
        if (Math.Abs(dx) >= Math.Abs(dy))
            return dx >= 0 ? "right" : "left";
        return dy >= 0 ? "bottom" : "top";
    }

    /// <summary>从资源字典查找画刷，找不到时使用回退画刷。</summary>
    /// <param name="key">主题资源键</param>
    /// <param name="fallback">资源缺失时的回退画刷</param>
    /// <returns>找到的主题画刷或回退画刷</returns>
    public Brush FindBrush(string key, Brush fallback)
        => _resourceHost.TryFindResource(key) as Brush ?? fallback;

    /// <summary>绘制单个节点视图及其四个连接端口。</summary>
    /// <param name="node">要绘制的节点</param>
    private void DrawNode(WorkflowNode node)
    {
        bool done = node.Done;
        var border = new Border
        {
            Width = NodeWidth,
            Height = NodeHeight,
            CornerRadius = new CornerRadius(10),
            // 已完成节点使用常规面板底色并降低边框强调程度，未完成节点使用强调色边框提示待办
            Background = done
                ? FindBrush("PanelBrush", Brushes.Transparent)
                : FindBrush("PanelAltBrush", Brushes.Transparent),
            BorderBrush = done
                ? FindBrush("BorderBrush", Brushes.Gray)
                : FindBrush("AccentBrush", Brushes.Cyan),
            BorderThickness = new Thickness(done ? 1 : 1.6),
            Tag = node,
            Cursor = Cursors.Hand,
            ToolTip = "单击切换完成状态，双击编辑步骤"
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });

        // 左侧序号圆点：完成时变灰，未完成时使用强调色
        var numberBorder = new Border
        {
            Width = 28,
            Height = 28,
            CornerRadius = new CornerRadius(14),
            Background = done
                ? FindBrush("PanelAltBrush", Brushes.Transparent)
                : FindBrush("AccentSoftBrush", Brushes.Transparent),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        numberBorder.Child = new TextBlock
        {
            Text = node.Order > 0 ? node.Order.ToString() : "?",
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = done
                ? FindBrush("SubtleTextBrush", Brushes.Gray)
                : FindBrush("AccentBrush", Brushes.Cyan),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(numberBorder, 0);
        grid.Children.Add(numberBorder);

        var textPanel = new StackPanel
        {
            Margin = new Thickness(0, 8, 4, 8),
            VerticalAlignment = VerticalAlignment.Center
        };
        textPanel.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(node.Text) ? "未命名步骤" : node.Text,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = done
                ? FindBrush("SubtleTextBrush", Brushes.Gray)
                : FindBrush("TextBrush", Brushes.White),
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        // 节点高度固定，备注只展示第一行，避免多行备注把步骤标题挤出可见区域；
        // 完整备注仍在双击编辑的弹层中保留和编辑。
        string firstNoteLine = GetFirstVisibleLine(node.Note);
        textPanel.Children.Add(new TextBlock
        {
            Text = firstNoteLine,
            FontSize = 10,
            Foreground = FindBrush("SubtleTextBrush", Brushes.Gray),
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 4, 0, 0),
            // 备注为空时不占位，避免节点内容出现无意义的空白行
            Visibility = firstNoteLine.Length == 0 ? Visibility.Collapsed : Visibility.Visible
        });
        Grid.SetColumn(textPanel, 1);
        grid.Children.Add(textPanel);

        // 右侧完成勾：仅完成状态显示，颜色与主框架成功色一致
        var checkBorder = new Border
        {
            Width = 20,
            Height = 20,
            CornerRadius = new CornerRadius(10),
            Background = FindBrush("SuccessBrush", Brushes.Green),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = done ? Visibility.Visible : Visibility.Hidden
        };
        checkBorder.Child = new TextBlock
        {
            Text = "✓",
            FontSize = 11,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(checkBorder, 2);
        grid.Children.Add(checkBorder);

        border.Child = grid;

        // 渲染器不处理拖动细节，只把原始鼠标事件连同节点视图抛给交互控制器
        border.MouseLeftButtonDown += (_, args) => NodePointerPressed?.Invoke(node, border, args);
        border.MouseMove += (_, args) => NodePointerMoved?.Invoke(node, border, args);
        border.MouseLeftButtonUp += (_, args) => NodePointerReleased?.Invoke(node, border, args);

        List<Ellipse> ports = AddPorts(border, node);
        border.MouseEnter += (_, _) =>
        {
            // 连接点只在鼠标悬停步骤时显示，减少画布视觉噪音
            foreach (Ellipse port in ports)
                port.Opacity = 1;

            NodePointerEntered?.Invoke(node);
        };
        border.MouseLeave += (_, _) =>
        {
            foreach (Ellipse port in ports)
                port.Opacity = 0;

            NodePointerLeft?.Invoke(node);
        };

        Canvas.SetLeft(border, node.X);
        Canvas.SetTop(border, node.Y);
        _nodeCanvas.Children.Add(border);
        _nodeViews[node.Id] = border;
    }

    /// <summary>
    /// 提取备注的第一条可见行，避免多行文本在固定高度节点中挤压步骤标题。
    /// </summary>
    /// <param name="text">原始备注文本。</param>
    /// <returns>第一条非空行；没有可见内容时返回空字符串。</returns>
    private static string GetFirstVisibleLine(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        // 同时兼容 Windows 换行、Unix 换行和 Unicode 行分隔符。
        string[] lines = text.Split(
            new[] { "\r\n", "\r", "\n", "\u2028", "\u2029" },
            StringSplitOptions.None);
        foreach (string line in lines)
        {
            if (!string.IsNullOrWhiteSpace(line))
                return line.Trim();
        }

        return string.Empty;
    }

    /// <summary>给节点添加四个连接端口。</summary>
    /// <param name="border">端口要挂载到的节点视图</param>
    /// <param name="node">端口所属节点</param>
    /// <returns>端口圆点列表，供悬停时统一显示/隐藏</returns>
    private List<Ellipse> AddPorts(Border border, WorkflowNode node)
    {
        return new List<Ellipse>
        {
            AddPort(border, node, "top", HorizontalAlignment.Center, VerticalAlignment.Top),
            AddPort(border, node, "bottom", HorizontalAlignment.Center, VerticalAlignment.Bottom),
            AddPort(border, node, "left", HorizontalAlignment.Left, VerticalAlignment.Center),
            AddPort(border, node, "right", HorizontalAlignment.Right, VerticalAlignment.Center)
        };
    }

    /// <summary>添加单个端口圆点。</summary>
    /// <param name="border">端口要挂载到的节点视图</param>
    /// <param name="node">端口所属节点</param>
    /// <param name="direction">端口方向（top/bottom/left/right）</param>
    /// <param name="horizontal">水平对齐方式，决定端口贴靠节点哪一侧</param>
    /// <param name="vertical">垂直对齐方式，决定端口贴靠节点哪一侧</param>
    /// <returns>创建的端口圆点</returns>
    private Ellipse AddPort(Border border, WorkflowNode node, string direction,
        HorizontalAlignment horizontal, VerticalAlignment vertical)
    {
        var port = new Ellipse
        {
            Width = 10,
            Height = 10,
            Fill = FindBrush("WindowBrush", Brushes.Black),
            Stroke = FindBrush("AccentBrush", Brushes.Cyan),
            StrokeThickness = 1.5,
            HorizontalAlignment = horizontal,
            VerticalAlignment = vertical,
            // 负边距让圆点中心正好落在节点外框线上，而不是整颗缩进节点内部
            Margin = new Thickness(-5),
            Opacity = 0,
            Cursor = Cursors.Cross,
            ToolTip = "拖动此端口创建连线"
        };
        port.MouseLeftButtonDown += (_, args) => PortPointerPressed?.Invoke(node, direction, args);
        Panel.SetZIndex(port, 10);

        if (border.Child is Grid grid)
        {
            // 端口跨全部列，中心才能落在节点外框上，而不是第一列边缘
            Grid.SetColumnSpan(port, grid.ColumnDefinitions.Count);
            grid.Children.Add(port);
        }

        return port;
    }

    /// <summary>按连线两端节点的端口方向绘制一条贝塞尔连线。</summary>
    /// <param name="flow">连线所属流程，用于按 Id 查找两端节点</param>
    /// <param name="edge">要绘制的连线</param>
    private void DrawEdge(WorkflowDefinition flow, WorkflowEdge edge)
    {
        WorkflowNode? from = flow.Nodes.FirstOrDefault(node => node.Id == edge.From);
        WorkflowNode? to = flow.Nodes.FirstOrDefault(node => node.Id == edge.To);
        // 端点缺失（例如数据损坏）时直接跳过，避免画出悬空连线
        if (from == null || to == null)
            return;

        Point p1 = GetPortPoint(from, edge.FromDir);
        Point p2 = GetPortPoint(to, edge.ToDir);
        Path path = CreateBezierPath(p1, p2, edge.FromDir, edge.ToDir,
            FindBrush("SubtleTextBrush", Brushes.Gray), 1.7);
        path.Tag = edge;
        path.Cursor = Cursors.Hand;
        path.ToolTip = "双击删除连线";
        path.MouseLeftButtonDown += (_, args) => EdgeDoubleClicked?.Invoke(edge, args);
        _edgeCanvas.Children.Add(path);
    }

    /// <summary>生成三次贝塞尔路径。</summary>
    /// <param name="start">起点坐标</param>
    /// <param name="end">终点坐标</param>
    /// <param name="fromDir">起点端口方向</param>
    /// <param name="toDir">终点端口方向</param>
    /// <param name="brush">线条画刷</param>
    /// <param name="thickness">线宽</param>
    /// <returns>可直接添加到连线画布的 Path</returns>
    private static Path CreateBezierPath(Point start, Point end, string fromDir, string toDir,
        Brush brush, double thickness)
    {
        Vector startVector = DirectionVector(fromDir);
        Vector endVector = DirectionVector(toDir);
        // 控制点距离随两点距离变化，并限制在 40~130 之间：
        // 太短连线会变直，太长则会在节点附近形成夸张的回环
        double distance = Math.Max(40, Math.Min(130, (end - start).Length * 0.45));
        var geometry = new StreamGeometry();
        using (StreamGeometryContext context = geometry.Open())
        {
            context.BeginFigure(start, false, false);
            context.BezierTo(
                start + startVector * distance,
                end + endVector * distance,
                end, true, false);
        }

        return new Path
        {
            Data = geometry,
            Stroke = brush,
            StrokeThickness = thickness,
            IsHitTestVisible = true
        };
    }

    /// <summary>把端口方向换算成单位向量。</summary>
    /// <param name="direction">端口方向（top/bottom/left/right）</param>
    /// <returns>指向节点外侧的单位向量；未知方向按向右处理</returns>
    private static Vector DirectionVector(string direction) => direction switch
    {
        "top" => new Vector(0, -1),
        "bottom" => new Vector(0, 1),
        "left" => new Vector(-1, 0),
        _ => new Vector(1, 0)
    };
}
