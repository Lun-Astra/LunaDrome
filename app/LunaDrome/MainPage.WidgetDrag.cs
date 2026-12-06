using LunaDrome.Controls;
using LunaDrome.Core.Models;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace LunaDrome;

// Drag and drop for Home widgets while customizing: press anywhere on a widget's frame (not on
// its buttons), move it, and drop it on another widget - before it when the pointer is in its
// top half (or left half, for a half-width widget beside another), after it otherwise. The frame
// follows the pointer, the target gets an accent bar on the side it will land, and Home scrolls
// when the pointer nears its top or bottom edge. Done with pointer events (not system drag and
// drop) so it works the same with a mouse and a finger on every platform.
// Resizing: each frame has a grip on its left and right edge. Dragging one shows an outline of the
// new width with "Half width" / "Full width" in it; on release the widget snaps to whichever it's
// closest to (below 75% of Home's width = half). Two half widgets next to each other share a row.
public sealed partial class MainPage
{
    private readonly List<(Grid Frame, HomeWidget Widget)> _editFrames = new();
    private Grid? _dragFrame;
    private HomeWidget? _dragWidget;
    private Point _dragStart;
    private bool _dragging;
    private (HomeWidget Widget, bool After)? _dropTarget;
    private Border? _dropMarker;
    private DispatcherTimer? _dragScrollTimer;
    private double _dragScrollStep;

    private void MakeDraggable(Grid frame, HomeWidget widget)
    {
        _editFrames.Add((frame, widget));
        // Keeps a finger's drag from panning Home instead.
        frame.ManipulationMode = ManipulationModes.TranslateX | ManipulationModes.TranslateY;
        Motion.SetHandCursor(frame);
        frame.PointerPressed += (_, e) =>
        {
            if (_dragFrame != null)
                return;
            _dragFrame = frame;
            _dragWidget = widget;
            _dragStart = e.GetCurrentPoint(HomeBoard).Position;
            _dragging = false;
            frame.CapturePointer(e.Pointer);
            e.Handled = true;
        };
        frame.PointerMoved += (_, e) =>
        {
            if (_dragFrame != frame)
                return;
            var point = e.GetCurrentPoint(HomeBoard).Position;
            var dx = point.X - _dragStart.X;
            var dy = point.Y - _dragStart.Y;
            if (!_dragging)
            {
                if (Math.Abs(dx) < 6 && Math.Abs(dy) < 6)
                    return;
                StartWidgetDrag(frame);
            }
            frame.RenderTransform = new TranslateTransform { X = dx, Y = dy };
            UpdateDropTarget(point);
            UpdateDragScroll(e.GetCurrentPoint(HomePage).Position.Y);
            e.Handled = true;
        };
        frame.PointerReleased += (_, e) =>
        {
            if (_dragFrame != frame)
                return;
            frame.ReleasePointerCapture(e.Pointer);
            EndWidgetDrag();
            e.Handled = true;
        };
        // Uno reports the lost capture before PointerReleased when the button goes up, so this is
        // where most drops land; Escape isn't offered, a drop outside any widget leaves it in place.
        frame.PointerCaptureLost += (_, _) =>
        {
            if (_dragFrame == frame)
                EndWidgetDrag();
        };
    }

    private void StartWidgetDrag(Grid frame)
    {
        _dragging = true;
        frame.Opacity = 0.85;
        // A half widget sits in a row Grid: lift the row too, so the frame isn't drawn under the next rows.
        if (frame.Parent is Grid row && row.Parent == HomeBoard)
            Canvas.SetZIndex(row, 10);
        else
            Canvas.SetZIndex(frame, 10);
    }

