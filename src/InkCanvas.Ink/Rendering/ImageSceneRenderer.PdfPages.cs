using System.Numerics;
using InkCanvas.Core.Imaging;
using Microsoft.Graphics.Canvas;
using Rect = InkCanvas.Core.Ink.Rect;
using UnitRect = Windows.Foundation.Rect;

namespace InkCanvas.Ink.Rendering;

public sealed partial class ImageSceneRenderer
{
    public delegate Task<CanvasBitmap> RenderPdfPageRegion(CanvasDevice device, BoardPdfPage page,
        UnitRect crop, uint width, uint height, CancellationToken token);

    private sealed class PdfRenderer(RenderPdfPageRegion render) : IDisposable
    {
        private readonly CancellationTokenSource _lifetime = new();
        public RenderPdfPageRegion Render { get; } = render;
        public CancellationToken Token => _lifetime.Token;

        public void Dispose()
        {
            if (Interlocked.CompareExchange(ref _currentPdfRenderer, null, this) != this) return;
            try { _lifetime.Cancel(); }
            finally { _lifetime.Dispose(); }
        }
    }

    private sealed record PdfSlice(UnitRect Area, CanvasBitmap Bitmap);
    private readonly record struct PdfRequest(UnitRect Area, uint Width, uint Height);

    private sealed class PdfPageView(PdfRenderer renderer, CanvasDevice device, BoardPdfPage page) : IDisposable
    {
        public readonly PdfRenderer Renderer = renderer;
        public readonly CanvasDevice Device = device;
        public readonly BoardPdfPage Page = page;
        public PdfRequest Requested;
        public CancellationTokenSource RequestLifetime;
        public PdfSlice Slice;

        public void Cancel()
        {
            if (RequestLifetime is null) return;
            RequestLifetime.Cancel();
            RequestLifetime.Dispose();
            RequestLifetime = null;
        }

        public void Dispose()
        {
            Cancel();
            Slice?.Bitmap.Dispose();
        }
    }

    private static PdfRenderer _currentPdfRenderer;
    private static readonly SemaphoreSlim PdfDecodeGate = new(2, 2);
    private readonly Dictionary<Guid, PdfPageView> _pdfSlices = new();
    private const int MaximumPdfSlices = 4;
    private const double MaximumPdfDimension = 2400;

    public static IDisposable RegisterPdfPageRenderer(RenderPdfPageRegion render)
    {
        var registration = new PdfRenderer(render ?? throw new ArgumentNullException(nameof(render)));
        if (Interlocked.CompareExchange(ref _currentPdfRenderer, registration, null) is not null)
            throw new InvalidOperationException("A board PDF renderer is already registered.");
        return registration;
    }

    private PdfSlice GetPdfSlice(CanvasDevice device, IImageSelectionElement image, Matrix3x2 view, Rect? viewport,
        CanvasBitmap preview)
    {
        var renderer = Volatile.Read(ref _currentPdfRenderer);
        var page = image.PdfPageSource;
        if (renderer is null || page is null || viewport is null)
            return null;
        var request = PlanPdfSlice(image, view, viewport.Value, preview);
        if (request is null) return null;
        if (_pdfSlices.TryGetValue(image.Id, out var state) &&
            (state.Renderer != renderer || state.Device != device || state.Page != page))
        {
            state.Dispose();
            _pdfSlices.Remove(image.Id);
            state = null;
        }
        if (state is null)
        {
            if (_pdfSlices.Count >= MaximumPdfSlices) return null;
            _pdfSlices.Add(image.Id, state = new(renderer, device, page));
        }
        if (state.Requested != request.Value)
        {
            state.Cancel();
            state.Requested = request.Value;
            state.RequestLifetime = CancellationTokenSource.CreateLinkedTokenSource(renderer.Token);
            _ = LoadPdfSliceAsync(state, request.Value, state.RequestLifetime.Token);
        }
        return state.Slice;
    }

