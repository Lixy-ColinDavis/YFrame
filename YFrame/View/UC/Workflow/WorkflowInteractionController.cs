using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using YFrame.Model;

namespace YFrame.View.UC.Workflow;

/// <summary>
/// 流程图交互控制器：负责节点拖拽、画布平移、滚轮缩放、端口拉线、
/// 单击/双击判定、键盘删除与视图复位。
/// 控制器只操作画布可视元素与节点坐标，所有业务意图通过事件交给 WorkflowBoard，
/// 由后者转成 ViewModel 调用，从而把输入逻辑与视图代码解耦。
/// </summary>
public sealed class WorkflowInteractionController
{
    /// <summary>节点宽度，取自统一布局参数，用于拖动与命中检测。</summary>
    private const double NodeWidth = WorkflowLayout.NodeWidth;

    /// <summary>节点高度，取自统一布局参数。</summary>
    private const double NodeHeight = WorkflowLayout.NodeHeight;

    /// <summary>单击与双击的判定间隔：280ms 内没有第二次按下即视为单击。</summary>
    private static readonly TimeSpan ClickInterval = TimeSpan.FromMilliseconds(280);

    /// <summary>拖离原点超过该像素距离才视为拖动，避免手抖把单击变成移动。</summary>
    private const double DragThreshold = 3;

    /// <summary>节点拖到视口边缘时保留的安全边距，触发画布自动平移。</summary>
    private const double AutoPanMargin = 36;

    private readonly WorkflowGraphRenderer _renderer;
    private readonly Canvas _boardRoot;
    private readonly FrameworkElement _viewport;
    private readonly Canvas _nodeCanvas;
    private readonly ScaleTransform _scale;
    private readonly TranslateTransform _pan;
    private readonly DispatcherTimer _nodeClickTimer;

    private WorkflowNode? _dragNode;
    private Border? _dragView;
    private bool _dragging;
    private Point _dragStart;
    private double _dragOriginX;
    private double _dragOriginY;

    private bool _panning;
    private Point _panStart;
    private double _panOriginX;
    private double _panOriginY;

    private WorkflowNode? _linkSource;
    private string _linkDirection = "right";

    private WorkflowNode? _hoveredNode;
    private WorkflowNode? _pendingClickNode;

    /// <summary>创建交互控制器并接管画布上的鼠标与键盘输入。</summary>
    /// <param name="renderer">图渲染器，用于命中检测、端口坐标与临时拉线</param>
    /// <param name="boardRoot">画布根元素，用于捕获拉线和平移过程中的鼠标</param>
    /// <param name="viewport">画布视口，用于换算视口坐标、接收空白点击与滚轮缩放</param>
    /// <param name="nodeCanvas">节点画布，用于把鼠标位置换算成世界坐标</param>
    /// <param name="scale">画布缩放变换</param>
    /// <param name="pan">画布平移变换</param>
    public WorkflowInteractionController(
        WorkflowGraphRenderer renderer,
        Canvas boardRoot,
        FrameworkElement viewport,
        Canvas nodeCanvas,
        ScaleTransform scale,
        TranslateTransform pan)
    {
        _renderer = renderer;
        _boardRoot = boardRoot;
        _viewport = viewport;
        _nodeCanvas = nodeCanvas;
        _scale = scale;
        _pan = pan;

        _nodeClickTimer = new DispatcherTimer { Interval = ClickInterval };
        _nodeClickTimer.Tick += NodeClickTimer_Tick;

        // 渲染器抛出的输入事件统一在这里转成交互状态机；重绘后清除待决单击，避免误切换完成状态
        _renderer.GraphRendered += HandleGraphRendered;
        _renderer.NodePointerPressed += HandleNodePointerPressed;
        _renderer.NodePointerMoved += HandleNodePointerMoved;
        _renderer.NodePointerReleased += HandleNodePointerReleased;
        _renderer.NodePointerEntered += HandleNodePointerEntered;
        _renderer.NodePointerLeft += HandleNodePointerLeft;
        _renderer.PortPointerPressed += HandlePortPointerPressed;
        _renderer.EdgeDoubleClicked += HandleEdgeDoubleClicked;

        // 视口层空白点击与滚轮不在 XAML 中声明，由控制器自行挂接，保证输入逻辑集中
        _viewport.MouseLeftButtonDown += Viewport_MouseLeftButtonDown;
        _viewport.PreviewMouseWheel += Viewport_PreviewMouseWheel;
    }

