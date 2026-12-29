using System.Text.Json;
using InkCanvas.Core.Ink;
using InkCanvas.Features.Board;
using InkCanvas.Ink;
using InkCanvas.Pdf;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using Xunit;

namespace InkCanvas.Core.Tests;

public sealed class BoardPdfLayersTests
{
    private static readonly Rect Page = new(-160, -100, 320, 220);

    private static DrawingObject Mark(Rect bounds)
    {
        var stroke = new InkStroke(new() { BaseWidth = 1, TaperKind = TaperKind.None });
        stroke.RestorePoints(new InkPoint[] {
            new InkPoint(bounds.Left + .5f, bounds.Top + .5f, .3f, 1, 0, true),
            new InkPoint(bounds.Right - .5f, bounds.Bottom - .5f, .7f, 1, 20, true)
        });
        Assert.Equal(bounds, stroke.Bounds);
        return new DrawingObject(stroke, null);
    }

    private static DrawingObject Picture(BoardService board, Rect bounds, bool background = false) =>
        new(null, new BoardSelectionElement(board, new BoardImageAsset
        {
            Left = bounds.Left, Top = bounds.Top, Width = bounds.Width, Height = bounds.Height,
            Data = [1], IsPageBackground = background
        }));

    [Fact]
    public void MatchesSharedPhoneTabletAndDesktopExamples()
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Shared", "board-pdf-layers.json")));
        var board = new BoardService();
        foreach (var example in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            var objects = example.GetProperty("paint").EnumerateArray().Select(row =>
            {
                var rect = new Rect(row[1].GetSingle(), row[2].GetSingle(), row[3].GetSingle(), row[4].GetSingle());
                if (row[0].GetString() != "ink") return Picture(board, rect, row[0].GetString() == "background");
                var mark = Mark(rect);
                if (row.GetArrayLength() > 5) mark.Stroke.ShapeSource = new ShapeSource(row[5].GetGuid(), "fixture", "{}");
                return mark;
            }).ToArray();
            var merged = BoardPdfLayers.MergedInk(objects, Page);
            var expected = example.GetProperty("merged").EnumerateArray().Select(i => i.GetInt32());
            var actual = Enumerable.Range(0, objects.Length).Where(i => merged.Contains(objects[i].Stroke));
            Assert.True(expected.SequenceEqual(actual), example.GetProperty("case").GetString());
        }
    }

    [Fact]
    public void HonorsTransformsInvisibleAssetsLockedPaperAndAtomicShapeContours()
    {
        var board = new BoardService();
        var one = Mark(new Rect(-60, 30, -50, 36));
        var two = Mark(new Rect(90, 30, 100, 42));
        var behindOne = Mark(new Rect(-52, 30, -42, 35));
        var image = Picture(board, new Rect(0, 0, 25, 25));
        var asset = ((BoardSelectionElement)image.Element).Image;
        asset.Transform = [1, 0, 0, 1, 85, 25];
        var paper = Picture(board, Page, true);
        DrawingObject[] objects = [behindOne, one, two, image, paper];
        Assert.Same(two.Stroke, Assert.Single(BoardPdfLayers.MergedInk(objects, Page)));
        one.Stroke.ShapeSource = two.Stroke.ShapeSource = new ShapeSource(Guid.NewGuid(), "test", "{}");
        Assert.Equal(3, BoardPdfLayers.MergedInk(objects, Page).Count);
        asset.Opacity = 0;
        Assert.Empty(BoardPdfLayers.MergedInk(objects, Page));
    }

    [Fact]
    public void InterleavedGroupsRespectProviderLayerAndRemainingRoom()
    {
        var one = Mark(new Rect(10, 10, 18, 18));
        var two = Mark(new Rect(80, 10, 88, 18));
        var other = Mark(new Rect(50, 10, 58, 18));
        var cover = Picture(new BoardService(), new Rect(10, 10, 15, 18));
        var shape = new ShapeSource(Guid.NewGuid(), "first", "{}");
        one.Stroke.ShapeSource = two.Stroke.ShapeSource = shape;
        var limited = BoardPdfLayers.MergedInk(new[] { one, other, two }, Page, maxStrokes: 2);
        Assert.True(limited.SetEquals(new[] { one.Stroke, two.Stroke }));
        one.Stroke.InkLayerIndex = 1;
        Assert.Same(one.Stroke, Assert.Single(BoardPdfLayers.MergedInk(new[] { one, cover, two }, Page)));
        one.Stroke.InkLayerIndex = 0;
        two.Stroke.ShapeSource = shape with { Provider = "second" };
        Assert.Same(one.Stroke, Assert.Single(BoardPdfLayers.MergedInk(new[] { one, cover, two }, Page)));
    }

    [Fact]
    public void LongInterleavedChainsNeverLeavePartialShapesOrUnnecessarilyFixForegroundInk()
    {
        var board = new BoardService();
        DrawingObject At(int i) => Mark(new Rect(i * 20, 14, i * 20 + 9, 26));
        var objects = new List<DrawingObject>();
        var pairs = Enumerable.Range(0, 8).Select(i =>
        {
            var a = At(i);
            var b = At(i + 1);
            a.Stroke.ShapeSource = b.Stroke.ShapeSource = new ShapeSource(Guid.NewGuid(), "custom", "{}");
            return (a, b);
        }).ToArray();
        objects.AddRange(pairs.Select(pair => pair.a));
        objects.Add(Picture(board, new Rect(6, 10, 14, 25)));
        objects.AddRange(pairs.Select(pair => pair.b));
        var above = At(0);
        objects.Add(above);
        var merged = BoardPdfLayers.MergedInk(objects, Page);
        Assert.DoesNotContain(above.Stroke, merged);
        foreach (var (a, b) in pairs)
        {
            Assert.Contains(a.Stroke, merged);
            Assert.Contains(b.Stroke, merged);
        }
    }

    [Fact]
    public void ReservesTheTopStrokesWhenOnlySomeInkFits()
    {
        var a = Mark(new Rect(10, 40, 40, 60));
        var b = Mark(new Rect(60, 30, 82, 40));
        var c = Mark(new Rect(20, 36, 30, 50));
        DrawingObject[] items = [a, b, c];
        Assert.Same(a.Stroke, Assert.Single(BoardPdfLayers.MergedInk(items, Page, maxPoints: 4)));
        Assert.Same(a.Stroke, Assert.Single(BoardPdfLayers.MergedInk(items, Page, maxStrokes: 2)));
        Assert.Equal(20, a.Stroke.Points[^1].TimeMs);
        Assert.Equal(3, BoardPdfLayers.MergedInk(items, Rect.Empty).Count);
        Assert.Throws<OperationCanceledException>(() => BoardPdfLayers.MergedInk(items, Page, new CancellationToken(true)));
    }

    [Fact]
    public void DenseScenesNeverLiftInkAboveAnOverlappingFixedItem()
    {
        var board = new BoardService();
        var random = new Random(90661);
        foreach (int spread in new[] { 12, 180, 600 })
        for (int pass = 0; pass < 12; pass++)
        {
            var objects = new List<DrawingObject>();
            for (int i = 0; i < 180; i++)
            {
                float x = random.Next(spread) - spread / 2, y = random.Next(spread) - spread / 2;
                var box = new Rect(x, y, x + random.Next(2, 40), y + random.Next(2, 40));
                objects.Add(random.Next(6) == 0 ? Picture(board, box) : Mark(box));
            }
            var merged = BoardPdfLayers.MergedInk(objects, Page);
            var fixedBounds = new List<Rect>();
            for (int i = objects.Count - 1; i >= 0; i--)
            {
                var obj = objects[i];
                if (obj.Stroke is null) fixedBounds.Add(obj.Element.Bounds);
                else if (merged.Contains(obj.Stroke)) fixedBounds.Add(obj.Stroke.Bounds);
                else Assert.DoesNotContain(fixedBounds, obj.Stroke.Bounds.Intersects);
            }
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ReopeningAndSavingUncroppedSheetsNeverWritesAnEmptyCrop(bool legacyEmptyCrop, bool annotated)
    {
        string root = Directory.CreateTempSubdirectory("inkcanvas-sheet-crop-").FullName;
        try
        {
            string source = Path.Combine(root, "sheet.pdf");
            string saved = Path.Combine(root, "saved.pdf");
            var geometry = new PdfPageGeometry(0, 0, 284.625, 165, 0);
            using (var document = new PdfDocument())
            {
                var page = document.AddPage();
                page.Width = XUnit.FromPoint(geometry.Width);
                page.Height = XUnit.FromPoint(geometry.Height);
                if (legacyEmptyCrop) page.CropBox = new PdfRectangle(new XRect(0, 0, 0, 0));
                using (var g = XGraphics.FromPdfPage(page)) g.DrawRectangle(XBrushes.Black, 10, 10, 30, 40);
                if (annotated) PdfAnnotationFile.AddEditableInk(document, page,
                    new[] { Mark(new Rect(20, 20, 100, 40)).Stroke }, geometry, geometry, CancellationToken.None);
                document.Save(source);
            }
            var before = File.ReadAllBytes(source);
            using (var file = await PdfAnnotationFile.OpenAsync(source))
            {
                Assert.Equal(annotated ? 1 : 0, file.GetInk(0).Count);
                CheckSheet(file.RenderPath);
                await file.SaveAsync(saved, new Dictionary<int, IReadOnlyList<InkStroke>>());
            }
            Assert.Equal(before, File.ReadAllBytes(source));
            CheckSheet(saved);
            using var roundtrip = await PdfAnnotationFile.OpenAsync(saved);
            Assert.Empty(roundtrip.GetInk(0));
            Assert.Equal(geometry.DipWidth, roundtrip.Pages[0].DipWidth, 2);
            Assert.Equal(geometry.DipHeight, roundtrip.Pages[0].DipHeight, 2);
            void CheckSheet(string path)
            {
                using var pdf = PdfReader.Open(path, PdfDocumentOpenMode.Import);
                var sheet = pdf.Pages[0];
                Assert.False(sheet.Elements.ContainsKey("/CropBox"));
                Assert.Equal(geometry.Width, sheet.MediaBox.Width, 3);
                Assert.Equal(geometry.Height, sheet.MediaBox.Height, 3);
            }
        }
        finally { Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FixedPageInkRemainsVectorWithNoEditableCopy(bool highlighter)
    {
        using var stream = new MemoryStream();
        using (var document = new PdfDocument())
        {
            var page = document.AddPage();
            using (var graphics = XGraphics.FromPdfPage(page))
            {
                var stroke = new InkStroke(new() { BaseWidth = 8, IsHighlighter = highlighter,
                    Color = InkColor.Red, TaperKind = TaperKind.None });
                for (int i = 0; i < 522; i++) stroke.AddPoint(30 + i * .5f, 60, .5f, i);
                stroke.Complete();
                PdfAnnotationFile.DrawPageInk(graphics, stroke);
                Assert.Throws<OperationCanceledException>(() => PdfAnnotationFile.DrawPageInk(graphics, stroke, new CancellationToken(true)));
            }
            document.Save(stream, false);
        }
        stream.Position = 0;
        using var read = PdfReader.Open(stream, PdfDocumentOpenMode.Import);
        var output = read.Pages[0];
        Assert.Equal(0, output.Annotations.Count);
        var commands = System.Text.Encoding.ASCII.GetString(output.Contents.CreateSingleContent().Stream.UnfilteredValue);
        Assert.Contains(" l", commands);
        Assert.DoesNotContain(" Do", commands);
        Assert.Single(commands.Split('\n'), line => line.Trim() == "f");
    }
}