    private static PdfRequest? PlanPdfSlice(IImageSelectionElement image, Matrix3x2 view, Rect viewport, CanvasBitmap preview)
    {
        var frame = image.Frame;
        var transform = frame.Transform * view;
        if (frame.Bounds.Width <= 0 || frame.Bounds.Height <= 0 || !Matrix3x2.Invert(transform, out var inverse)) return null;
        // Round density up so modest wheel changes do not trigger repeated requests.
        double densityX = Bucket(Vector2.TransformNormal(Vector2.UnitX, transform).Length() * frame.Bounds.Width * 1.25);
        double densityY = Bucket(Vector2.TransformNormal(Vector2.UnitY, transform).Length() * frame.Bounds.Height * 1.25);
        if (!double.IsFinite(densityX) || !double.IsFinite(densityY) || densityX <= 0 || densityY <= 0 ||
            densityX <= preview.SizeInPixels.Width && densityY <= preview.SizeInPixels.Height) return null;

        var a = Vector2.Transform(new(viewport.Left, viewport.Top), inverse);
        var b = Vector2.Transform(new(viewport.Right, viewport.Top), inverse);
        var c = Vector2.Transform(new(viewport.Right, viewport.Bottom), inverse);
        var d = Vector2.Transform(new(viewport.Left, viewport.Bottom), inverse);
        var min = Vector2.Min(Vector2.Min(a, b), Vector2.Min(c, d));
        var max = Vector2.Max(Vector2.Max(a, b), Vector2.Max(c, d));
        double left = Quantize((min.X - frame.Bounds.Left) / frame.Bounds.Width, densityX, end: false);
        double top = Quantize((min.Y - frame.Bounds.Top) / frame.Bounds.Height, densityY, end: false);
        double right = Quantize((max.X - frame.Bounds.Left) / frame.Bounds.Width, densityX, end: true);
        double bottom = Quantize((max.Y - frame.Bounds.Top) / frame.Bounds.Height, densityY, end: true);
        if (!(right > left && bottom > top)) return null;
        double width = (right - left) * densityX, height = (bottom - top) * densityY;
        double cap = Math.Min(1, MaximumPdfDimension / Math.Max(width, height));
        return new(new UnitRect(left, top, right - left, bottom - top),
            (uint)Math.Ceiling(width * cap), (uint)Math.Ceiling(height * cap));

        static double Bucket(double value) => Math.Pow(2, Math.Ceiling(Math.Log2(value) * 2) / 2);
        static double Quantize(double value, double density, bool end)
        {
            double grid = value * density / 384;
            return Math.Clamp((end ? Math.Ceiling(grid) : Math.Floor(grid)) * 384 / density, 0, 1);
        }
    }

    private async Task LoadPdfSliceAsync(PdfPageView state, PdfRequest request, CancellationToken token)
    {
        CanvasBitmap bitmap = null;
        try
        {
            await Task.Delay(75, token);
            await PdfDecodeGate.WaitAsync(token);
            try { bitmap = await state.Renderer.Render(state.Device, state.Page, request.Area, request.Width, request.Height, token); }
            finally { PdfDecodeGate.Release(); }
            if (bitmap is null || token.IsCancellationRequested || _disposed) return;
            state.Slice?.Bitmap.Dispose();
            state.Slice = new(request.Area, bitmap);
            bitmap = null;
            Changed?.Invoke();
        }
        catch (Exception error) when (error is OperationCanceledException or IOException or ArgumentException or InvalidOperationException
            or System.Runtime.InteropServices.COMException) { }
        finally { bitmap?.Dispose(); }
    }

    private void TrimPdfSlices(InkController controller, Matrix3x2 view, Rect viewport)
    {
        if (_pdfSlices.Count == 0) return;
        var renderer = Volatile.Read(ref _currentPdfRenderer);
        var visible = Images(controller).Where(image => image.PdfPageSource is not null && IsNearViewport(image, view, viewport))
            .Select(image => image.Id).ToHashSet();
        foreach (var id in _pdfSlices.Keys.Where(id => _pdfSlices[id].Renderer != renderer || !visible.Contains(id)).ToArray())
        {
            _pdfSlices[id].Dispose();
            _pdfSlices.Remove(id);
        }
    }

    private void ClearPdfSlices()
    {
        foreach (var state in _pdfSlices.Values) state.Dispose();
        _pdfSlices.Clear();
    }
}
