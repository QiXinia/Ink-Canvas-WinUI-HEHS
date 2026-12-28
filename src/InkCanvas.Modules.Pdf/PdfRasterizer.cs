using System.Runtime.InteropServices.WindowsRuntime;
using System.Numerics;
using InkCanvas.Core.Localization;
using InkCanvas.Core.Ink;
using InkCanvas.Pdf;
using Microsoft.Graphics.Canvas;
using Windows.Storage;
using Windows.Storage.Streams;
using Rect = Windows.Foundation.Rect;

namespace InkCanvas.Modules.Pdf;

/// <summary>Serial native PDF rendering with bounded previews and explicit stream lifetime.</summary>
internal sealed class PdfRasterizer : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<int, (byte[] Data, long Used)> _previews = new();
    private readonly IRandomAccessStream _stream;
    private Windows.Data.Pdf.PdfDocument _document;
    private PdfNativeRenderer _renderer;
    private readonly ProtectedPdfBridge _protected;
    private readonly CanvasDevice _protectedDevice;
    private long _clock;
    private bool _disposed;
    public long CachedBytes => _previews.Values.Sum(item => (long)item.Data.Length);
    internal CanvasDevice Device => _protectedDevice ?? _renderer.Device;

    private PdfRasterizer(IRandomAccessStream stream) => _stream = stream;
    internal PdfRasterizer(ProtectedPdfBridge bridge)
    {
        _protected = bridge;
        _protectedDevice = new CanvasDevice();
    }
    public static Task<PdfRasterizer> OpenAsync(PdfAnnotationFile file, CancellationToken token)
        => OpenAsync(file.RenderPath, file.Password, token);

    internal static async Task<(int PageCount, byte[] Png)> ReadFilePreviewAsync(string path, int index, CancellationToken token)
    {
        await using var rasterizer = await OpenAsync(path, null, token).ConfigureAwait(false);
        int count = checked((int)rasterizer._document.PageCount);
        if ((uint)index >= (uint)count) throw new ArgumentOutOfRangeException(nameof(index), Loc.T("modules.pdf.file.pageNotFound"));
        using var page = rasterizer._document.GetPage((uint)index);
        double width = page.Size.Width, height = page.Size.Height;
        if (!double.IsFinite(width) || width <= 0 || !double.IsFinite(height) || height <= 0)
            throw new InvalidDataException(Loc.T("modules.pdf.file.invalidPageSize"));
        double scale = Math.Min(1.5, 768 / Math.Max(width, height));
        var image = await rasterizer._renderer.RenderAsync(page, new Vector4(0, 0, (float)width, (float)height),
            (uint)Math.Max(1, Math.Ceiling(width * scale)), (uint)Math.Max(1, Math.Ceiling(height * scale)), token).ConfigureAwait(false);
        return (count, image);
    }

    internal static async Task<PdfRasterizer> OpenAsync(string path, string password, CancellationToken token)
    {
        // Keep PDF range reads in WinRT so large files do not cross the managed stream adapter.
        token.ThrowIfCancellationRequested();
        var stream = await FileRandomAccessStream.OpenAsync(Path.GetFullPath(path), FileAccessMode.Read,
            StorageOpenOptions.AllowOnlyReaders, FileOpenDisposition.OpenExisting).AsTask(token).ConfigureAwait(false);
        var renderer = new PdfRasterizer(stream);
        try
        {
            token.ThrowIfCancellationRequested();
            renderer._document = await Windows.Data.Pdf.PdfDocument.LoadFromStreamAsync(renderer._stream, password ?? "").AsTask(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            renderer._renderer = new PdfNativeRenderer();
            return renderer;
        }
        catch { await renderer.DisposeAsync(); throw; }
    }
    public async Task<byte[]> PreviewAsync(int index, PdfPageGeometry geometry, CancellationToken token)
    {
        await _gate.WaitAsync(token);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_previews.TryGetValue(index, out var cached)) { _previews[index] = (cached.Data, ++_clock); return cached.Data; }
            double scale = Math.Min(1.4, 1400 / Math.Max(geometry.DipWidth, geometry.DipHeight));
            var data = await RenderCore(index, geometry, new Rect(0, 0, geometry.DipWidth, geometry.DipHeight), scale, token);
            _previews[index] = (data, ++_clock);
            while (_previews.Count > 3 || CachedBytes > 16 * 1024 * 1024)
            {
                int oldest = _previews.MinBy(pair => pair.Value.Used).Key;
                _previews.Remove(oldest);
            }
            return data;
        }
        finally { _gate.Release(); }
    }
    public async Task<byte[]> RenderAsync(int index, PdfPageGeometry geometry, Rect source, double scale, CancellationToken token)
    {
        await _gate.WaitAsync(token);
        try { ObjectDisposedException.ThrowIf(_disposed, this); return await RenderCore(index, geometry, source, scale, token); }
        finally { _gate.Release(); }
    }
    private async Task<byte[]> RenderCore(int index, PdfPageGeometry geometry, Rect source, double scale, CancellationToken token)
    {
        if (_protected is null)
            return await RenderCore(index, geometry, source, scale, _renderer.RenderAsync, token).ConfigureAwait(false);
        using var image = await RenderProtectedAsync(index, geometry, source, scale, token).ConfigureAwait(false);
        using var output = new InMemoryRandomAccessStream();
        await image.SaveAsync(output, CanvasBitmapFileFormat.Png).AsTask().ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        using var stream = output.AsStreamForRead();
        stream.Position = 0;
        using var result = new MemoryStream(checked((int)stream.Length));
        await stream.CopyToAsync(result, token).ConfigureAwait(false);
        return result.ToArray();
    }

    internal async Task<CanvasBitmap> RenderBitmapAsync(int index, PdfPageGeometry geometry, Rect source, double scale, CancellationToken token)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _protected is null
                ? await RenderCore(index, geometry, source, scale, _renderer.RenderBitmapAsync, token).ConfigureAwait(false)
                : await RenderProtectedAsync(index, geometry, source, scale, token).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    private async Task<CanvasBitmap> RenderProtectedAsync(int index, PdfPageGeometry geometry, Rect source, double scale,
        CancellationToken token)
    {
        scale = BoundedScale(source, scale);
        byte[] bytes = await _protected.RenderPageAsync(index, token).ConfigureAwait(false);
        using var payload = new MemoryStream(bytes, writable: false);
        using var imageStream = payload.AsRandomAccessStream();
        using var page = await CanvasBitmap.LoadAsync(Device, imageStream).AsTask(token).ConfigureAwait(false);
        var bitmapSize = page.Size;
        var crop = new Rect(source.X * bitmapSize.Width / geometry.DipWidth, source.Y * bitmapSize.Height / geometry.DipHeight,
            source.Width * bitmapSize.Width / geometry.DipWidth, source.Height * bitmapSize.Height / geometry.DipHeight);
        var target = new CanvasRenderTarget(Device, Math.Max(1, (int)Math.Ceiling(source.Width * scale)),
            Math.Max(1, (int)Math.Ceiling(source.Height * scale)), 96);
        try
        {
            using var drawing = target.CreateDrawingSession();
            drawing.Clear(Microsoft.UI.Colors.White);
            drawing.DrawImage(page, target.Bounds, crop, 1, CanvasImageInterpolation.HighQualityCubic);
            return target;
        }
        catch { target.Dispose(); throw; }
    }

    public async Task WriteProtectedInkAsync(Stream destination, IReadOnlyDictionary<int, IReadOnlyList<InkStroke>> ink,
        IReadOnlyList<PdfPageGeometry> pages, CancellationToken token)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_protected is null) throw new InvalidOperationException(Loc.T("modules.pdf.file.viewOnly"));
            await _protected.SaveAsync(destination, ink, pages, token).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    private static double BoundedScale(Rect source, double scale)
    {
        // Keep both the GPU upload and native output allocation below 32 MB.
        scale = Math.Min(scale, Math.Sqrt(8_000_000 / Math.Max(1, source.Width * source.Height)));
        return Math.Min(scale, 8192 / Math.Max(source.Width, source.Height));
    }

    private async Task<T> RenderCore<T>(int index, PdfPageGeometry geometry, Rect source, double scale,
        Func<Windows.Data.Pdf.PdfPage, Vector4, uint, uint, CancellationToken, Task<T>> render, CancellationToken token)
    {
        using var page = _document.GetPage((uint)index);
        scale = BoundedScale(source, scale);
        var rectangle = new Vector4((float)(source.X * page.Size.Width / geometry.DipWidth),
            (float)(source.Y * page.Size.Height / geometry.DipHeight),
            (float)((source.X + source.Width) * page.Size.Width / geometry.DipWidth),
            (float)((source.Y + source.Height) * page.Size.Height / geometry.DipHeight));
        token.ThrowIfCancellationRequested();
        uint width = (uint)Math.Max(1, Math.Ceiling(source.Width * scale)), height = (uint)Math.Max(1, Math.Ceiling(source.Height * scale));
        return await render(page, rectangle, width, height, token).ConfigureAwait(false);
    }
    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (_disposed) return;
            _disposed = true; _previews.Clear(); _document = null;
            _renderer?.Dispose(); _renderer = null;
            if (_protected is not null) await _protected.CloseAsync();
            _protectedDevice?.Dispose();
            _stream?.Dispose();
        }
        finally { _gate.Release(); }
    }
}
