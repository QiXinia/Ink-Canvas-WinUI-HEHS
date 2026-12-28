using System.Runtime.InteropServices.WindowsRuntime;
using InkCanvas.Core.Localization;
using InkCanvas.Core.Presentation;
using Microsoft.UI.Dispatching;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace InkCanvas.Modules.InkCast;

internal sealed class ProjectionSource : IDisposable
{
    private const int PreviewEdge = 960;
    private const DirectXPixelFormat PixelFormat = DirectXPixelFormat.B8G8R8A8UIntNormalized;
    private readonly GraphicsCaptureItem _item;
    private readonly Func<FrameworkElement> _board;
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private Direct3D11CaptureFramePool _pool;
    private GraphicsCaptureSession _session;
    private SizeInt32 _poolSize;
    private byte[] _last, _pausedFrame;
    private bool _disposed;
    private volatile bool _closed;

    internal string Name { get; }
    internal bool Paused { get; private set; }
    internal bool CanPause => _last is not null;

    internal ProjectionSource(GraphicsCaptureItem item)
    {
        _item = item;
        Name = item.DisplayName;
        item.Closed += OnItemClosed;
    }

    internal ProjectionSource(string name, Func<FrameworkElement> board)
    {
        Name = name;
        _board = board;
    }

    internal void TogglePause()
    {
        if (!CanPause || _disposed) return;
        Paused = !Paused;
        if (Paused) StopCapture();
        else _pausedFrame = null;
    }

    internal async Task<byte[]> NextFrameAsync(CancellationToken token)
    {
        ValidateSource();
        if (Paused)
        {
            // Keep the held picture alive without requesting any new capture frames.
            var pausedFrame = _pausedFrame ?? await MarkPausedAsync(_last, token);
            await Task.Delay(TimeSpan.FromSeconds(2), token);
            ValidateSource();
            if (Paused) return _pausedFrame = pausedFrame;
        }

        byte[] jpeg;
        try { jpeg = _board is null ? await CaptureScreenAsync(token) : await CaptureBoardAsync(token); }
        catch (Exception error) when (error is System.Runtime.InteropServices.COMException or UnauthorizedAccessException or InvalidOperationException)
        { throw new ProjectionUnavailableException(error); }
        token.ThrowIfCancellationRequested();
        ValidateSource();
        if (!Paused) _last = jpeg;
        return _last;
    }

    private async Task<byte[]> CaptureScreenAsync(CancellationToken token)
    {
        var device = CanvasDevice.GetSharedDevice();
        if (_session is null)
        {
            _poolSize = _item.Size;
            if (_poolSize.Width <= 0 || _poolSize.Height <= 0) throw new ProjectionUnavailableException();
            _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device, PixelFormat, 2, _poolSize);
            _session = _pool.CreateCaptureSession(_item);
            _session.StartCapture();
        }

