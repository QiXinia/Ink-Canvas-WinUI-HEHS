using InkCanvas.Core.Ink;
using InkCanvas.Features.Board;
using InkCanvas.Features.Persistence;
using InkCanvas.Host.Contracts;
using InkCanvas.Modules.FormatCompatibility;
using InkCanvas.Pdf;
using PdfSharp.Pdf;
using System.Numerics;

internal static class FileInterop
{
    // Android and the ArkTS writer export the same PdfWorkspaceTest drawing for the Windows reader.
    public static async Task CheckMobilePdfAsync(string path, string platform, bool organized = false)
    {
        using var file = await PdfAnnotationFile.OpenAsync(path);
        if (file.Pages.Count != 2 || file.UnrecognizedInkPages != 0 ||
            !file.InkPages.Order().SequenceEqual(new[] { 0, 1 }) || file.RenderPath == file.SourcePath)
            throw new InvalidDataException($"The {platform} PDF did not preserve both editable pages.");
        var graphIndex = organized ? 1 : 0;
        var graph = file.GetInk(graphIndex);
        var paper = file.Pages[graphIndex];
        if (graph.Count != 16 || graph.Count(s => s.Attributes.IsHighlighter) != 1 ||
            graph.Count(s => s.InkLayerIndex == 0) != 14)
            throw new InvalidDataException("Expected a highlighted heading and three separate drawing layers.");
        for (int layer = 1; layer <= 2; layer++)
        {
            var curve = graph.Single(s => s.InkLayerIndex == layer);
            var start = curve.Points[0];
            // Source page 1 rotates counterclockwise, including the stylus tilt vector.
            var x = organized ? 1f - start.Y / paper.DipHeight : start.X / paper.DipWidth;
            if (curve.Count != 241 || !start.HasPressure || Math.Abs(start.Pressure - .64f) > .001f ||
                Math.Abs(start.TiltX - (organized ? -9 : 4)) > .001f ||
                Math.Abs(start.TiltY - (organized ? -4 : -9)) > .001f ||
                Math.Abs(x - 139f / 1024) > .001f ||
                (organized && Math.Abs(start.X / paper.DipHeight - (layer == 1 ? 396f : 274f) / 1024) > .001f))
                throw new InvalidDataException($"Curve on layer {layer} lost geometry or stylus data.");
        }
        var wash = file.GetInk(1 - graphIndex).Single();
        if (wash.Count != 91 || wash.Attributes.TaperKind != TaperKind.InkWash || wash.Attributes.InkWashSeed != 417)
            throw new InvalidDataException("The Ink Wash stroke changed on import.");
        if (organized)
        {
            var point = wash.Points[0];
            var page = file.Pages[0];
            if (Math.Abs((page.DipWidth - point.X) / page.DipHeight - 218f / 640) > .001f ||
                Math.Abs(point.Y / page.DipHeight - 90f / 640) > .001f ||
                Math.Abs(point.TiltX - 8) > .001f || Math.Abs(point.TiltY - 4) > .001f)
                throw new InvalidDataException("Clockwise Ink Wash rotation did not preserve the position or tilt.");
        }
        Console.WriteLine($"PASS Windows read {platform}{(organized ? " organized" : "")} PDF with 2 pages, 17 strokes, 3 layers, pressure, tilt and Ink Wash");
    }

    // The browser embeds raw ICK4 in a single FlateDecode stream. Comparing base64 in the
    // same JS codec alone would miss a double-compressed or malformed stroke payload.
    public static async Task CheckOfficeInkAsync(string path, int pages)
    {
        using var file = await PdfAnnotationFile.OpenAsync(path);
        if (file.Pages.Count != pages || file.UnrecognizedInkPages != 0 ||
            !file.InkPages.Order().SequenceEqual(Enumerable.Range(0, pages)) || file.SourcePath == file.RenderPath)
            throw new InvalidDataException("Missing or unreadable page annotations.");
        for (int index = 0; index < pages; index++)
        {
            var stroke = file.GetInk(index).Single();
            if (stroke.Count != 2 || stroke.LayerOrder != 16 || stroke.InkLayerIndex != index + 1 ||
                stroke.Attributes.Nib != PenNib.Ellipse45 || stroke.Attributes.BaseWidth != 3 ||
                stroke.Points[0].X != 20 || stroke.Points[0].Y != 30 ||
                stroke.Points[1].X != 40 || stroke.Points[1].Y != 50 ||
                !stroke.Points[1].HasPressure || stroke.Points[1].Pressure != .75f ||
                stroke.Points[1].TiltX != 14 || stroke.Points[1].TiltY != -7)
                throw new InvalidDataException($"Unusable ink on page {index + 1}.");
        }
        Console.WriteLine($"PASS Office PDF {pages}");
    }

