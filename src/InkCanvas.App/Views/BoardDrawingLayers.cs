using InkCanvas.Features.Board;
using InkCanvas.Ink;
using InkCanvas.Ink.Rendering;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.Graphics.Canvas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace InkCanvas.App.Views;

/// <summary>Cached ink/image runs interleaved with native video views in the same XAML canvas.</summary>
internal sealed class BoardDrawingLayers : Canvas, IDisposable
{
    private sealed class Run
    {
        public CanvasControl Canvas;
        public Windows.Foundation.TypedEventHandler<CanvasControl, CanvasDrawEventArgs> Draw;
        public DrawingObject[] Objects = Array.Empty<DrawingObject>();
        public readonly CommittedInkLayer Cache = new();
    }

    private readonly List<Run> _runs = new();
    private readonly Dictionary<Guid, int> _indices = new();
    private InkController _controller;
    private InkSceneRenderer _scene = new(4096) { ShowSelectionOutline = false };
    private CanvasControl _liveCanvas;
    private bool _suspended, _disposed;
    public bool DrawsLiveInk => _liveCanvas is not null;

    public BoardDrawingLayers()
    {
        SizeChanged += (_, _) =>
        {
            foreach (var run in _runs)
            {
                run.Canvas.Width = ActualWidth;
                run.Canvas.Height = ActualHeight;
            }
            if (_liveCanvas is not null) { _liveCanvas.Width = ActualWidth; _liveCanvas.Height = ActualHeight; }
        };
        _scene.Images.Changed += Invalidate;
    }

    public int LayerIndex(Guid id) => _indices.GetValueOrDefault(id);
    public int CachedImageCount => _scene.Images.CachedBitmapCount;
    internal long RasterBytes => _runs.Sum(run => run.Cache.RasterBytes);
    internal int SurfaceCount => _runs.Count;

