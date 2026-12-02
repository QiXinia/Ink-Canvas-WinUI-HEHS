using System.Numerics;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Shapes;
using InkCanvas.Features.Board;
using InkCanvas.Host.Contracts;
using InkCanvas.Modules.FormatCompatibility;
using InkCanvas.Modules.Visualizer;
using Xunit;

namespace InkCanvas.Core.Tests;

public sealed class FeatureIntegrationTests
{
    [Fact]
    public async Task UInkRoundTripRetainsPageLayerWidthsAndImageTransform()
    {
        string path = Path.GetTempFileName();
        try
        {
            var view = Matrix3x2.CreateScale(1.5f) * Matrix3x2.CreateTranslation(43, -20);
            var stroke = new InkStroke(new() { IsHighlighter = true, HighlighterAlpha = 110, Color = InkColor.Red })
                { InkLayerIndex = 2 };
            stroke.RestorePoints([new(90, 80, .5f, 10, 0), new(30, 85, .5f, 21, 4), new(40, 130, .5f, 8, 15)]);
            stroke.Complete();
            byte[] png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+/m2sAAAAASUVORK5CYII=");
            var image = new BoardImageAsset { ContentType = "image/png", Data = png, Left = 8, Top = 15, Width = 120,
                Height = 80, Transform = [0, 1, -1, 0, 20, 30], Opacity = .5f };
            var page = new BoardFormatPage(Guid.NewGuid(), view, BoardBackground.Grid, 3, [stroke], [image]);
            var blank = new BoardFormatPage(Guid.NewGuid(), Matrix3x2.Identity, BoardBackground.Black, 1, [], []);
            var format = new UInkFormat();
            await format.WriteAsync(path, [page, blank]);
            var bytes = await File.ReadAllBytesAsync(path);
            Assert.Equal(new byte[] { 0x97, 0xcd, 0, 0, 0xcd, 0, 11, 0xd9, 36 }, bytes[..9]);
            var loaded = await format.ReadAsync(path);
            Assert.Equal(2, loaded.Count);
            Assert.Equal(page.Id, loaded[0].Id);
            Assert.Equal(page.View, loaded[0].View);
            Assert.Equal(page.Background, loaded[0].Background);
            Assert.Equal(3, loaded[0].LayerCount);
            var imported = Assert.Single(loaded[0].Strokes);
            Assert.Equal(2, imported.InkLayerIndex);
            Assert.Equal(stroke.Attributes.EffectiveColor, imported.Attributes.EffectiveColor);
            Assert.Equal(stroke.Points.Select(p => (p.Position, p.Width)), imported.Points.Select(p => (p.Position, p.Width)));
            var importedImage = Assert.Single(loaded[0].Images);
            Assert.Equal(png, importedImage.Data);
            Assert.Equal(new float[] { 0, 1, -1, 0, 5, 38 }, importedImage.Transform);
            Assert.Equal(.5f, importedImage.Opacity);
            Assert.Empty(loaded[1].Strokes);
        }
        finally { File.Delete(path); File.Delete(path + ".extra"); }
    }

    [Fact]
    public async Task PublicUInkSamplesAgreeOnVisiblePagesAndRecoverPartialTails()
    {
        string root = Environment.GetEnvironmentVariable("INKCANVAS_UINK_FIXTURES");
        if (string.IsNullOrEmpty(root)) return;
        var format = new UInkFormat();
        var core = await format.ReadAsync(Path.Combine(root, "core-pages.uink"));
        Assert.Equal(3, core.Count);
        Assert.Empty(core[^1].Strokes);
        Assert.True(core.Sum(page => page.Strokes.Count) >= 8);
        var append = await format.ReadAsync(Path.Combine(root, "core-page-append.uink"));
        Assert.Equal(3, append.Count);
        Assert.All(append, page => Assert.NotEmpty(page.Strokes));
        Assert.Single(append[1].Strokes);
        Assert.Equal(3, append[2].Strokes.Count);
        var media = Assert.Single(await format.ReadAsync(Path.Combine(root, "standard-media.uink")));
        Assert.Equal(3, media.Images.Count);
        Assert.Equal(160, media.Images[0].Height);
        Assert.Equal(80, media.Images[0].Top);
        var shapes = Assert.Single(await format.ReadAsync(Path.Combine(root, "standard-shape-object.uink")));
        Assert.Contains(shapes.Strokes.GroupBy(stroke => stroke.ShapeSource?.GroupId), group => group.Key != null && group.Count() >= 4);
        foreach (var name in new[] { "truncated-tail", "corrupt-middle", "future-minor", "basic-appearance" })
            Assert.NotEmpty((await format.ReadAsync(Path.Combine(root, name + ".uink"))).SelectMany(page => page.Strokes));
    }

