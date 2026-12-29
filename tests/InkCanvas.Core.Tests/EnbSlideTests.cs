using System.IO.Compression;
using System.Numerics;
using System.Text.Json;
using System.Xml.Linq;
using InkCanvas.Core.Selection;
using InkCanvas.Features.Board;
using InkCanvas.Host.Contracts;
using InkCanvas.Ink;
using InkCanvas.Modules.FormatCompatibility;
using InkCanvas.Platform.Windows;
using Xunit;

namespace InkCanvas.Core.Tests;

public sealed class EnbSlideTests : IDisposable
{
    private sealed record Sheet(Guid Id, float[] Size, string Image);
    private sealed record Sample(float[] Viewport, Sheet[] Slides, float[][] InvalidSizes, float[][] ValidSizes);

    private readonly Sample _sample = JsonSerializer.Deserialize<Sample>(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Shared", "enb-slides.json")),
        new JsonSerializerOptions(JsonSerializerDefaults.Web));
    private readonly string _root = Directory.CreateTempSubdirectory("inkcanvas-slides-").FullName;
    private readonly EnbFormat _format = new();
    private readonly BoardService _board = new();
    private static readonly byte[] Pixel = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");

    private string FileName(string name) => Path.Combine(_root, name);
    private static Vector2 Size(float[] pair) => new(pair[0], pair[1]);
    private static BoardImageAsset Image(Sheet sheet) => new()
    {
        Width = sheet.Size[0], Height = sheet.Size[1], Data = Pixel, ContentType = "image/png",
        LayerOrder = 0, IsPageBackground = sheet.Image == "background",
    };

    private static BoardFormatPage Page(Sheet sheet) => new(sheet.Id, Matrix3x2.Identity, BoardBackground.White,
        1, [], sheet.Image == "none" ? Array.Empty<BoardImageAsset>() : new[] { Image(sheet) }) { SlideSize = Size(sheet.Size) };

    private void Import(params BoardFormatPage[] pages) =>
        _board.PrepareInterchangeBoard(pages.Select(page => page.ToBoardPage()).ToArray(), entireBoard: true)();

    [Fact]
    public async Task NativeRoundTripPreservesPaperIndependentOfViewAndNeverLocksAnOrdinaryPicture()
    {
        string input = FileName("source.enb"), native = FileName("edited.icink"), output = FileName("return.enb");
        await _format.WriteAsync(input, _sample.Slides.Select(Page).ToArray());
        var decoded = await _format.ReadAsync(input);
        Import(decoded.ToArray());
        Assert.Equal(3, _board.PageCount);
        foreach (var page in _board.Pages)
        {
            page.ViewCenter = Size(_sample.Viewport) / 2;
            page.ViewTransform = Matrix3x2.CreateScale(.67f) * Matrix3x2.CreateTranslation(19, 47);
        }
        await _board.SaveBoardAsync(native);
        using (var zip = ZipFile.OpenRead(native))
        using (var stream = zip.GetEntry("board.json")!.Open())
        using (var doc = JsonDocument.Parse(stream))
        {
            var root = doc.RootElement;
            Assert.Equal(4, root.GetProperty("Version").GetInt32());
            for (int i = 0; i < _sample.Slides.Length; i++)
            {
                var saved = root.GetProperty("Pages")[i];
                Assert.Equal(_sample.Slides[i].Id, saved.GetProperty("SlideId").GetGuid());
                Assert.Equal(_sample.Slides[i].Size, saved.GetProperty("SlideSize").Deserialize<float[]>());
                Assert.Equal(_sample.Viewport, saved.GetProperty("Viewport").Deserialize<float[]>());
                if (i == 0) Assert.True(saved.GetProperty("Images")[0].GetProperty("IsPageBackground").GetBoolean());
                if (i == 1) Assert.False(saved.GetProperty("Images")[0].TryGetProperty("IsPageBackground", out _));
            }
        }
        await _board.LoadBoardAsync(native);
        var captured = Enumerable.Range(0, _board.PageCount).Select(i => BoardFormatPage.Capture(_board.GetPageInfo(i))).ToArray();
        await _format.WriteAsync(output, captured);
        var restored = await _format.ReadAsync(output);
        using var archive = ZipFile.OpenRead(output);
        Assert.Single(archive.Entries, entry => entry.FullName.StartsWith("Resources/", StringComparison.Ordinal));
        for (int i = 0; i < _sample.Slides.Length; i++)
        {
            var sheet = _sample.Slides[i];
            Assert.Equal(sheet.Id, restored[i].Id);
            Assert.Equal(Size(sheet.Size), restored[i].SlideSize);
            using var stream = archive.GetEntry($"Slides/Slide_{i}.xml")!.Open();
            var slide = XElement.Load(stream);
            Assert.Equal(sheet.Image == "background" ? "ImageBrush" : "SolidColorBrush", slide.Element("Data")!.Element("BackgroundType")!.Value);
            Assert.Equal(sheet.Image == "picture" ? "1" : "0", slide.Element("Data")!.Element("ElementCount")!.Value);
            Assert.Equal(sheet.Image == "background", slide.Descendants("Res_BackgroundImage").Any());
            if (sheet.Image == "none") Assert.Empty(restored[i].Images);
            else
            {
                var image = Assert.Single(restored[i].Images);
                Assert.Equal(sheet.Image == "background", image.IsPageBackground);
                Assert.Equal(Size(sheet.Size), new Vector2(image.Width, image.Height));
                Assert.Equal(Pixel, image.Data);
            }
        }
    }