    /// <summary>请求打开节点编辑浮层；参数为被双击的节点。</summary>
    public event Action<WorkflowNode>? NodeEditRequested;

    /// <summary>请求切换节点完成状态；参数为被单击的节点。</summary>
    public event Action<WorkflowNode>? NodeToggleRequested;

    /// <summary>请求删除节点；参数为当前悬停的节点。</summary>
    public event Action<WorkflowNode>? NodeDeleteRequested;

    /// <summary>节点拖动结束且确实发生位移，请求保存并刷新进度。</summary>
    public event Action? NodeMoveCompleted;

    /// <summary>请求删除连线；参数为被双击的连线。</summary>
    public event Action<WorkflowEdge>? EdgeDeleteRequested;

    /// <summary>请求创建连线；参数依次为起点节点、终点节点、起点端口方向、终点端口方向。</summary>
    public event Action<WorkflowNode, WorkflowNode, string, string>? EdgeCreateRequested;

    /// <summary>请求在画布坐标处新增步骤；参数依次为世界坐标 X、Y。</summary>
    public event Action<double, double>? StepAddAtRequested;

    /// <summary>请求关闭编辑浮层（Esc 或外部触发）。</summary>
    public event Action? EditorCloseRequested;

    /// <summary>请求把键盘焦点交给画布，使悬停后 Delete 键生效。</summary>
    public event Action? BoardFocusRequested;

    /// <summary>编辑浮层是否打开；打开期间需要屏蔽画布缩放、平移和键盘删除。</summary>
    public bool IsEditorOpen { get; set; }

    /// <summary>是否处于节点拖动过程（含按下未移动阶段）；重绘据此跳过，避免销毁正在拖动的控件。</summary>
    public bool IsNodeDragActive => _dragNode != null;

