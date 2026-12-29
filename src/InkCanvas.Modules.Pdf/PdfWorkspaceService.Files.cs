using System.Numerics;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Localization;
using InkCanvas.Features.Board;
using InkCanvas.Ink;
using InkCanvas.Ink.Rendering;
using InkCanvas.Pdf;
using Microsoft.Graphics.Canvas;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace InkCanvas.Modules.Pdf;

internal sealed partial class PdfWorkspaceService
{
    public bool SupportsClassification => true;

    public Task<BoardArchiveMetadata> ReadClassificationAsync(string path, CancellationToken token) => Task.Run(() =>
    {
        token.ThrowIfCancellationRequested();
        using var document = PdfReader.Open(path, PdfDocumentOpenMode.Import);
        return new BoardArchiveMetadata
        {
            EducationLevel = document.Info.Elements.GetString("/InkCanvasEducationLevel"),
            Subject = document.Info.Elements.GetString("/InkCanvasSubject"),
        };
    }, token);

    public Task WriteClassificationAsync(string path, string level, string subject, long length, DateTime modified, CancellationToken token)
    {
        if (!string.IsNullOrEmpty(subject) && !AcademicSubjects.IsValid(level, subject))
            throw new ArgumentException(Loc.T("modules.pdf.files.subjectMismatch"));
        return Task.Run(() =>
        {
            void CheckFile()
            {
                var stamp = new FileInfo(path);
                if (!stamp.Exists || stamp.Length != length || stamp.LastWriteTimeUtc != modified)
                    throw new IOException(Loc.T("modules.pdf.files.modified"));
            }
            CheckFile();
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var document = PdfReader.Open(path, PdfDocumentOpenMode.Modify))
                {
                    if (document.Internals.Catalog.Elements.GetDictionary("/AcroForm")?.Elements.GetInteger("/SigFlags") > 0)
                        throw new InvalidOperationException(Loc.T("modules.pdf.files.signedCannotClassify"));
                    document.Info.Elements.SetString("/InkCanvasEducationLevel", level ?? "");
                    document.Info.Elements.SetString("/InkCanvasSubject", subject ?? "");
                    token.ThrowIfCancellationRequested();
                    document.Save(temporary);
                }
                token.ThrowIfCancellationRequested();
                CheckFile();
                File.Move(temporary, path, true);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }, token);
    }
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
        var pages = board.CaptureDocumentPages(entireBoard, operation.Token);
        bool merged = await Task.Run(() => ExportDocumentAsync(pages, path, operation.Token), operation.Token).ConfigureAwait(false);
        if (merged && !_disposed) host?.ShowDocumentNotice("PDF", Loc.T("app.board.pdfPartialInk"));
    }

    private static async Task<bool> ExportDocumentAsync(IEnumerable<(BoardService Board, Rect Area)> pages, string path, CancellationToken token)
    {
        using var document = new PdfDocument();
        document.Info.Title = Path.GetFileNameWithoutExtension(path);
        long imageBytes = 0;
        bool anyMerged = false;
        foreach (var (board, area) in pages)
        {
            token.ThrowIfCancellationRequested();
            var info = board.GetPageInfo(0);
            var objects = info.Controller.DrawingObjects;
            var merged = BoardPdfLayers.MergedInk(objects, area, token, PdfInkCodec.MaximumPoints, PdfInkCodec.MaximumStrokes);
            anyMerged |= merged.Count > 0;
            var page = document.AddPage();
            const float defaultPointsPerDip = 72f / 96;
            float pointsPerDip = Math.Min(defaultPointsPerDip, 14400f / Math.Max(area.Width, area.Height));
            page.Width = XUnit.FromPoint(Math.Max(1, (double)area.Width * pointsPerDip));
            page.Height = XUnit.FromPoint(Math.Max(1, (double)area.Height * pointsPerDip));

            using (var graphics = XGraphics.FromPdfPage(page))
            {
                graphics.ScaleTransform(pointsPerDip);
                DrawPaper(graphics, info, area.Width, area.Height);
                graphics.TranslateTransform(-area.Left, -area.Top);
                var drawing = new PdfBoardObjectDrawing(graphics);
                using var textRenderer = new AiTextSceneRenderer();
                using var formulaRenderer = new FormulaSceneRenderer();
                foreach (var item in objects)
                {
                    token.ThrowIfCancellationRequested();
                    if (item.Stroke is { } stroke)
                    {
                        if (merged.Contains(stroke)) PdfAnnotationFile.DrawPageInk(graphics, stroke, token);
                        continue;
                    }
                    switch (item.Element)
                    {
                        case IBoardTextElement text:
                            textRenderer.Draw(drawing, text, Matrix3x2.Identity);
                            break;
                        case IBoardFormulaElement formula:
                            formulaRenderer.Draw(drawing, formula, Matrix3x2.Identity);
                            break;
                        case BoardSelectionElement { Image: not null } image:
                            await DrawImageAsync(image).ConfigureAwait(false);
                            break;
                        case BoardSelectionElement { Media: { } media } video:
                            if (media.PosterData is { Length: > 0 })
                            {
                                var poster = new BoardImageAsset
                                {
                                    Data = media.PosterData, Left = media.Left, Top = media.Top,
                                    Width = media.Width, Height = media.Height, Transform = media.Transform,
                                };
                                await DrawImageAsync(new BoardSelectionElement(board, poster)).ConfigureAwait(false);
                            }
                            else
                            {
                                var frame = video.Frame;
                                drawing.InTransform(frame.Transform, () => graphics.DrawRectangle(new XSolidBrush(XColor.FromArgb(48, 52, 60)),
                                    frame.Bounds.Left, frame.Bounds.Top, frame.Bounds.Width, frame.Bounds.Height));
                            }
                            break;
                    }
                }

                async Task DrawImageAsync(IImageSelectionElement element)
                {
                    var frame = element.Frame;
                    // A clipped image export cannot carry the unprinted part of the PDF.
                    var bounds = element.Bounds;
                    if (element.PdfPageSource is { } source && element.Opacity == 1 &&
                        bounds.Left >= area.Left && bounds.Top >= area.Top &&
                        bounds.Right <= area.Right && bounds.Bottom <= area.Bottom &&
                        element.ImageAnnotations.Count == 0 && PdfBoardPageRendering.CanRender(source, token))
                    {
                        imageBytes += source.Reference.Length;
                        if (imageBytes > 256L * 1024 * 1024) throw new IOException(Loc.T("modules.pdf.files.embeddedImagesTooLarge"));
                        using var input = PdfBoardPageExtractor.OpenBytes(source);
                        using var form = XPdfForm.FromStream(input);
                        drawing.InTransform(frame.Transform, () => graphics.DrawImage(form, frame.Bounds.Left, frame.Bounds.Top,
                            frame.Bounds.Width, frame.Bounds.Height));
                        return;
                    }
                    byte[] png = await RenderImageAsync(element, token).ConfigureAwait(false);
                    if (png.Length == 0) return;
                    imageBytes += png.Length;
                    if (imageBytes > 256L * 1024 * 1024) throw new IOException(Loc.T("modules.pdf.files.embeddedImagesTooLarge"));
                    using var stream = new MemoryStream(png, 0, png.Length, writable: false, publiclyVisible: true);
                    using var image = XImage.FromStream(stream);
                    drawing.InTransform(frame.Transform, () => graphics.DrawImage(image, frame.Bounds.Left, frame.Bounds.Top,
                        frame.Bounds.Width, frame.Bounds.Height));
                }
            }

            var geometry = new PdfPageGeometry(0, 0, page.Width.Point, page.Height.Point, 0);
            var ink = new List<InkStroke>();
            float scale = pointsPerDip / defaultPointsPerDip;
            var transform = Matrix3x2.CreateTranslation(-area.Left, -area.Top) * Matrix3x2.CreateScale(scale);
            foreach (var stroke in info.Controller.Document.Strokes)
            {
                token.ThrowIfCancellationRequested();
                if (stroke.Count == 0 || merged.Contains(stroke)) continue;
                if (!transform.IsIdentity) stroke.Transform(transform, scaleWidth: scale != 1);
                ink.Add(stroke);
            }
            PdfAnnotationFile.AddEditableInk(document, page, ink, geometry, geometry, token);
        }
        PdfAnnotationFile.WriteDocument(document, path, token);
        return anyMerged;
    }

    private static void DrawPaper(XGraphics graphics, BoardPageInfo info, float width, float height)
    {
        var brush = new XSolidBrush(PdfBoardObjectDrawing.ToPdfColor(BoardPreview.PaperColor(info.Background)));
        graphics.DrawRectangle(brush, 0, 0, width, height);
        if (info.Background is not (BoardBackground.Grid or BoardBackground.Lined or BoardBackground.Coordinate)) return;
        float step = Math.Max(info.GridSpacing, Math.Max(width, height) / 2048);
        var pen = new XPen(XColor.FromArgb(45, 110, 120, 130), 1);
        if (info.Background != BoardBackground.Lined)
            for (float x = 0; x < width; x += step) graphics.DrawLine(pen, x, 0, x, height);
        for (float y = 0; y < height; y += step) graphics.DrawLine(pen, 0, y, width, y);
    }

    private static async Task<byte[]> RenderImageAsync(IImageSelectionElement element, CancellationToken token)
    {
        var frame = element.Frame;
        var bounds = frame.Bounds;
        if (bounds.IsEmpty || !float.IsFinite(bounds.Width) || !float.IsFinite(bounds.Height)
            || !Matrix3x2.Invert(frame.Transform, out var inverse)) return [];
        const int maximumSide = 2048;
        float scale = Math.Min(2, maximumSide / Math.Max(bounds.Width, bounds.Height));
        int width = Math.Clamp((int)Math.Ceiling(bounds.Width * scale), 1, maximumSide);
        int height = Math.Clamp((int)Math.Ceiling(bounds.Height * scale), 1, maximumSide);
        var view = inverse * Matrix3x2.CreateTranslation(-bounds.Left, -bounds.Top)
            * Matrix3x2.CreateScale(width / bounds.Width, height / bounds.Height);
        var device = CanvasDevice.GetSharedDevice();
        using var scene = new ImageSceneRenderer { MaximumDecodeDimension = maximumSide };
        await scene.PrepareAsync(device, new[] { element }).WaitAsync(token).ConfigureAwait(false);
        using var target = new CanvasRenderTarget(device, width, height, 96);
        using (var session = target.CreateDrawingSession())
        {
            session.Clear(Microsoft.UI.Colors.Transparent);
            scene.Draw(session, element, view);
        }
        using var output = new Windows.Storage.Streams.InMemoryRandomAccessStream();
        await target.SaveAsync(output, CanvasBitmapFileFormat.Png).AsTask(token).ConfigureAwait(false);
        output.Seek(0);
        using var reader = new Windows.Storage.Streams.DataReader(output);
        var bytes = new byte[output.Size];
        await reader.LoadAsync((uint)bytes.Length).AsTask(token).ConfigureAwait(false);
        reader.ReadBytes(bytes);
        return bytes;
    }
}