    internal async Task SaveSceneAsync(string path)
    {
        await _scene.Images.PrepareAsync(CanvasDevice.GetSharedDevice(), _controller);
        using var target = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), (float)ActualWidth, (float)ActualHeight, 96);
        using (var draw = target.CreateDrawingSession())
        {
            draw.Clear(Microsoft.UI.Colors.Transparent);
            foreach (var run in _runs.OrderBy(run => GetZIndex(run.Canvas)))
                run.Cache.Draw(draw, _scene, _controller, (float)ActualWidth, (float)ActualHeight, objectsOverride: run.Objects);
        }
        await target.SaveAsync(path, CanvasBitmapFileFormat.Png);
    }

    public void UpdateOrder(InkController controller)
    {
        if (_disposed) return;
        if (!ReferenceEquals(_controller, controller))
        {
            if (_controller is not null) _controller.DotAnimationChanged -= Invalidate;
            foreach (var run in _runs) run.Cache.Dispose();
            _scene.Dispose();
            _scene = new InkSceneRenderer(4096) { ShowSelectionOutline = false };
            _scene.Images.Changed += Invalidate;
            _controller = controller;
            _controller.DotAnimationChanged += Invalidate;
        }
        var groups = new List<(int Index, DrawingObject[] Objects)>();
        var pending = new List<DrawingObject>();
        _indices.Clear();
        int first = 0;
        int firstUpper = -1;
        bool placeLiveInk = controller.Playback is null && controller.HasInkAboveActiveLayer;
        for (int index = 0; index < controller.DrawingObjects.Count; index++)
        {
            var item = controller.DrawingObjects[index];
            _indices[item.Id] = index * 2 + 2;
            if (placeLiveInk && firstUpper < 0 && item.InkLayerIndex > controller.ActiveInkLayer)
            {
                firstUpper = index;
                if (pending.Count > 0)
                {
                    groups.Add((first, pending.ToArray()));
                    pending.Clear();
                }
            }
            if (item.Element is BoardSelectionElement { Media: not null })
            {
                if (pending.Count > 0)
                {
                    groups.Add((first, pending.ToArray()));
                    pending.Clear();
                }
            }
            else
            {
                if (pending.Count == 0) first = index;
                pending.Add(item);
            }
        }
        if (pending.Count > 0) groups.Add((first, pending.ToArray()));
        while (_runs.Count > groups.Count)
        {
            var last = _runs[^1];
            _runs.RemoveAt(_runs.Count - 1);
            Retire(last);
        }
        for (int index = 0; index < groups.Count; index++)
        {
            if (index == _runs.Count)
            {
                var run = new Run { Canvas = new CanvasControl { IsHitTestVisible = false,
                    ClearColor = Microsoft.UI.Colors.Transparent, Width = ActualWidth, Height = ActualHeight } };
                run.Draw = (sender, args) =>
                {
                    if (!_disposed && !_suspended) run.Cache.Draw(args.DrawingSession, _scene, _controller,
                        (float)ActualWidth, (float)ActualHeight, sender.Dpi, objectsOverride: run.Objects);
                };
                run.Canvas.Draw += run.Draw;
                _runs.Add(run);
                Children.Add(run.Canvas);
            }
            var current = _runs[index];
            current.Cache.RasterBudgetBytes = 64L * 1024 * 1024 / groups.Count;
            if (!current.Objects.SequenceEqual(groups[index].Objects)) current.Objects = groups[index].Objects;
            SetZIndex(current.Canvas, groups[index].Index * 2 + 2);
            current.Cache.Invalidate();
            current.Canvas.Invalidate();
        }
        _scene.Strokes.Retain(controller.Document.Strokes);
        _scene.Images.Retain(controller);
        _scene.RetainNativeElements(controller.DrawingObjects);
        UpdateLiveCanvas(firstUpper);
    }

    private void UpdateLiveCanvas(int firstUpper)
    {
        if (firstUpper < 0)
        {
            if (_liveCanvas is null) return;
            var obsolete = _liveCanvas;
            _liveCanvas = null;
            obsolete.Draw -= DrawLiveInk;
            Retire(obsolete);
            return;
        }
        if (_liveCanvas is null)
        {
            _liveCanvas = new CanvasControl { IsHitTestVisible = false, Width = ActualWidth, Height = ActualHeight,
                ClearColor = Microsoft.UI.Colors.Transparent };
            _liveCanvas.Draw += DrawLiveInk;
            Children.Add(_liveCanvas);
        }
        SetZIndex(_liveCanvas, firstUpper * 2 + 1);
        _liveCanvas.Invalidate();
    }

    private void DrawLiveInk(CanvasControl sender, CanvasDrawEventArgs args)
    {
        if (!_disposed && !_suspended) _scene.DrawLiveInk(args.DrawingSession, _controller, _controller.ViewTransform);
    }

    public void Invalidate()
    {
        if (_disposed || _suspended) return;
        foreach (var run in _runs) run.Canvas.Invalidate();
        _liveCanvas?.Invalidate();
    }

    public void SuspendRendering()
    {
        _suspended = true;
        foreach (var run in _runs) run.Cache.Dispose();
        _scene.ReleaseResources();
    }

    public void ResumeRendering()
    {
        _suspended = false;
        Invalidate();
    }

    private void Retire(Run run)
    {
        run.Canvas.Draw -= run.Draw;
        run.Objects = Array.Empty<DrawingObject>();
        run.Cache.Dispose();
        Retire(run.Canvas);
    }

    private void Retire(CanvasControl canvas)
    {
        canvas.Visibility = Visibility.Collapsed;
        // A file or page change can coincide with WinUI realizing or
        // unloading a control. Remove an obsolete Win2D surface outside
        // the current dispatch, once its draw callback has been detached.
        DispatcherQueue.TryEnqueue(() => canvas.RemoveFromVisualTree());
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_controller is not null) _controller.DotAnimationChanged -= Invalidate;
        foreach (var run in _runs) Retire(run);
        _runs.Clear();
        UpdateLiveCanvas(-1);
        _scene.Dispose();
    }
}
