using System.Numerics;
using InkCanvas.Core.Ink;
using InkCanvas.Ink.Rendering;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using DirectXPixelFormat = Windows.Graphics.DirectX.DirectXPixelFormat;

namespace InkCanvas.Modules.Visualizer;

internal sealed partial class VisualizerWindow
{
    private async Task<ScanImage> DrawInkAsync(ScanImage image, IReadOnlyList<InkStroke> strokes, CancellationToken token)
    {
        if (strokes.Count == 0) return image;
        var device = CanvasDevice.GetSharedDevice();
        using var source = CanvasBitmap.CreateFromBytes(device, image.Pixels, image.Width, image.Height,
            DirectXPixelFormat.B8G8R8A8UIntNormalized, 96, CanvasAlphaMode.Ignore);
        using var output = new CanvasRenderTarget(device, image.Width, image.Height, 96);
        using var renderer = new StrokeRenderer();
        using (var draw = output.CreateDrawingSession())
        {
            draw.DrawImage(source);
            foreach (var stroke in strokes)
            {
                token.ThrowIfCancellationRequested();
                renderer.Draw(draw, stroke, Matrix3x2.Identity);
            }
        }
        using var stream = new InMemoryRandomAccessStream();
        await output.SaveAsync(stream, CanvasBitmapFileFormat.Png).AsTask(token);
        stream.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(stream).AsTask(token);
        using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore).AsTask(token);
        return ReadBitmap(bitmap);
    }

    private async Task<ScanImage> OrientAsync(ScanImage source, FrameItem item, CancellationToken token)
    {
        Vector2 outputSize = item.OrientedSize(new(source.Width, source.Height));
        int width = Math.Max(2, (int)outputSize.X);
        int height = Math.Max(2, (int)outputSize.Y);
        return await Task.Run(() =>
        {
            var result = new ScanImage(width, height, new byte[checked(width * height * 4)]);
            var sourceCenter = new Vector2((source.Width - 1) / 2f, (source.Height - 1) / 2f);
            var targetCenter = new Vector2((width - 1) / 2f, (height - 1) / 2f);
            if (!Matrix3x2.Invert(item.Orientation, out var inverse)) return source;
            for (int y = 0; y < height; y++)
            {
                token.ThrowIfCancellationRequested();
                for (int x = 0; x < width; x++)
                {
                    var point = Vector2.Transform(new Vector2(x, y) - targetCenter, inverse) + sourceCenter;
                    int sx = Math.Clamp((int)MathF.Round(point.X), 0, source.Width - 1);
                    int sy = Math.Clamp((int)MathF.Round(point.Y), 0, source.Height - 1);
                    System.Buffer.BlockCopy(source.Pixels, (sy * source.Width + sx) * 4,
                        result.Pixels, (y * width + x) * 4, 4);
                }
            }
            return result;
        }, token);
    }

    private static void BlitFit(ScanImage target, ScanImage source, int left, int top, int width, int height, int margin)
    {
        float scale = Math.Min((width - margin * 2f) / source.Width, (height - margin * 2f) / source.Height);
        int drawWidth = Math.Max(1, (int)(source.Width * scale));
        int drawHeight = Math.Max(1, (int)(source.Height * scale));
        int x0 = left + (width - drawWidth) / 2;
        int y0 = top + (height - drawHeight) / 2;
        for (int y = 0; y < drawHeight; y++)
        for (int x = 0; x < drawWidth; x++)
        {
            int sx = Math.Clamp(x * source.Width / drawWidth, 0, source.Width - 1);
            int sy = Math.Clamp(y * source.Height / drawHeight, 0, source.Height - 1);
            System.Buffer.BlockCopy(source.Pixels, (sy * source.Width + sx) * 4,
                target.Pixels, ((y0 + y) * target.Width + x0 + x) * 4, 4);
        }
    }
}

