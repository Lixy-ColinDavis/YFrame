using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using YFrame.Model;
using YFrame.View.UC.Workflow;
using YFrame.ViewModel;

namespace YFrame.View.UC;

/// <summary>
/// 工作任务流程画布：只保留控件生命周期、数据上下文切换、事件转发与节点编辑浮层。
/// 绘制职责交给 <see cref="WorkflowGraphRenderer"/>，输入交互交给 <see cref="WorkflowInteractionController"/>，
/// 二者通过事件把意图回传到这里，再由这里调用 ViewModel，避免视图代码继续膨胀。
/// </summary>
public partial class WorkflowBoard : UserControl
{
    private readonly WorkflowGraphRenderer _renderer;
    private readonly WorkflowInteractionController _interaction;
    private WorkflowBoardViewModel? _viewModel;
    private WorkflowNode? _editingNode;

    /// <summary>初始化流程画布并装配渲染器与交互控制器。</summary>
    public WorkflowBoard()
    {
        InitializeComponent();

        _renderer = new WorkflowGraphRenderer(this, NodeCanvas, EdgeCanvas, EmptyTip);
        _interaction = new WorkflowInteractionController(
            _renderer, BoardRoot, BoardViewport, NodeCanvas, BoardScale, BoardPan);

        // 控制器只抛出交互意图，这里统一翻译成 ViewModel 调用，保证 View/VM 边界清晰
        _interaction.NodeEditRequested += OpenNodeEditor;
        _interaction.NodeToggleRequested += ToggleNodeDone;
        _interaction.NodeDeleteRequested += node => _viewModel?.DeleteNode(node);
        _interaction.NodeMoveCompleted += () => _viewModel?.NotifyNodeMoved();
        _interaction.EdgeDeleteRequested += edge => _viewModel?.DeleteEdge(edge);
        _interaction.EdgeCreateRequested += (from, to, fromDir, toDir) =>
            _viewModel?.AddEdge(from, to, fromDir, toDir);
        _interaction.StepAddAtRequested += (x, y) => _viewModel?.AddStepAt(x, y);
        _interaction.EditorCloseRequested += CloseNodeEditor;
        _interaction.BoardFocusRequested += () => Focus();

        DataContextChanged += WorkflowBoard_DataContextChanged;
        Loaded += WorkflowBoard_Loaded;
    }

    /// <summary>控件加载完成后按当前数据绘制并适配视图。</summary>
    /// <param name="sender">控件本身</param>
    /// <param name="e">加载事件参数</param>
    private void WorkflowBoard_Loaded(object sender, RoutedEventArgs e)
    {
        RenderGraph();
        _interaction.FitBoard();
    }

