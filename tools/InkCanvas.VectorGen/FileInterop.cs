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
    public static async Task RunAsync(string mode, string directory)
    {
        Directory.CreateDirectory(directory);
        var board = new BoardService();
        var ink = new InkStroke(new StrokeAttributes { BaseWidth = 3, Nib = PenNib.Ellipse45, NibRotation = 11 }) { InkLayerIndex = 2, LayerOrder = 16 };
        ink.RestorePoints([new(20, 30, .5f, 3, 0), new(40, 50, .75f, 3, 30, true, 14, -7)]);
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
                [new BoardFormatPage(Guid.NewGuid(), board.Current.ViewTransform, BoardBackground.White, 4, [ink], [uinkImage])]);
            var side = board.EnableSideBoard();
            side.Current.Document.Add(ink.Clone());
            side.AddImage(image.Copy(preserveId: false, copyData: false));
            await board.SaveRecoveryAsync(Path.Combine(directory, "windows.icink"));
            InkFileStore.Save(Path.Combine(directory, "windows-stroke.icink"), [ink]);
            File.WriteAllBytes(Path.Combine(directory, "windows-ink.bin"), PdfInkCodec.Encode([ink]));
            var pdfInk = ink.Clone();
            pdfInk.RestorePoints([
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
            PdfAnnotationFile.AddEditableInk(pdf, page, [pdfInk], geometry, geometry, CancellationToken.None);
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