    /// <summary>处理画布根元素的鼠标按下：双击空白新增步骤，否则开始平移。</summary>
    /// <param name="e">画布根元素收到的鼠标按键事件</param>
    public void HandleBoardMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left)
            return;

        if (e.ClickCount == 2)
        {
            Point point = e.GetPosition(_nodeCanvas);
            StepAddAtRequested?.Invoke(point.X, point.Y);
            e.Handled = true;
            return;
        }

        // 单击空白进入平移状态，并捕获鼠标，保证拖出画布后仍能收到移动与松开事件
        _panning = true;
        _panStart = e.GetPosition(_viewport);
        _panOriginX = _pan.X;
        _panOriginY = _pan.Y;
        _boardRoot.CaptureMouse();
        e.Handled = true;
    }

    /// <summary>处理画布根元素的鼠标移动：优先更新临时拉线，其次更新画布平移。</summary>
    /// <param name="e">画布根元素收到的鼠标移动事件</param>
    public void HandleBoardMouseMove(MouseEventArgs e)
    {
        if (_linkSource != null)
        {
            // 拉线过程中把临时虚线终点跟随鼠标（世界坐标，避免受缩放/平移影响）
            _renderer.UpdateTempLink(e.GetPosition(_nodeCanvas), _linkDirection);
            return;
        }

        if (_panning)
        {
            Point current = e.GetPosition(_viewport);
            _pan.X = _panOriginX + current.X - _panStart.X;
            _pan.Y = _panOriginY + current.Y - _panStart.Y;
        }
    }

    /// <summary>处理画布根元素的鼠标松开：完成拉线或结束平移。</summary>
    /// <param name="e">画布根元素收到的鼠标按键事件</param>
    public void HandleBoardMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_linkSource != null)
        {
            Point dropPoint = e.GetPosition(_nodeCanvas);
            WorkflowNode? target = _renderer.FindNodeAt(dropPoint);
            if (target != null)
            {
                // 落点所在节点决定终点端口；起点端口沿用按下端口时的方向
                string targetDirection = WorkflowGraphRenderer.NearestDirection(target, dropPoint);
                EdgeCreateRequested?.Invoke(_linkSource, target, _linkDirection, targetDirection);
            }

            _renderer.EndTempLink();
            _linkSource = null;
            _boardRoot.ReleaseMouseCapture();
            return;
        }

        if (_panning)
        {
            _panning = false;
            _boardRoot.ReleaseMouseCapture();
        }
    }

    /// <summary>处理画布键盘输入：Esc 关闭编辑浮层，Delete 删除悬停节点。</summary>
    /// <param name="e">画布收到的键盘事件</param>
    public void HandlePreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && IsEditorOpen)
        {
            EditorCloseRequested?.Invoke();
            e.Handled = true;
            return;
        }

        // 编辑框内的 Delete 必须保留给文本编辑，只有画布获得焦点且存在悬停节点时才删除步骤
        if (e.Key == Key.Delete &&
            !IsEditorOpen &&
            Keyboard.FocusedElement is not TextBox &&
            _hoveredNode != null &&
            NodeDeleteRequested != null)
        {
            WorkflowNode node = _hoveredNode;
            _hoveredNode = null;
            NodeDeleteRequested(node);
            e.Handled = true;
        }
    }

    /// <summary>将当前流程缩放到画布可视区域。</summary>
    public void FitBoard()
    {
        WorkflowDefinition? flow = _renderer.CurrentFlow;
        // 没有流程、流程为空或视口尚未完成布局时，复位成 1:1 且不平移，避免除零和异常缩放
        if (flow == null || flow.Nodes.Count == 0 ||
            _viewport.ActualWidth <= 0 || _viewport.ActualHeight <= 0)
        {
            _scale.ScaleX = _scale.ScaleY = 1;
            _pan.X = _pan.Y = 0;
            return;
        }

        double minX = flow.Nodes.Min(node => node.X);
        double minY = flow.Nodes.Min(node => node.Y);
        double maxX = flow.Nodes.Max(node => node.X + NodeWidth);
        double maxY = flow.Nodes.Max(node => node.Y + NodeHeight);
        double width = Math.Max(1, maxX - minX);
        double height = Math.Max(1, maxY - minY);
        // 预留 100px 视口余量，避免节点贴边；上限 1.15 防止少量节点被放大得过于夸张
        double scale = Math.Clamp(Math.Min(
            (_viewport.ActualWidth - 100) / width,
            (_viewport.ActualHeight - 100) / height), 0.05, 1.15);

        _scale.ScaleX = scale;
        _scale.ScaleY = scale;

        // 内容从可视区域左上角开始显示，不再整体居中，避免新流程/新步骤看起来向右下偏移
        const double viewportMargin = 40;
        _pan.X = viewportMargin - minX * scale;
        _pan.Y = viewportMargin - minY * scale;
    }

    /// <summary>计算工具栏“添加”按钮的新节点落点。</summary>
    /// <returns>当前可视区域左上角向内 36px 对应的节点中心世界坐标</returns>
    public Point GetVisibleTopLeftNodeCenter()
    {
        // 视口左上角转屏幕坐标，再转回 NodeCanvas 世界坐标，保证受缩放/平移影响后依然落点正确
        Point viewportTopLeft = new(36, 36);
        Point worldPoint = _nodeCanvas.PointFromScreen(
            _viewport.PointToScreen(viewportTopLeft));

        return new Point(worldPoint.X + NodeWidth / 2, worldPoint.Y + NodeHeight / 2);
    }

    /// <summary>全量重绘后取消待决的单击切换，防止旧节点状态被误改。</summary>
    private void HandleGraphRendered()
    {
        _nodeClickTimer.Stop();
        _pendingClickNode = null;
    }

    /// <summary>节点按下：双击打开编辑浮层，单击准备拖动或等待单击判定。</summary>
    /// <param name="node">被按下的节点</param>
    /// <param name="border">节点视图，用于捕获鼠标</param>
    /// <param name="e">原始鼠标按键事件</param>
    private void HandleNodePointerPressed(WorkflowNode node, Border border, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            // 双击取消待执行的单击切换，只打开编辑浮层
            _nodeClickTimer.Stop();
            _pendingClickNode = null;
            NodeEditRequested?.Invoke(node);
            e.Handled = true;
            return;
        }

        _nodeClickTimer.Stop();
        _pendingClickNode = null;
        _dragNode = node;
        _dragView = border;
        // 使用视口坐标计算拖动距离，避免自动平移改变 NodeCanvas 坐标后
        // 下一次 MouseMove 把平移量重复计入，造成节点突然飞出几个屏幕
        _dragStart = e.GetPosition(_viewport);
        _dragOriginX = node.X;
        _dragOriginY = node.Y;
        _dragging = false;
        border.CaptureMouse();
        e.Handled = true;
    }

    /// <summary>节点拖动：更新节点坐标并实时重绘连线。</summary>
    /// <param name="node">触发事件的节点</param>
    /// <param name="border">节点视图，随节点坐标一起移动</param>
    /// <param name="e">原始鼠标移动事件</param>
    private void HandleNodePointerMoved(WorkflowNode node, Border border, MouseEventArgs e)
    {
        if (_dragNode == null || !ReferenceEquals(_dragNode, node) ||
            e.LeftButton != MouseButtonState.Pressed)
            return;

        Point current = e.GetPosition(_viewport);
        // 换算是视口像素 -> 画布世界坐标；缩放到 0 时兜底为 0.05，防止除零
        double scale = Math.Max(0.05, _scale.ScaleX);
        double dx = (current.X - _dragStart.X) / scale;
        double dy = (current.Y - _dragStart.Y) / scale;
        if (Math.Abs(dx) + Math.Abs(dy) > DragThreshold)
            _dragging = true;

        if (!_dragging)
            return;

        node.X = _dragOriginX + dx;
        node.Y = _dragOriginY + dy;
        Canvas.SetLeft(border, node.X);
        Canvas.SetTop(border, node.Y);

        // 拖到视口左上边缘时自动平移画布，使节点可以继续向左/上移动，
        // 既保留默认步骤靠左上显示的观感，又不会被画布原点卡住
        Point screenPoint = border.TranslatePoint(new Point(0, 0), _viewport);
        if (screenPoint.X < AutoPanMargin)
            _pan.X += AutoPanMargin - screenPoint.X;
        if (screenPoint.Y < AutoPanMargin)
            _pan.Y += AutoPanMargin - screenPoint.Y;

        _renderer.RefreshEdges();
    }

    /// <summary>节点松开：按是否发生位移决定提交移动还是进入单击判定。</summary>
    /// <param name="node">被松开的节点</param>
    /// <param name="border">节点视图，用于释放鼠标捕获</param>
    /// <param name="e">原始鼠标按键事件</param>
    private void HandleNodePointerReleased(WorkflowNode node, Border border, MouseButtonEventArgs e)
    {
        if (_dragNode == null)
            return;

        Border view = _dragView ?? border;
        view.ReleaseMouseCapture();

        WorkflowNode released = _dragNode;
        bool moved = _dragging;
        _dragNode = null;
        _dragView = null;
        _dragging = false;

        if (moved)
        {
            // 先清空拖动状态再通知，让 ViewModel 的 GraphChanged 能正常触发重新绘制
            NodeMoveCompleted?.Invoke();
        }
        else
        {
            // 没有拖动视为单击：延时执行，避免双击编辑时先切换完成状态
            _pendingClickNode = released;
            _nodeClickTimer.Stop();
            _nodeClickTimer.Start();
        }

        e.Handled = true;
    }

    /// <summary>鼠标进入节点：记录悬停节点并请求画布获取焦点。</summary>
    /// <param name="node">鼠标进入的节点</param>
    private void HandleNodePointerEntered(WorkflowNode node)
    {
        _hoveredNode = node;

        // 编辑浮层打开时焦点应留在输入框里，不能被画布抢走
        if (!IsEditorOpen)
            BoardFocusRequested?.Invoke();
    }

    /// <summary>鼠标离开节点：清除悬停节点（只清除自己，避免误删后来进入的节点）。</summary>
    /// <param name="node">鼠标离开的节点</param>
    private void HandleNodePointerLeft(WorkflowNode node)
    {
        if (ReferenceEquals(_hoveredNode, node))
            _hoveredNode = null;
    }

    /// <summary>端口按下：记录拉线起点并开始绘制临时虚线。</summary>
    /// <param name="node">端口所属节点</param>
    /// <param name="direction">端口方向</param>
    /// <param name="e">原始鼠标按键事件</param>
    private void HandlePortPointerPressed(WorkflowNode node, string direction, MouseButtonEventArgs e)
    {
        _linkSource = node;
        _linkDirection = direction;
        _renderer.BeginTempLink(node, direction);

        // 捕获画布根元素，让鼠标移出节点后仍由 BoardRoot 的移动/松开事件驱动拉线
        _boardRoot.CaptureMouse();
        e.Handled = true;
    }

    /// <summary>连线双击：请求删除该连线。</summary>
    /// <param name="edge">被按下的连线</param>
    /// <param name="e">原始鼠标按键事件</param>
    private void HandleEdgeDoubleClicked(WorkflowEdge edge, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2 || EdgeDeleteRequested == null)
            return;

        EdgeDeleteRequested(edge);
        e.Handled = true;
    }

    /// <summary>单击计时器到期：对记录下来的节点执行完成状态切换。</summary>
    /// <param name="sender">计时器</param>
    /// <param name="e">事件参数</param>
    private void NodeClickTimer_Tick(object? sender, EventArgs e)
    {
        _nodeClickTimer.Stop();
        WorkflowNode? node = _pendingClickNode;
        _pendingClickNode = null;
        if (node == null)
            return;

        NodeToggleRequested?.Invoke(node);
    }

    /// <summary>视口空白点击：当 BoardRoot 已平移出可视区域时仍能继续拖动画布。</summary>
    /// <param name="sender">视口元素</param>
    /// <param name="e">鼠标按键事件</param>
    private void Viewport_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || IsEditorOpen || _panning)
            return;

        _panning = true;
        _panStart = e.GetPosition(_viewport);
        _panOriginX = _pan.X;
        _panOriginY = _pan.Y;
        _boardRoot.CaptureMouse();
        e.Handled = true;
    }

    /// <summary>视口滚轮：以鼠标位置为中心缩放画布。</summary>
    /// <param name="sender">视口元素</param>
    /// <param name="e">滚轮事件</param>
    private void Viewport_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        // 编辑浮层内的 TextBox 需要正常滚动，不能被画布抢走滚轮
        if (IsEditorOpen)
            return;

        ZoomAt(e.GetPosition(_viewport), e.Delta);
        e.Handled = true;
    }

    /// <summary>以鼠标位置为中心缩放画布。</summary>
    /// <param name="mouse">鼠标在视口中的位置</param>
    /// <param name="delta">滚轮增量，正数放大、负数缩小</param>
    private void ZoomAt(Point mouse, int delta)
    {
        double oldScale = _scale.ScaleX;
        double factor = delta > 0 ? 1.1 : 0.9;
        double newScale = Math.Clamp(oldScale * factor, 0.2, 1.8);

        // 保持鼠标下的世界坐标不动：先按比例修正平移量，再应用新的缩放值
        _pan.X = mouse.X - (mouse.X - _pan.X) * newScale / oldScale;
        _pan.Y = mouse.Y - (mouse.Y - _pan.Y) * newScale / oldScale;
        _scale.ScaleX = newScale;
        _scale.ScaleY = newScale;
    }
}
