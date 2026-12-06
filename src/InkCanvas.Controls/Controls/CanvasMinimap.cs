using System.Numerics;
using InkCanvas.Core.Localization;
using InkCanvas.Ink;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using InkRect = InkCanvas.Core.Ink.Rect;
using PixelRect = Windows.Foundation.Rect;

namespace InkCanvas.Controls.Controls;

public sealed class CanvasMinimap : ContentControl, IDisposable
{
    private const int MaximumMarks = 480;
    private readonly CanvasControl _map = new() { Width = 184, Height = 118 };
    private InkController _controller;
    private InkRect[] _marks = [];
    private InkRect _contentBounds = InkRect.Empty;
    private bool _dirty = true;
    private Matrix3x2 _mapToWorld;
    private Matrix3x2 _worldToMap;
    private uint? _pointer;

    public CanvasMinimap()
    {
        Content = _map;
        AutomationProperties.SetName(this, Loc.T("controls.minimap.name"));
        _map.Draw += OnDraw;
        PointerPressed += (_, args) =>
        {
            if (_controller?.HasActiveInteraction != false || !CapturePointer(args.Pointer)) return;
            _pointer = args.Pointer.PointerId;
            Navigate(args);
        };
        PointerMoved += (_, args) => { if (_pointer == args.Pointer.PointerId) Navigate(args); };
        PointerReleased += (_, args) =>
        {
            if (_pointer != args.Pointer.PointerId) return;
            Navigate(args);
            ReleasePointerCapture(args.Pointer);
            _pointer = null;
        };
        PointerCaptureLost += (_, _) => _pointer = null;
    }

    public InkController Controller
    {
        set
        {
            if (_controller == value) return;
            if (_controller is not null)
            {
                _controller.Document.Changed -= ContentChanged;
                _controller.ElementsChanged -= ContentChanged;
                _controller.ViewChanged -= ViewChanged;
            }
            _controller = value;
            if (value is not null)
            {
                value.Document.Changed += ContentChanged;
                value.ElementsChanged += ContentChanged;
                value.ViewChanged += ViewChanged;
            }
            _pointer = null;
            ContentChanged();
        }
    }

    private void ContentChanged() { _dirty = true; if (_controller is not null) _map.Invalidate(); }
    private void ViewChanged(Matrix3x2 _) => _map.Invalidate();

    private void OnDraw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        if (_controller is null || !Matrix3x2.Invert(_controller.ViewTransform, out var inverse)) return;
        if (_dirty)
        {
            _dirty = false;
            _contentBounds = InkRect.Empty;
            var strokes = _controller.Document.Strokes;
            int stride = Math.Max(1, (strokes.Count + MaximumMarks - 1) / MaximumMarks);
            var marks = new List<InkRect>();
            for (int i = 0; i < strokes.Count; i++)
            {
                var bounds = strokes[i].Bounds;
                _contentBounds = _contentBounds.Union(bounds);
                if (i % stride == 0) marks.Add(bounds);
            }
            if (_controller.GetSelectableElements is { } elements)
                foreach (var element in elements())
                {
                    if (!element.IsPresent) continue;
                    var bounds = element.Bounds;
                    _contentBounds = _contentBounds.Union(bounds);
                    if (marks.Count < MaximumMarks) marks.Add(bounds);
                }
            _marks = marks.ToArray();
        }

        var size = _controller.ViewCenter * 2;
        Span<Vector2> viewport = stackalloc Vector2[]
        {
            Vector2.Transform(Vector2.Zero, inverse), Vector2.Transform(new(size.X, 0), inverse),
            Vector2.Transform(size, inverse), Vector2.Transform(new(0, size.Y), inverse)
        };
        var extent = _contentBounds;
        foreach (var point in viewport)
            extent = extent.Union(new InkRect(point.X - 1, point.Y - 1, point.X + 1, point.Y + 1));
        if (extent.IsEmpty) return;
        float scale = Math.Min(166 / extent.Width, 100 / extent.Height);
        if (!float.IsFinite(scale) || scale <= 0) return;
        if (!_pointer.HasValue)
        {
            _worldToMap = Matrix3x2.CreateScale(scale) * Matrix3x2.CreateTranslation(new Vector2(92, 59) - extent.Center * scale);
            Matrix3x2.Invert(_worldToMap, out _mapToWorld);
        }
        var transform = _worldToMap;

        var session = args.DrawingSession;
        session.FillRoundedRectangle(0, 0, 184, 118, 9, 9, Windows.UI.Color.FromArgb(235, 25, 34, 48));
        foreach (var bounds in _marks)
        {
            if (bounds.IsEmpty) continue;
            var origin = Vector2.Transform(new(bounds.Left, bounds.Top), transform);
            session.FillRectangle(new PixelRect(origin.X, origin.Y, Math.Max(1, bounds.Width * scale), Math.Max(1, bounds.Height * scale)),
                Windows.UI.Color.FromArgb(165, 209, 226, 246));
        }
        for (int i = 0; i < viewport.Length; i++)
            session.DrawLine(Vector2.Transform(viewport[i], transform), Vector2.Transform(viewport[(i + 1) % 4], transform),
                Windows.UI.Color.FromArgb(255, 93, 192, 255), 2);
    }

    private void Navigate(PointerRoutedEventArgs args)
    {
        if (_controller?.HasActiveInteraction != false) return;
        var point = args.GetCurrentPoint(_map).Position;
        var world = Vector2.Transform(new((float)Math.Clamp(point.X, 0, 184), (float)Math.Clamp(point.Y, 0, 118)), _mapToWorld);
        var view = _controller.ViewTransform;
        view.Translation = _controller.ViewCenter - Vector2.TransformNormal(world, view);
        _controller.SetView(view);
        args.Handled = true;
    }

    public void Dispose()
    {
        Controller = null;
        _map.Draw -= OnDraw;
        Content = null;
        _map.RemoveFromVisualTree();
    }
}