    [Fact]
    public void PortraitAndLandscapeSheetsFitOnOpenAndExportWithoutViewportCropping()
    {
        var viewport = Size(_sample.Viewport);
        _board.Current.ViewCenter = viewport / 2;
        Import(_sample.Slides.Select(Page).ToArray());
        var areas = _board.CaptureDocumentPages(true).Select(p => p.Area).ToArray();
        for (int i = 0; i < _sample.Slides.Length; i++)
        {
            var paper = Size(_sample.Slides[i].Size);
            var view = _board.Pages[i].ViewTransform;
            var top = Vector2.Transform(Vector2.Zero, view);
            var bottom = Vector2.Transform(paper, view);
            Assert.True(top.X >= -.001 && top.Y >= -.001);
            Assert.True(bottom.X <= viewport.X + .001 && bottom.Y <= viewport.Y + .001);
            Assert.InRange(Vector2.Distance((top + bottom) / 2, viewport / 2), 0, .001f);
            Assert.Equal(paper, new Vector2(areas[i].Width, areas[i].Height));
            Assert.Equal(viewport, _board.Pages[i].ViewCenter * 2);
        }
        var outside = Image(_sample.Slides[1]);
        outside.Left = -400;
        outside.Top = -80;
        outside.Width = outside.Height = 20;
        _board.AddImage(outside);
        var expanded = _board.CaptureDocumentPages(false).Select(p => p.Area).Single();
        Assert.True(expanded.Left < -400 && expanded.Top < -80);
        Assert.True(expanded.Right >= _sample.Slides[0].Size[0] && expanded.Bottom >= _sample.Slides[0].Size[1]);
        Assert.Equal(Size(_sample.Slides[0].Size), BoardFormatPage.Capture(_board.GetPageInfo(0)).SlideSize);
    }

    [Fact]
    public void BackgroundDrawsButSurvivesSelectionLassoEraseClearAndHistory()
    {
        Import(Page(_sample.Slides[0]));
        var ink = _board.Current;
        var paper = Assert.Single(_board.CurrentImages);
        var rendered = Assert.Single(ink.DrawingObjects).Element;
        Assert.True(rendered.IsPresent);
        Assert.True(rendered.IsPageBackground);
        ink.ViewTransform = Matrix3x2.Identity;
        ink.Tool = InkTool.Select;
        ink.SelectElement(rendered);
        Assert.False(ink.HasSelection);
        ink.SelectAll();
        Assert.False(ink.HasSelection);
        ink.InvertSelection();
        Assert.False(ink.HasSelection);
        static OverlayPointer Point(float x, float y) => new(450, x, y, .5f, 4, 4, OverlayPointerKind.Mouse, 0);
        void Draw(params OverlayPointer[] points)
        {
            ink.OnPointerDown(points[0]);
            foreach (var point in points.Skip(1)) ink.OnPointerMove(point);
            ink.OnPointerUp(points[^1]);
        }
        Draw(Point(100, 90), Point(100, 90));
        Assert.False(ink.HasSelection);
        ink.RequireFullRegionSelection = false;
        Draw(Point(10, 10), Point(320, 250));
        Assert.False(ink.HasSelection);
        ink.SelectionMode = InkSelectionMode.Lasso;
        OverlayPointer[] loop = [Point(5, 5), Point(350, 5), Point(350, 290), Point(5, 290), Point(5, 5)];
        Draw(loop);
        Assert.False(ink.HasSelection);
        ink.Tool = InkTool.Eraser;
        ink.EraserMode = InkEraserMode.Lasso;
        Draw(loop);
        ink.Clear();
        _board.RemoveImage(paper);
        Assert.False(_board.UpdateImage(paper, [1], "replacement"));
        Assert.Same(paper, Assert.Single(_board.CurrentImages));
        Assert.Empty(ink.SelectedElements);
        Assert.Equal(0, ink.History.UndoCount);

        var floating = Image(_sample.Slides[1]);
        Assert.True(_board.AddImage(floating));
        ink.SelectAll();
        Assert.Equal(floating.Id, Assert.Single(ink.SelectedElements).Id);
        Assert.False(ink.CanArrangeSelection(LayerAction.SendToBack));
        ink.Clear();
        Assert.Same(paper, Assert.Single(_board.CurrentImages));
        ink.Undo();
        Assert.Equal(2, _board.CurrentImages.Count);
        Assert.True(ink.DrawingObjects[0].Element.IsPageBackground);
        ink.Redo();
        Assert.Same(paper, Assert.Single(_board.CurrentImages));
    }