        for (int attempt = 0; attempt < 40 && !Paused && !_closed && !_disposed; attempt++)
        {
            token.ThrowIfCancellationRequested();
            using var bitmap = CopyCurrentFrame(device);
            if (bitmap is not null) return await EncodeAsync(bitmap.GetPixelBytes(), bitmap.SizeInPixels, token);
            await Task.Delay(75, token);
        }
        // Windows can omit frames while the chosen item is unchanged.
        return !_closed && !_disposed && _last is not null ? _last : throw new ProjectionUnavailableException();
    }

    private CanvasRenderTarget CopyCurrentFrame(CanvasDevice device)
    {
        SizeInt32 size;
        using (var frame = ReadLatestFrame())
        {
            if (frame is null) return null;
            size = frame.ContentSize;
            if (size.Width <= 0 || size.Height <= 0) throw new ProjectionUnavailableException();
            if (size.Width == _poolSize.Width && size.Height == _poolSize.Height)
            {
                var (width, height) = FittedSize(size.Width, size.Height);
                using var source = CanvasBitmap.CreateFromDirect3D11Surface(device, frame.Surface);
                var picture = new CanvasRenderTarget(device, width, height, 96);
                try
                {
                    using var draw = picture.CreateDrawingSession();
                    draw.Clear(Microsoft.UI.Colors.Black);
                    draw.DrawImage(source, new Rect(0, 0, width, height), source.Bounds, 1, CanvasImageInterpolation.HighQualityCubic);
                    return picture;
                }
                catch { picture.Dispose(); throw; }
            }
        }
        _pool.Recreate(device, PixelFormat, 2, size);
        _poolSize = size;
        return null;
    }

    private Direct3D11CaptureFrame ReadLatestFrame()
    {
        var frame = _pool.TryGetNextFrame();
        if (frame is null) return null;
        try
        {
            var newer = _pool.TryGetNextFrame();
            if (newer is null) return frame;
            frame.Dispose();
            return newer;
        }
        catch { frame.Dispose(); throw; }
    }

    private async Task<byte[]> CaptureBoardAsync(CancellationToken token)
    {
        if (_board() is not { ActualWidth: > 0, ActualHeight: > 0 } board) throw new ProjectionUnavailableException();
        var (width, height) = FittedSize(board.ActualWidth, board.ActualHeight);
        var bitmap = new RenderTargetBitmap();
        await bitmap.RenderAsync(board, width, height).AsTask(token);
        var pixels = (await bitmap.GetPixelsAsync().AsTask(token)).ToArray();
        if (!ReferenceEquals(_board(), board) || pixels.Length == 0) throw new ProjectionUnavailableException();
        return await EncodeAsync(pixels, new((uint)bitmap.PixelWidth, (uint)bitmap.PixelHeight), token);
    }

    private static (int Width, int Height) FittedSize(double width, double height)
    {
        double scale = Math.Min(1, PreviewEdge / Math.Max(width, height));
        return (Math.Max(1, (int)(width * scale)), Math.Max(1, (int)(height * scale)));
    }

    private static async Task<byte[]> EncodeAsync(byte[] pixels, Windows.Graphics.Imaging.BitmapSize size, CancellationToken token)
    {
        foreach (float quality in new[] { .74f, .42f, .22f })
        {
            using var output = new InMemoryRandomAccessStream();
            var options = new BitmapPropertySet { ["ImageQuality"] = new BitmapTypedValue(quality, PropertyType.Single) };
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, output, options).AsTask(token);
            encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, size.Width, size.Height, 96, 96, pixels);
            await encoder.FlushAsync().AsTask(token);
            if (output.Size > PresentationScreen.MaxBytes) continue;
            output.Seek(0);
            using var input = output.AsStreamForRead();
            byte[] jpeg = new byte[checked((int)output.Size)];
            await input.ReadExactlyAsync(jpeg, token);
            return jpeg;
        }
        throw new ProjectionUnavailableException();
    }

    private static async Task<byte[]> MarkPausedAsync(byte[] jpeg, CancellationToken token)
    {
        using var input = new InMemoryRandomAccessStream();
        await input.WriteAsync(jpeg.AsBuffer()).AsTask(token);
        input.Seek(0);
        var device = CanvasDevice.GetSharedDevice();
        using var image = await CanvasBitmap.LoadAsync(device, input).AsTask(token);
        var (width, height) = (image.SizeInPixels.Width, image.SizeInPixels.Height);
        using var picture = new CanvasRenderTarget(device, width, height, 96);
        using (var draw = picture.CreateDrawingSession())
        {
            draw.DrawImage(image);
            float padding = Math.Clamp(width / 25f, 3, 14);
            float badge = Math.Min(height, Math.Max(16, height / 9f));
            draw.FillRectangle(0, 0, width, badge, Windows.UI.Color.FromArgb(220, 22, 25, 28));
            using var text = new CanvasTextFormat
            {
                FontSize = Math.Clamp(badge * .55f, 8, 24),
                VerticalAlignment = CanvasVerticalAlignment.Center,
                WordWrapping = CanvasWordWrapping.NoWrap,
            };
            draw.DrawText(Loc.T("app.presentation.paused"), padding, 0, Math.Max(1, width - padding * 2), badge,
                Microsoft.UI.Colors.White, text);
        }
        return await EncodeAsync(picture.GetPixelBytes(), new(width, height), token);
    }

    private void OnItemClosed(GraphicsCaptureItem sender, object args)
    {
        _closed = true;
        _dispatcher?.TryEnqueue(StopCapture);
    }

    private void ValidateSource()
    {
        if (_disposed || _closed || (_board is not null && _board() is null))
            throw new ProjectionUnavailableException();
    }

    private void StopCapture()
    {
        _session?.Dispose();
        _session = null;
        _pool?.Dispose();
        _pool = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_item is not null) _item.Closed -= OnItemClosed;
        StopCapture();
        _last = _pausedFrame = null;
    }
}

internal sealed class ProjectionUnavailableException(Exception error = null) : IOException("The selected presentation source is unavailable.", error);