    private void UpdateDropTarget(Point point)
    {
        _dropTarget = null;
        Grid? targetFrame = null;
        var after = false;
        foreach (var (frame, widget) in _editFrames)
        {
            if (frame == _dragFrame)
                continue;
            var bounds = frame.TransformToVisual(HomeBoard).TransformBounds(new Rect(0, 0, frame.ActualWidth, frame.ActualHeight));
            if (!bounds.Contains(point))
                continue;
            // Beside another half widget, left/right decides; otherwise top/bottom does.
            var sideBySide = widget.Half && !IsCompact && frame.Parent is Grid { ColumnDefinitions.Count: 2 } row && row.Children.Count == 2;
            after = sideBySide ? point.X > bounds.X + bounds.Width / 2 : point.Y > bounds.Y + bounds.Height / 2;
            _dropTarget = (widget, after);
            targetFrame = frame;
            ShowDropMarker(frame, after, sideBySide);
            break;
        }
        if (targetFrame == null)
            HideDropMarker();
    }

    private void ShowDropMarker(Grid frame, bool after, bool sideBySide)
    {
        HideDropMarker();
        _dropMarker = new Border
        {
            Background = Res("AccentBrush"), CornerRadius = new CornerRadius(2), IsHitTestVisible = false,
            Width = sideBySide ? 5 : double.NaN, Height = sideBySide ? double.NaN : 5,
            HorizontalAlignment = sideBySide ? (after ? HorizontalAlignment.Right : HorizontalAlignment.Left) : HorizontalAlignment.Stretch,
            VerticalAlignment = sideBySide ? VerticalAlignment.Stretch : (after ? VerticalAlignment.Bottom : VerticalAlignment.Top),
            Margin = new Thickness(6),
        };
        Grid.SetRowSpan(_dropMarker, 2);
        frame.Children.Add(_dropMarker);
    }

    private void HideDropMarker()
    {
        if (_dropMarker?.Parent is Panel panel)
            panel.Children.Remove(_dropMarker);
        _dropMarker = null;
    }

    // Home scrolls while the pointer is within 60px of its top or bottom edge.
    private void UpdateDragScroll(double y)
    {
        const double edge = 60;
        _dragScrollStep = y < edge ? -(edge - y) / 3 : y > HomePage.ActualHeight - edge ? (y - (HomePage.ActualHeight - edge)) / 3 : 0;
        if (_dragScrollStep == 0)
        {
            _dragScrollTimer?.Stop();
            return;
        }
        if (_dragScrollTimer == null)
        {
            _dragScrollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            _dragScrollTimer.Tick += (_, _) =>
            {
                if (_dragScrollStep == 0 || _dragFrame == null)
                {
                    _dragScrollTimer.Stop();
                    return;
                }
                var before = HomePage.VerticalOffset;
                HomePage.ChangeView(null, Math.Clamp(before + _dragScrollStep, 0, HomePage.ScrollableHeight), null, true);
                // The board moved under a still pointer: keep the frame under it (the next
                // PointerMoved measures in board coordinates, so it already includes the scroll).
                if (_dragFrame.RenderTransform is TranslateTransform move)
                    move.Y += HomePage.VerticalOffset - before;
            };
        }
        _dragScrollTimer.Start();
    }

    private void EndWidgetDrag()
    {
        var frame = _dragFrame;
        var widget = _dragWidget;
        var target = _dropTarget;
        var dragged = _dragging;
        _dragFrame = null;
        _dragWidget = null;
        _dropTarget = null;
        _dragging = false;
        _dragScrollTimer?.Stop();
        HideDropMarker();
        if (frame == null || widget == null || !dragged)
            return;

        frame.RenderTransform = null;
        frame.Opacity = 1;
        if (target is not { } t || t.Widget == widget)
            return;
        var board = HomeBoardModel;
        if (!board.Contains(t.Widget))
            return;
        board.Remove(widget);
        var index = board.IndexOf(t.Widget);
        board.Insert(t.After ? index + 1 : index, widget);
        SaveBoard();
    }

    // ---- Resizing ----

    private bool _resizing;
    private double _resizeStartX, _resizeStartWidth;
    private Microsoft.UI.Xaml.Controls.Primitives.Popup? _resizeGhost;