    [Fact]
    public void CopyRefreshesIdentityAndOrdinaryNewOrReplacedPagesDoNotInheritSlide()
    {
        var page = Page(_sample.Slides[0]);
        Import(page);
        Assert.True(_board.DuplicateCurrentPage());
        Assert.NotEqual(page.Id, _board.GetPageInfo(1).Slide.Id);
        Assert.Equal(page.SlideSize, _board.GetPageInfo(1).Slide.Size);
        Assert.True(Assert.Single(_board.CurrentImages).IsPageBackground);
        var secondId = _board.GetPageInfo(1).Slide.Id;
        Assert.True(_board.InsertPageAfterCurrent());
        Assert.Null(_board.GetPageInfo(2).Slide);
        Assert.Empty(_board.CurrentImages);
        _board.GoTo(0);
        _board.PrepareInterchangeBoard(new BoardInterchangePage[] { new([], [], Matrix3x2.Identity, BoardBackground.Green, 1) }, false)();
        Assert.Null(_board.GetPageInfo(0).Slide);
        Assert.Empty(_board.CurrentImages);
        Assert.Equal(secondId, _board.GetPageInfo(1).Slide.Id);
    }

    [Fact]
    public async Task AndroidLegacyMarkersRequireValidSlideAndExactGeometry()
    {
        string file = FileName("old.icink");
        var sheet = _sample.Slides[0];
        var pages = new[] { (id: sheet.Id.ToString(), left: 0f), (id: "", left: 0f), (id: Guid.NewGuid().ToString(), left: 2f) }
            .Select(row => new
            {
                AndroidEnbId = row.id, Viewport = sheet.Size,
                Images = new[] { new { Data = Pixel, Width = sheet.Size[0], Height = sheet.Size[1], Left = row.left, Top = 0f, LayerOrder = 0, AndroidBackground = true } },
            });
        await File.WriteAllTextAsync(file, JsonSerializer.Serialize(new { Format = "inkcanvas-board", Version = 4, Pages = pages }));
        await _board.LoadBoardAsync(file);
        Assert.True(Assert.Single(_board.GetPageInfo(0).Images).IsPageBackground);
        Assert.False(Assert.Single(_board.GetPageInfo(1).Images).IsPageBackground);
        Assert.False(Assert.Single(_board.GetPageInfo(2).Images).IsPageBackground);
        Assert.Null(_board.GetPageInfo(1).Slide);
        await _board.SaveBoardAsync(file);
        using var zip = ZipFile.OpenRead(file);
        using var reader = new StreamReader(zip.GetEntry("board.json")!.Open());
        var manifest = await reader.ReadToEndAsync();
        Assert.DoesNotContain("AndroidEnbId", manifest);
        Assert.DoesNotContain("AndroidBackground", manifest);
        Assert.Contains(sheet.Id.ToString(), manifest);
    }

