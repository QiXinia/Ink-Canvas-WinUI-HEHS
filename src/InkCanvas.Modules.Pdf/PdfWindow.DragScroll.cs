using System.Numerics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace InkCanvas.Modules.Pdf;

public sealed partial class PdfWindow
{
    private enum DragScrollTool { RegionImport, InkSelection, Spacing }

    private sealed class DragScrollSession(DragScrollTool tool, uint pointerId, int page, Point start, bool touch)
    {
        public DragScrollTool Tool { get; } = tool;
        public uint PointerId { get; } = pointerId;
        public int Page { get; } = page;
        public Point Start { get; } = start;
        public bool Touch { get; } = touch;
        public Point Position { get; set; } = start;
        public bool HasDragged { get; set; }
        public int Edge { get; set; }
        public bool EdgeReady { get; set; }
        public Vector2 WheelDelta { get; set; }
    }

    private DragScrollSession _dragScroll;
    private DispatcherQueueTimer _dragEdgeTimer;
    private bool _dragScrollFrameSubscribed, _applyingDragScroll, _dragScrollMoving;
    private double _lastDragScrollFrame;

    private void ConfigureDragScroll()
    {
        _dragEdgeTimer = DispatcherQueue.CreateTimer();
        _dragEdgeTimer.IsRepeating = false;
        _dragEdgeTimer.Tick += (_, _) =>
        {
            if (_dragScroll is not { Edge: not 0 } drag || !CanScrollDrag(drag)) return;
            drag.EdgeReady = true;
            RequestDragScrollFrame();
        };
    }

    private void BeginDragScroll(DragScrollTool tool, PointerPoint point, int page)
        => _dragScroll = new(tool, point.PointerId, page, point.Position, point.PointerDeviceType == PointerDeviceType.Touch);

    private bool CanScrollDrag(DragScrollSession drag) => drag.Tool switch
    {
        DragScrollTool.RegionImport => _regionDrag?.PointerId == drag.PointerId,
        DragScrollTool.Spacing => _spacingTool == SpacingTool.Insert && _spacingDrag?.Pointer == drag.PointerId,
        DragScrollTool.InkSelection => Controller.IsRegionSelectionPointer(drag.PointerId),
        _ => false,
    };

    private void TrackDragScroll(uint pointerId, Point position)
    {
        if (_dragScroll is not { } drag || drag.PointerId != pointerId || drag.Position == position || !CanScrollDrag(drag)) return;
        drag.Position = position;
        if (!drag.HasDragged)
        {
            var movement = new Vector2((float)(position.X - drag.Start.X), (float)(position.Y - drag.Start.Y));
            drag.HasDragged = movement.LengthSquared() >= (drag.Touch ? 64 : 25);
            if (!drag.HasDragged) return;
        }

        int edge = DragScrollEdge(drag);
        if (edge != drag.Edge)
        {
            drag.Edge = edge;
            drag.EdgeReady = false;
            _dragEdgeTimer.Stop();
            if (edge != 0)
            {
                _dragEdgeTimer.Interval = TimeSpan.FromMilliseconds(drag.Touch ? 280 : 120);
                _dragEdgeTimer.Start();
            }
            if (drag.WheelDelta == Vector2.Zero) StopDragScrollFrames();
        }
        else if (drag.EdgeReady) RequestDragScrollFrame();
    }

    private int DragScrollEdge(DragScrollSession drag)
    {
        double band = DragScrollBand(drag);
        return drag.Position.Y >= ViewportSize.Y - band ? 1 : drag.Position.Y <= band ? -1 : 0;
    }

    private double DragScrollBand(DragScrollSession drag) => Math.Min(drag.Touch ? 56 : 40, ViewportSize.Y / 4d);

    private bool ScrollDragWithWheel(Vector2 movement)
    {
        if (_dragScroll is not { } drag || !CanScrollDrag(drag)) return false;
        drag.WheelDelta += movement;
        RequestDragScrollFrame();
        return true;
    }

    private void RequestDragScrollFrame()
    {
        if (_dragScrollFrameSubscribed) return;
        _dragScrollFrameSubscribed = true;
        _lastDragScrollFrame = NavigationTime;
        CompositionTarget.Rendering += DragScrollFrame;
    }

    private void DragScrollFrame(object sender, object args)
    {
        if (_closed || _organizerOpen || !_idleResources.IsActive || _dragScroll is not { } drag || !CanScrollDrag(drag))
        {
            EndDragScroll();
            return;
        }

        double now = NavigationTime;
        float elapsed = (float)Math.Clamp(now - _lastDragScrollFrame, 0, .05);
        _lastDragScrollFrame = now;
        var delta = drag.WheelDelta;
        drag.WheelDelta = Vector2.Zero;
        bool edgeReady = drag.EdgeReady && DragScrollEdge(drag) == drag.Edge;
        if (edgeReady)
        {
            double penetration = drag.Edge > 0 ? ViewportSize.Y - drag.Position.Y : drag.Position.Y;
            float strength = (float)Math.Clamp(1 - penetration / DragScrollBand(drag), 0, 1);
            delta.Y -= drag.Edge * (90 + 920 * strength * strength) * elapsed;
        }

        if (delta == Vector2.Zero || !ApplyDragScroll(drag, delta) || !edgeReady) StopDragScrollFrames();
    }

    private bool ApplyDragScroll(DragScrollSession drag, Vector2 delta)
    {
        var document = DocumentView;
        var before = document.Translation;
        var after = ScrollBounds.Clamp(before + delta);
        if (drag.Tool != DragScrollTool.Spacing)
        {
            // Keep a page-local selection on the page where it began.
            var page = _layout[drag.Page];
            var pointer = Vector2.Clamp(new((float)drag.Position.X, (float)drag.Position.Y), Vector2.Zero, ViewportSize);
            var minimum = Vector2.Min(before, pointer - new Vector2(page.Right, page.Bottom) * document.M11);
            var maximum = Vector2.Max(before, pointer - new Vector2(page.Left, page.Top) * document.M11);
            after = Vector2.Clamp(after, minimum, maximum);
        }
        if (after == before) return false;

        _dragScrollMoving = true;
        _applyingDragScroll = true;
        try
        {
            var view = Controller.ViewTransform;
            view.Translation += after - before;
            Controller.ViewTransform = view;
            if (drag.Tool == DragScrollTool.InkSelection)
                Controller.UpdateRegionSelectionAfterScroll(drag.PointerId, new((float)drag.Position.X, (float)drag.Position.Y));
            else
            {
                if (drag.Tool == DragScrollTool.RegionImport) UpdateRegionSelection(_regionDrag, drag.Position);
                else UpdateSpacingDrag(_spacingDrag, drag.Position);
                Controller.NotifyElementsChanged();
            }
        }
        finally { _applyingDragScroll = false; }
        return true;
    }

    private void EndDragScroll(uint? pointerId = null, bool applyWheel = false)
    {
        if (pointerId.HasValue && _dragScroll?.PointerId != pointerId) return;
        _dragEdgeTimer?.Stop();
        if (applyWheel && _dragScroll is { } drag && drag.WheelDelta != Vector2.Zero && CanScrollDrag(drag))
            ApplyDragScroll(drag, drag.WheelDelta);
        _dragScroll = null;
        StopDragScrollFrames();
    }

    private void StopDragScrollFrames()
    {
        if (_dragScrollFrameSubscribed)
        {
            _dragScrollFrameSubscribed = false;
            CompositionTarget.Rendering -= DragScrollFrame;
        }
        if (!_dragScrollMoving) return;
        _dragScrollMoving = false;
        QueueViewportUpdate();
    }
}