    public static async Task RunAsync(string mode, string directory)
    {
        Directory.CreateDirectory(directory);
        var board = new BoardService();
        var ink = new InkStroke(new StrokeAttributes { BaseWidth = 3, Nib = PenNib.Ellipse45, NibRotation = 11 }) { InkLayerIndex = 2, LayerOrder = 16 };
        ink.RestorePoints((InkPoint[])[new(20, 30, .5f, 3, 0), new(40, 50, .75f, 3, 30, true, 14, -7)]);
        ink.Complete();
        if (mode == "write")
        {
            board.Background = BoardBackground.Cream;
            board.Current.ViewTransform = Matrix3x2.CreateTranslation(21, 31);
            board.Current.Document.Add(ink);
            board.Current.Document.RestoreInkLayers(4);
            var image = new BoardImageAsset
            {
                Data = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRuoAAAAASUVORK5CYII="),
                Name = "像素.png", Width = 5, Height = 6, Left = 40, Top = 70, Opacity = .5f
            };
            board.AddImage(image);
            var uinkImage = image.Copy(preserveId: false, copyData: false);
            uinkImage.ContentType = "image/png";
            uinkImage.Transform = [0, 1, -1, 0, 100, 30];
            var uink = new UInkFormat();
            await uink.WriteAsync(Path.Combine(directory, "windows.uink"),
                new BoardFormatPage[] { new(Guid.NewGuid(), board.Current.ViewTransform, BoardBackground.White, 4,
                    new[] { ink }, new[] { uinkImage }) });
            var side = board.EnableSideBoard();
            side.Current.Document.Add(ink.Clone());
            side.AddImage(image.Copy(preserveId: false, copyData: false));
            await board.SaveRecoveryAsync(Path.Combine(directory, "windows.icink"));
            InkFileStore.Save(Path.Combine(directory, "windows-stroke.icink"), new[] { ink });
            File.WriteAllBytes(Path.Combine(directory, "windows-ink.bin"), PdfInkCodec.Encode(new[] { ink }));
            var pdfInk = ink.Clone();
            pdfInk.RestorePoints((InkPoint[])[
                new(20, 30, .5f, 3, 0), new(40, 50, .75f, 3, 30, true, 14, -7),
                new(55, 60, .6f, 3, 40), new(70, 80, .5f, 3, 50),
                new(80, 90, .7f, 3, 60), new(90, 100, .5f, 3, 70)
            ]);
            pdfInk.ShapeSource = new ShapeSource(Guid.NewGuid(), "test.geometry", "")
            {
                FilledContourLengths = [3, 3]
            };
            using var pdf = new PdfDocument();
            var page = pdf.AddPage();
            page.MediaBox = new PdfRectangle(new PdfSharp.Drawing.XRect(10, 20, 400, 600));
            page.CropBox = new PdfRectangle(new PdfSharp.Drawing.XRect(20, 30, 370, 580));
            page.Rotate = 90;
            var geometry = new PdfPageGeometry(20, 30, 390, 610, 90, 1);
            PdfAnnotationFile.AddEditableInk(pdf, page, new[] { pdfInk }, geometry, geometry, CancellationToken.None);
            pdf.Save(Path.Combine(directory, "windows.pdf"));
        }
        else
        {
            await board.LoadBoardAsync(Path.Combine(directory, "harmony.icink"));
            var s = board.Current.Document.Strokes.Single();
            if (s.InkLayerIndex != 2 || s.LayerOrder != 16 || s.Points[1].Pressure != .75f || s.Points[1].TiltX != 14 ||
                board.Current.Document.InkLayerCount != 4 || board.Background != BoardBackground.Cream ||
                board.Current.ViewTransform.M31 != 21 || board.CurrentImages.Single().Opacity != .5f ||
                board.SideBoard?.Current.Document.Count != 2 || board.CurrentImages.Single().Data[0] != 137 ||
                !board.SideBoard.CurrentImages.Single().Data.AsSpan().SequenceEqual(board.CurrentImages.Single().Data))
                throw new Exception("Board roundtrip mismatch");
            var single = InkFileStore.Load(Path.Combine(directory, "harmony-stroke.icink")).Single();
            if (single.InkLayerIndex != 2 || single.Points[1].TiltY != -7)
                throw new Exception("Stroke layers mismatch");
            var pdf = PdfInkCodec.Decode(File.ReadAllBytes(Path.Combine(directory, "harmony-ink.bin"))).Single();
            if (pdf.Points[1].X != 40 || pdf.Attributes.Nib != PenNib.Ellipse45 || !pdf.Points[1].HasPressure ||
                pdf.Points[1].TiltX != 14 || pdf.Points[1].TiltY != -7)
                throw new Exception("PDF ink mismatch");
            using var editable = await PdfAnnotationFile.OpenAsync(Path.Combine(directory, "harmony.pdf"));
            var pdfStroke = editable.GetInk(0).Single();
            if (Math.Abs(pdfStroke.Points[1].X - 43) > .001f || pdfStroke.InkLayerIndex != 2 ||
                !pdfStroke.Points[1].HasPressure || pdfStroke.Points[1].TiltX != 14 ||
                !pdfStroke.ShapeSource!.FilledContourLengths!.SequenceEqual([3, 3]) ||
                editable.Pages[0].Rotation != 90 || editable.RenderPath == editable.SourcePath)
                throw new Exception("Editable PDF document roundtrip mismatch");
            var uinkPage = (await new UInkFormat().ReadAsync(Path.Combine(directory, "harmony.uink"))).Single();
            var uinkImage = uinkPage.Images.Single();
            if (uinkPage.LayerCount != 4 || uinkPage.Strokes.Single().InkLayerIndex != 2 ||
                uinkImage.Transform is null || !uinkImage.Transform.SequenceEqual(new float[] { 0, 1, -1, 0, 37, 70 }) ||
                uinkImage.Opacity != .5f || !uinkImage.Data.AsSpan().SequenceEqual(board.CurrentImages.Single().Data))
                throw new Exception("UInk document and companion image roundtrip mismatch");
            Console.WriteLine("Windows read edited Harmony sideboard, .icink stroke, editable PDF and UInk with companion image");
        }
    }
}
