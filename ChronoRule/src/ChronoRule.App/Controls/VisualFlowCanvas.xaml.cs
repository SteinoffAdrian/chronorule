using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ChronoRule.App.ViewModels;
using ChronoRule.Core.Models;
using DragDropEffects = System.Windows.DragDropEffects;
using DragEventArgs = System.Windows.DragEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Point = System.Windows.Point;
using UserControl = System.Windows.Controls.UserControl;

namespace ChronoRule.App.Controls;

public partial class VisualFlowCanvas : UserControl
{
    private const string PaletteDragFormat = "ChronoRule_FlowPaletteBlock";
    private const string NodeReparentFormat = "ChronoRule_FlowNode";

    private Point _paletteStartPoint;
    private FlowPaletteBlock? _pendingPaletteBlock;

    private bool _isPanning;
    private Point _panStartPoint;
    private double _panOriginX;
    private double _panOriginY;

    private FlowNodeItem? _draggingNode;
    private Point _nodeDragStartViewport;
    private bool _nodeMovedBeyondThreshold;

    public VisualFlowCanvas()
    {
        InitializeComponent();
    }

    private VisualFlowDesignerViewModel? Vm => DataContext as VisualFlowDesignerViewModel;

    private void CanvasViewport_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        Vm?.UpdateViewportSize(e.NewSize.Width, e.NewSize.Height);
    }

    private void CanvasViewport_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Vm is null) return;
        double factor = e.Delta > 0 ? 0.1 : -0.1;
        Vm.ZoomLevel += factor;
        e.Handled = true;
    }

    private void CanvasViewport_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (Vm is null || _draggingNode is not null) return;
        _isPanning = true;
        _panStartPoint = e.GetPosition(CanvasViewport);
        _panOriginX = Vm.PanX;
        _panOriginY = Vm.PanY;
        CanvasViewport.CaptureMouse();
    }

    private void CanvasViewport_MouseMove(object sender, MouseEventArgs e)
    {
        if (Vm is null) return;

        if (_draggingNode is not null && e.LeftButton == MouseButtonState.Pressed)
        {
            var cur = e.GetPosition(CanvasViewport);
            double dx = (cur.X - _nodeDragStartViewport.X) / Math.Max(0.1, Vm.ZoomLevel);
            double dy = (cur.Y - _nodeDragStartViewport.Y) / Math.Max(0.1, Vm.ZoomLevel);
            if (Math.Abs(dx) > 2 || Math.Abs(dy) > 2)
            {
                _nodeMovedBeyondThreshold = true;
            }
            if (_nodeMovedBeyondThreshold)
            {
                Vm.MoveNode(_draggingNode, dx, dy);
                _nodeDragStartViewport = cur;
            }
            return;
        }

        if (_isPanning && e.LeftButton == MouseButtonState.Pressed)
        {
            var cur = e.GetPosition(CanvasViewport);
            Vm.PanX = _panOriginX + (cur.X - _panStartPoint.X);
            Vm.PanY = _panOriginY + (cur.Y - _panStartPoint.Y);
        }
    }

    private void CanvasViewport_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isPanning)
        {
            _isPanning = false;
            CanvasViewport.ReleaseMouseCapture();
        }
        _draggingNode = null;
        _nodeMovedBeyondThreshold = false;
    }

    private void PaletteItem_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _paletteStartPoint = e.GetPosition(this);
        _pendingPaletteBlock = (sender as FrameworkElement)?.DataContext as FlowPaletteBlock;
    }

    private void PaletteItem_MouseMove(object sender, MouseEventArgs e)
    {
        if (_pendingPaletteBlock is null || e.LeftButton != MouseButtonState.Pressed) return;
        var pos = e.GetPosition(this);
        if (Math.Abs(pos.X - _paletteStartPoint.X) > 6 || Math.Abs(pos.Y - _paletteStartPoint.Y) > 6)
        {
            var block = _pendingPaletteBlock;
            _pendingPaletteBlock = null;
            var data = new System.Windows.DataObject(PaletteDragFormat, block);
            DragDrop.DoDragDrop((DependencyObject)sender, data, DragDropEffects.Copy);
        }
    }

    private void NodeCard_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (Vm is null) return;
        if ((sender as FrameworkElement)?.DataContext is not FlowNodeItem node) return;

        Vm.SelectedNode = node;

        // Hold Shift to reparent via DragDrop; normal drag repositions node interactively on canvas
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0 && node.IsStepNode)
        {
            var data = new System.Windows.DataObject(NodeReparentFormat, node);
            DragDrop.DoDragDrop((DependencyObject)sender, data, DragDropEffects.Move);
            e.Handled = true;
            return;
        }

        _draggingNode = node;
        _nodeDragStartViewport = e.GetPosition(CanvasViewport);
        _nodeMovedBeyondThreshold = false;
        ((UIElement)sender).CaptureMouse();
        e.Handled = true;
    }

    private void NodeCard_MouseMove(object sender, MouseEventArgs e)
    {
        if (Vm is null || _draggingNode is null || e.LeftButton != MouseButtonState.Pressed) return;
        var cur = e.GetPosition(CanvasViewport);
        double dx = (cur.X - _nodeDragStartViewport.X) / Math.Max(0.1, Vm.ZoomLevel);
        double dy = (cur.Y - _nodeDragStartViewport.Y) / Math.Max(0.1, Vm.ZoomLevel);
        if (Math.Abs(dx) > 1.5 || Math.Abs(dy) > 1.5)
        {
            Vm.MoveNode(_draggingNode, dx, dy);
            _nodeDragStartViewport = cur;
        }
        e.Handled = true;
    }

    private void NodeCard_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_draggingNode is not null)
        {
            ((UIElement)sender).ReleaseMouseCapture();
            _draggingNode = null;
            e.Handled = true;
        }
    }

    private void NodeCard_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(PaletteDragFormat) || e.Data.GetDataPresent(NodeReparentFormat))
        {
            e.Effects = e.Data.GetDataPresent(NodeReparentFormat) ? DragDropEffects.Move : DragDropEffects.Copy;
            e.Handled = true;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
    }

    private void NodeCard_Drop(object sender, DragEventArgs e)
    {
        if (Vm is null) return;
        if ((sender as FrameworkElement)?.DataContext is not FlowNodeItem targetNode) return;

        // Dropping on the right half of an IfElse node inserts into Else branch; left half inserts into Then branch.
        string slot = "Auto";
        if (targetNode.Kind == FlowNodeKind.IfElse && sender is FrameworkElement fe)
        {
            var local = e.GetPosition(fe);
            slot = local.X > fe.ActualWidth * 0.5 ? "Else" : "Then";
        }

        if (e.Data.GetDataPresent(PaletteDragFormat) && e.Data.GetData(PaletteDragFormat) is FlowPaletteBlock block)
        {
            Vm.AddBlockToTarget(block.StepType, targetNode, slot);
            e.Handled = true;
        }
        else if (e.Data.GetDataPresent(NodeReparentFormat) && e.Data.GetData(NodeReparentFormat) is FlowNodeItem draggedNode)
        {
            Vm.TryReparentStep(draggedNode, targetNode, slot);
            e.Handled = true;
        }
    }

    private void CanvasViewport_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(PaletteDragFormat) || e.Data.GetDataPresent(NodeReparentFormat))
        {
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        }
    }

    private void CanvasViewport_Drop(object sender, DragEventArgs e)
    {
        if (Vm is null || e.Handled) return;
        if (e.Data.GetDataPresent(PaletteDragFormat) && e.Data.GetData(PaletteDragFormat) is FlowPaletteBlock block)
        {
            Vm.AddBlockToTarget(block.StepType, null, "Root");
            e.Handled = true;
        }
    }

    private void Minimap_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (Vm is null || sender is not FrameworkElement el) return;
        var pt = e.GetPosition(el);
        Vm.CenterViewportOnMinimapPoint(pt.X, pt.Y);
        e.Handled = true;
    }

    private void Minimap_MouseMove(object sender, MouseEventArgs e)
    {
        if (Vm is null || e.LeftButton != MouseButtonState.Pressed || sender is not FrameworkElement el) return;
        var pt = e.GetPosition(el);
        Vm.CenterViewportOnMinimapPoint(pt.X, pt.Y);
        e.Handled = true;
    }
}
