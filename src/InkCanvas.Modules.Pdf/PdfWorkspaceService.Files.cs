using InkCanvas.Features.Board;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace InkCanvas.Modules.Pdf;

internal sealed partial class PdfWorkspaceService
{
    public async Task<(int PageCount, byte[] Png)> PreviewAsync(string path, int page, CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        return await PdfRasterizer.ReadFilePreviewAsync(path, page, operation.Token).ConfigureAwait(false);
    }

    public async Task ExportAsync(BoardService board, string path, bool entireBoard, CancellationToken token = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        operation.Token.ThrowIfCancellationRequested();
        var pages = board.CaptureVisualPages(entireBoard, operation.Token);
        await Task.Run(async () =>
        {
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using var document = new PdfDocument();
                document.Info.Title = Path.GetFileNameWithoutExtension(path);
                long imageBytes = 0;
                await foreach (var (png, width, height) in pages.ConfigureAwait(false))
                {
                    operation.Token.ThrowIfCancellationRequested();
                    if ((imageBytes += png.Length) > 256L * 1024 * 1024)
                        throw new IOException("PDF 页面图像超过 256 MiB，请分批导出。");
                    double pointsPerDip = Math.Min(72d / 96, 14400d / Math.Max(width, height));
                    var page = document.AddPage();
                    page.Width = XUnit.FromPoint(Math.Max(1, width * pointsPerDip));
                    page.Height = XUnit.FromPoint(Math.Max(1, height * pointsPerDip));
                    using var graphics = XGraphics.FromPdfPage(page);
                    using var stream = new MemoryStream(png, 0, png.Length, writable: false, publiclyVisible: true);
                    using var image = XImage.FromStream(stream);
                    graphics.DrawImage(image, 0, 0, page.Width.Point, page.Height.Point);
                }
                operation.Token.ThrowIfCancellationRequested();
                document.Save(temporary);
                operation.Token.ThrowIfCancellationRequested();
                File.Move(temporary, path, overwrite: true);
            }
            finally { File.Delete(temporary); }
        }, operation.Token).ConfigureAwait(false);
    }
}
