using System.Runtime.InteropServices.WindowsRuntime;
using InkCanvas.Core.Imaging;
using InkCanvas.Pdf;
using Microsoft.Graphics.Canvas;
using Windows.Data.Pdf;
using Windows.Foundation;
using Windows.Storage.Streams;

namespace InkCanvas.Modules.Pdf;

internal static class PdfBoardPageRendering
{
    internal static bool CanRender(BoardPdfPage page, CancellationToken token) =>
        page.Validate(token);

    public static async Task<CanvasBitmap> RenderAsync(CanvasDevice device, BoardPdfPage source, Rect crop,
        uint width, uint height, CancellationToken token)
    {
        if (width is 0 or > 2400 || height is 0 or > 2400 || crop.X < 0 || crop.Y < 0 ||
            crop.Width <= 0 || crop.Height <= 0 || crop.Right > 1 || crop.Bottom > 1 ||
            !await Task.Run(() => CanRender(source, token), token).ConfigureAwait(false)) return null;
        using var bytes = PdfBoardPageExtractor.OpenBytes(source);
        using var input = bytes.AsRandomAccessStream();
        var document = await PdfDocument.LoadFromStreamAsync(input).AsTask(token).ConfigureAwait(false);
        if (document.PageCount != 1 || document.IsPasswordProtected) return null;
        using var page = document.GetPage(0);
        var size = page.Size;
        var options = new PdfPageRenderOptions
        {
            SourceRect = new(crop.X * size.Width, crop.Y * size.Height, crop.Width * size.Width, crop.Height * size.Height),
            DestinationWidth = width,
            DestinationHeight = height,
            BackgroundColor = Microsoft.UI.Colors.White,
        };
        using var output = new InMemoryRandomAccessStream();
        await page.RenderToStreamAsync(output, options).AsTask(token).ConfigureAwait(false);
        output.Seek(0);
        return await CanvasBitmap.LoadAsync(device, output).AsTask(token).ConfigureAwait(false);
    }
}