    /// <summary>数据上下文切换时重新订阅新的 ViewModel。</summary>
    /// <param name="sender">控件本身</param>
    /// <param name="e">数据上下文变更事件参数</param>
    private void WorkflowBoard_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_viewModel != null)
        {
            _viewModel.GraphChanged -= ViewModel_GraphChanged;
            _viewModel.FitRequested -= ViewModel_FitRequested;
            _viewModel.NodeEditRequested -= ViewModel_NodeEditRequested;
        }

        _viewModel = e.NewValue as WorkflowBoardViewModel;
        if (_viewModel == null)
            return;

        _viewModel.GraphChanged += ViewModel_GraphChanged;
        _viewModel.FitRequested += ViewModel_FitRequested;
        _viewModel.NodeEditRequested += ViewModel_NodeEditRequested;
        RenderGraph();
        _interaction.FitBoard();
    }

    /// <summary>图变化时重绘；拖动期间由控制器直接刷新，避免销毁正在拖动的控件。</summary>
    private void ViewModel_GraphChanged()
    {
        if (_interaction.IsNodeDragActive)
            return;

        RenderGraph();
    }

    /// <summary>请求适配视图。</summary>
    private void ViewModel_FitRequested() => _interaction.FitBoard();

    /// <summary>新增步骤后打开编辑浮层。</summary>
    /// <param name="node">需要编辑的节点</param>
    private void ViewModel_NodeEditRequested(WorkflowNode node) => OpenNodeEditor(node);

    /// <summary>按当前 ViewModel 重绘画布，并在没有选中流程时关闭编辑浮层。</summary>
    private void RenderGraph()
    {
        _renderer.RenderGraph(_viewModel?.SelectedFlow);

        // 流程被删除或切换为空时浮层必须关闭，避免残留上一次的编辑状态
        if (_viewModel?.SelectedFlow == null)
            CloseNodeEditor();
    }

    /// <summary>切换节点完成状态并通知 ViewModel 刷新进度与保存。</summary>
    /// <param name="node">被单击的节点</param>
    private void ToggleNodeDone(WorkflowNode node)
    {
        node.Done = !node.Done;
        _viewModel?.NotifyNodeEdited();
    }

    /// <summary>打开节点编辑浮层并填充当前节点数据。</summary>
    /// <param name="node">待编辑节点</param>
    private void OpenNodeEditor(WorkflowNode node)
    {
        _editingNode = node;
        NodeTitleBox.Text = node.Text;
        NodeOrderBox.Text = node.Order.ToString();
        NodeNoteBox.Text = node.Note;
        NodeDoneBox.IsChecked = node.Done;
        EditorOverlay.Visibility = Visibility.Visible;
        // 告知控制器浮层已打开：期间屏蔽滚轮缩放、平移和键盘删除
        _interaction.IsEditorOpen = true;
        NodeTitleBox.Focus();
        NodeTitleBox.SelectAll();
    }

    /// <summary>关闭编辑浮层并清除编辑中的节点。</summary>
    private void CloseNodeEditor()
    {
        _editingNode = null;
        EditorOverlay.Visibility = Visibility.Collapsed;
        _interaction.IsEditorOpen = false;
    }

    /// <summary>保存节点编辑内容。</summary>
    /// <param name="sender">保存按钮</param>
    /// <param name="e">路由事件参数</param>
    private void SaveNodeButton_Click(object sender, RoutedEventArgs e)
    {
        if (_editingNode == null)
            return;

        _editingNode.Text = string.IsNullOrWhiteSpace(NodeTitleBox.Text)
            ? "未命名步骤"
            : NodeTitleBox.Text.Trim();
        _editingNode.Note = NodeNoteBox.Text.Trim();
        _editingNode.Done = NodeDoneBox.IsChecked == true;

        // 序号只在为正整数且确实变化时才提交，交给 ViewModel 处理占用交换逻辑
        if (int.TryParse(NodeOrderBox.Text, out int order) && order > 0 &&
            order != _editingNode.Order)
        {
            _viewModel?.SetNodeOrder(_editingNode, order);
        }

        CloseNodeEditor();
        _viewModel?.NotifyNodeEdited();
        RenderGraph();
    }

    /// <summary>取消节点编辑。</summary>
    /// <param name="sender">取消按钮</param>
    /// <param name="e">路由事件参数</param>
    private void CancelNodeButton_Click(object sender, RoutedEventArgs e) => CloseNodeEditor();

    /// <summary>删除当前编辑节点。</summary>
    /// <param name="sender">删除按钮</param>
    /// <param name="e">路由事件参数</param>
    private void DeleteNodeButton_Click(object sender, RoutedEventArgs e)
    {
        if (_editingNode == null || _viewModel == null)
            return;

        WorkflowNode node = _editingNode;
        CloseNodeEditor();
        _viewModel.DeleteNode(node);
        RenderGraph();
    }

    /// <summary>画布键盘事件转发：Esc 关闭浮层、Delete 删除悬停节点由控制器处理。</summary>
    /// <param name="sender">控件本身</param>
    /// <param name="e">键盘事件参数</param>
    private void WorkflowBoard_PreviewKeyDown(object sender, KeyEventArgs e)
        => _interaction.HandlePreviewKeyDown(e);

    /// <summary>画布鼠标按下转发：双击空白新增步骤，单击空白开始平移。</summary>
    /// <param name="sender">画布根元素</param>
    /// <param name="e">鼠标按键事件</param>
    private void BoardRoot_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        => _interaction.HandleBoardMouseLeftButtonDown(e);

    /// <summary>画布鼠标移动转发：更新临时拉线或画布平移。</summary>
    /// <param name="sender">画布根元素</param>
    /// <param name="e">鼠标移动事件</param>
    private void BoardRoot_MouseMove(object sender, MouseEventArgs e)
        => _interaction.HandleBoardMouseMove(e);

    /// <summary>画布鼠标松开转发：完成拉线或结束平移。</summary>
    /// <param name="sender">画布根元素</param>
    /// <param name="e">鼠标按键事件</param>
    private void BoardRoot_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        => _interaction.HandleBoardMouseLeftButtonUp(e);

    /// <summary>工具栏添加步骤：已有步骤时交给 ViewModel 排到最右侧，否则按可视区域左上角定位。</summary>
    /// <param name="sender">添加按钮</param>
    /// <param name="e">路由事件参数</param>
    private void AddStepButton_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel == null)
            return;

        // 连续添加时放在最右侧步骤右边，避免全部叠在视口左上角
        if (_viewModel.SelectedFlow is { Nodes.Count: > 0 })
        {
            _viewModel.AddStep();
            return;
        }

        Point center = _interaction.GetVisibleTopLeftNodeCenter();
        _viewModel.AddStepAt(center.X, center.Y);
    }

    /// <summary>工具栏复位视图。</summary>
    /// <param name="sender">复位按钮</param>
    /// <param name="e">路由事件参数</param>
    private void FitButton_Click(object sender, RoutedEventArgs e) => _interaction.FitBoard();
}