    [Fact]
    public async Task UInkKeepsShapePartsTogetherAndRingHolesOpen()
    {
        string path = Path.GetTempFileName();
        try
        {
            var ring = ShapeDefinition.FromBounds(ShapeKind.RoundedRectangleRing, new(100, 100), new(240, 220), [])
                with { FillColor = InkColor.Red.PackedArgb };
            var strokes = ring.Generate(new(), Guid.NewGuid());
            var page = new BoardFormatPage(Guid.NewGuid(), Matrix3x2.Identity, BoardBackground.White, 1, strokes, []);
            var format = new UInkFormat();
            await format.WriteAsync(path, [page]);
            var output = Assert.Single(await format.ReadAsync(path));
            Assert.Single(output.Strokes.Select(stroke => stroke.ShapeSource.GroupId).Distinct());
            var fill = Assert.Single(output.Strokes, stroke => stroke.ShapeSource.IsFill);
            Assert.True(fill.DistanceTo(new(170, 160)) > 0);
            Assert.Equal(0f, fill.DistanceTo(new(103, 160)));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void TeachingOptionsRegenerateEditableNumberLinesAndConicGuides()
    {
        var board = new StrokeAttributes();
        var numberLine = ShapeDefinition.FromBounds(ShapeKind.NumberLine, new(20, 100), new(240, 100), [])
            with { NumberLine = new(true, true, false, true) };
        Assert.Equal(6, numberLine.ControlPoints().Length);
        var moved = numberLine.MoveControlPoint(2, new(88, 114));
        Assert.Equal(88f, moved.ControlPoints()[2].X, 2);
        Assert.Contains(moved.Generate(board, Guid.NewGuid()), stroke => stroke.Count == 1 && stroke.Bounds.Center.Y < 100);

        var ellipse = ShapeDefinition.FromBounds(ShapeKind.EllipseWithFoci, new(0, 0), new(240, 140), []);
        int plain = ellipse.Generate(board, Guid.NewGuid()).Count;
        ellipse = ellipse with { Guides = TeachingGuides.Axis | TeachingGuides.Directrix | TeachingGuides.LatusRectum };
        Assert.True(ellipse.Generate(board, Guid.NewGuid()).Count > plain + 3);
        var cone = ShapeDefinition.FromBounds(ShapeKind.Cone, new(0, 0), new(240, 140), []) with { Guides = TeachingGuides.AxialSection };
        Assert.Contains(cone.Generate(board, Guid.NewGuid()), stroke => stroke.ShapeSource.IsFill && stroke.Count == 3);
    }

    [Fact]
    public void PaperDetectionAndPerspectiveCorrectionWorkWithoutACamera()
    {
        const int width = 240, height = 200;
        var image = new ScanImage(width, height, new byte[width * height * 4]);
        var expected = new Vector2[] { new(45, 30), new(209, 46), new(191, 171), new(25, 156) };
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            var point = new Vector2(x, y);
            bool paper = true;
            for (int j = 0; j < 4; j++)
            {
                var edge = expected[(j + 1) % 4] - expected[j];
                var offset = point - expected[j];
                paper &= edge.X * offset.Y - edge.Y * offset.X >= 0;
            }
            int pixel = (y * width + x) * 4;
            byte gray = paper ? (byte)(x > 130 ? 180 : 228) : (byte)34;
            if (paper && y > 80 && y < 90 && x is > 60 and < 140) gray = 50;
            image.Pixels[pixel] = gray; image.Pixels[pixel + 1] = gray; image.Pixels[pixel + 2] = gray;
            image.Pixels[pixel + 3] = 255;
        }
        var corners = PaperScan.Detect(image);
        Assert.True(PaperScan.IsValid(corners));
        for (int i = 0; i < corners.Length; i++)
            Assert.InRange(Vector2.Distance(corners[i] * new Vector2(width - 1, height - 1), expected[i]), 0, 4);
        var projection = ScanProjection.FromCorners(expected);
        var normalizedCorners = PaperScan.FullImage;
        for (int i = 0; i < normalizedCorners.Length; i++)
            Assert.InRange(Vector2.Distance(expected[i], projection.ToSource(normalizedCorners[i])), 0, .001f);
        var annotation = new Vector2(.3f, .7f);
        Assert.InRange(Vector2.Distance(annotation, projection.FromSource(projection.ToSource(annotation))), 0, .0001f);
        var original = PaperScan.Render(image, corners, ScanLook.Original, 300, default);
        var enhanced = PaperScan.Render(image, corners, ScanLook.Monochrome, 300, default);
        Assert.Equal(original.Width, enhanced.Width);
        Assert.InRange(enhanced.Width, 164, 170);
        int paperPixel = ((enhanced.Height * 3 / 4) * enhanced.Width + enhanced.Width * 3 / 4) * 4;
        Assert.True(enhanced.Pixels[paperPixel] > original.Pixels[paperPixel] + 20);
        Assert.Equal(enhanced.Pixels[paperPixel], enhanced.Pixels[paperPixel + 2]);
    }
}