    /// <param name="side">-1 = the left edge (dragging left grows), 1 = the right edge.</param>
    private FrameworkElement ResizeHandle(Grid frame, HomeWidget widget, int side)
    {
        var grip = new Border
        {
            Width = 6, Height = 44, CornerRadius = new CornerRadius(3), Background = Res("AccentBrush"),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        var handle = new Border
        {
            Width = 18, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), Child = grip,
            HorizontalAlignment = side < 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right,
            Margin = new Thickness(side < 0 ? -9 : 0, 0, side < 0 ? 0 : -9, 0),
        };
        Grid.SetRowSpan(handle, 2);
        ToolTipService.SetToolTip(handle, "Drag to resize (snaps to half or full width)");
        Motion.SetCursor(handle, Microsoft.UI.Input.InputSystemCursorShape.SizeWestEast);
        handle.ManipulationMode = ManipulationModes.TranslateX | ManipulationModes.TranslateY;

        handle.PointerPressed += (_, e) =>
        {
            if (_dragFrame != null || _resizing)
                return;
            _resizing = true;
            _resizeStartX = e.GetCurrentPoint(HomeBoard).Position.X;
            _resizeStartWidth = frame.ActualWidth;
            handle.CapturePointer(e.Pointer);
            ShowResizeGhost(frame, side, _resizeStartWidth);
            e.Handled = true;   // not a move of the whole widget
        };
        handle.PointerMoved += (_, e) =>
        {
            if (!_resizing)
                return;
            var dx = e.GetCurrentPoint(HomeBoard).Position.X - _resizeStartX;
            ShowResizeGhost(frame, side, _resizeStartWidth + side * dx);
            e.Handled = true;
        };
        void Finish()
        {
            if (!_resizing)
                return;
            _resizing = false;
            var width = _resizeGhost?.Child is FrameworkElement ghost ? ghost.Width : _resizeStartWidth;
            HideResizeGhost();
            var half = width < FullWidgetWidth * 0.75;
            if (half != widget.Half)
            {
                widget.Half = half;
                SaveBoard();
            }
        }
        handle.PointerReleased += (_, e) =>
        {
            handle.ReleasePointerCapture(e.Pointer);
            Finish();
            e.Handled = true;
        };
        handle.PointerCaptureLost += (_, _) => Finish();
        return handle;
    }

    // A frame's width at full width (its 16px right margin is the gap to the scrollbar).
    private double FullWidgetWidth => Math.Max(1, HomeBoard.ActualWidth - 16);

    // The outline floats in a popup so it isn't clipped by a half-width column.
    private void ShowResizeGhost(Grid frame, int side, double width)
    {
        var full = FullWidgetWidth;
        width = Math.Clamp(width, full * 0.3, full);
        var origin = frame.TransformToVisual(null).TransformPoint(new Point(0, 0));
        // Left edge dragged: the right edge stays put.
        var left = side < 0 ? origin.X + frame.ActualWidth - width : origin.X;
        var boardLeft = HomeBoard.TransformToVisual(null).TransformPoint(new Point(0, 0)).X;
        left = Math.Max(boardLeft, left);
        var half = width < full * 0.75;

        if (_resizeGhost == null)
        {
            var label = new TextBlock
            {
                FontSize = 15, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = Res("OnAccentBrush"),
            };
            var chip = new Border
            {
                Background = Res("AccentBrush"), CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 6, 14, 6),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = label,
            };
            _resizeGhost = new Microsoft.UI.Xaml.Controls.Primitives.Popup
            {
                XamlRoot = XamlRoot, IsHitTestVisible = false,
                Child = new Border
                {
                    CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(2), BorderBrush = Res("AccentBrush"),
                    Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0x33, 0x80, 0x80, 0x80)), Child = chip, IsHitTestVisible = false,
                },
            };
            _resizeGhost.IsOpen = true;
        }
        var ghost = (Border)_resizeGhost.Child;
        ghost.Width = width;
        ghost.Height = frame.ActualHeight;
        ((TextBlock)((Border)ghost.Child).Child).Text = half ? "Half width" : "Full width";
        _resizeGhost.HorizontalOffset = left;
        _resizeGhost.VerticalOffset = origin.Y;
    }

    private void HideResizeGhost()
    {
        if (_resizeGhost != null)
            _resizeGhost.IsOpen = false;
        _resizeGhost = null;
    }
}