    [Fact]
    public async Task NativeSheetWithMissingIdRestoresOnlyOneMarkedBitmapAndHonorsExplicitFalse()
    {
        string file = FileName("mixed.icink");
        var sheet = _sample.Slides[0];
        var pictures = new List<BoardImageAsset>();
        foreach (var change in new Action<BoardImageAsset>[] {
            x => x.IsPageBackground = false, x => x.LayerOrder = 3, x => x.ContentType = "image/svg+xml",
            x => x.ContentType = "IMAGE/PNG", x => x.Name = "Duplicate" })
        {
            var picture = Image(sheet);
            change(picture);
            pictures.Add(picture);
        }
        object[] pages =
        [
            new { SlideId = Guid.Empty, SlideSize = sheet.Size, Images = pictures },
            new { SlideSize = sheet.Size, Images = new[] { new { Data = Pixel, Width = sheet.Size[0], Height = sheet.Size[1],
                Top = 0, LayerOrder = 0, IsPageBackground = true } } },
            new { AndroidEnbId = sheet.Id, Viewport = sheet.Size, Images = new[] { new { Data = Pixel, Width = sheet.Size[0],
                Height = sheet.Size[1], Top = 0, Left = 0, LayerOrder = 0, IsPageBackground = false, AndroidBackground = true } } },
            new { AndroidEnbId = sheet.Id, Viewport = sheet.Size, SlideSize = new[] { 0f, 100f }, Images = pictures }
        ];
        await File.WriteAllTextAsync(file, JsonSerializer.Serialize(new { Format = "inkcanvas-board", Version = 4, Pages = pages }));
        await _board.LoadBoardAsync(file);
        var first = _board.GetPageInfo(0);
        Assert.Equal(Size(sheet.Size), first.Slide.Size);
        Assert.NotEqual(Guid.Empty, first.Slide.Id);
        Assert.Equal(pictures[3].Id, first.Images[0].Id);
        Assert.Same(first.Images[0], Assert.Single(first.Images, image => image.IsPageBackground));
        Assert.Equal(new[] { 3, 0, 1, 2, 4 }.Select(i => pictures[i].Id), first.Images.Select(x => x.Id));
        Assert.Equal(Size(sheet.Size), _board.GetPageInfo(1).Slide.Size);
        Assert.NotEqual(first.Slide.Id, _board.GetPageInfo(1).Slide.Id);
        Assert.Equal(sheet.Id, _board.GetPageInfo(2).Slide.Id);
        Assert.Null(_board.GetPageInfo(3).Slide);
        for (int i = 1; i < pages.Length; i++) Assert.DoesNotContain(_board.GetPageInfo(i).Images, x => x.IsPageBackground);
        await _board.SaveBoardAsync(file);
        await _board.LoadBoardAsync(file);
        Assert.Equal(first.Slide, _board.GetPageInfo(0).Slide);
        Assert.Equal(pictures[3].Id, Assert.Single(_board.GetPageInfo(0).Images, x => x.IsPageBackground).Id);
    }

    [Fact]
    public async Task EqualLayerOrderDoesNotPromoteTheFirstPictureOrHideBackgroundBehindAPicture()
    {
        string file = FileName("tie.enb");
        var sheet = _sample.Slides[0];
        var ordinary = Image(sheet);
        ordinary.IsPageBackground = false;
        var page = Page(sheet) with { Images = new[] { ordinary, Image(sheet), Image(sheet) } };
        await _format.WriteAsync(file, new[] { page });
        var images = Assert.Single(await _format.ReadAsync(file)).Images;
        Assert.Equal(3, images.Count);
        Assert.Same(images[0], Assert.Single(images, image => image.IsPageBackground));
        Assert.False(ordinary.IsPageBackground);
    }

    [Fact]
    public async Task InvalidBoundsOrModifiedGeometryNeverChangeTheSourceOrPromoteAPicture()
    {
        var page = Page(_sample.Slides[0]);
        foreach (var size in _sample.ValidSizes) Assert.True(BoardSlide.ValidSize(Size(size)));
        foreach (var size in _sample.InvalidSizes)
        {
            var invalid = page with { SlideSize = Size(size) };
            Import(invalid);
            Assert.Null(_board.GetPageInfo(0).Slide);
            Assert.False(Assert.Single(_board.CurrentImages).IsPageBackground);
            Assert.True(Assert.Single(page.Images).IsPageBackground);
        }
        string target = FileName("existing.enb");
        await File.WriteAllTextAsync(target, "original");
        await Assert.ThrowsAsync<InvalidDataException>(() => _format.WriteAsync(target, new[] { page with { SlideSize = new(float.NaN, 30) } }));
        Assert.Equal("original", await File.ReadAllTextAsync(target));
        foreach (var change in new Action<BoardImageAsset>[] {
            x => x.Left = 1, x => x.Top = .5f, x => x.Width -= 1, x => x.Height -= 2, x => x.Opacity = .9f,
            x => x.LayerOrder = 1, x => x.LayerOrder = null, x => x.LayerOrder = -1,
            x => x.Transform = [1, 0, 0, 1, 2, 0], x => x.Transform = [1, 0] })
        {
            var adjusted = Page(_sample.Slides[0]);
            change(Assert.Single(adjusted.Images));
            Import(adjusted);
            Assert.False(Assert.Single(_board.CurrentImages).IsPageBackground);
            await _format.WriteAsync(target, new[] { adjusted });
            var returned = Assert.Single(await _format.ReadAsync(target));
            Assert.False(Assert.Single(returned.Images).IsPageBackground);
        }
    }

    public void Dispose()
    {
        foreach (var controller in _board.Pages) controller.Dispose();
        Directory.Delete(_root, true);
    }
}
