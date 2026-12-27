using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using InkCanvas.Extensions;
using Xunit;
using WpfCanvas = System.Windows.Controls.InkCanvas;

namespace InkCanvas.LegacyImport.Tests;

public sealed class ImportTests : IDisposable
{
    private const string Id = "inkcanvas.legacy-import";
    private readonly string _dir = Directory.CreateTempSubdirectory("legacy-import-test-").FullName;
    private readonly PluginManager _manager;
    public ImportTests()
    {
        _manager = new PluginManager(Path.Combine(AppContext.BaseDirectory, "PluginHost", "InkCanvas.PluginHost.exe"), _dir);
        _manager.Discover(Path.Combine(AppContext.BaseDirectory, "Packages"));
    }

    [Fact]
    public async Task ColdStartOpensEnabledImporterBeforeWorkerHandshakeCompletes()
    {
        string source = Path.Combine(_dir, "启动文稿.ICSTK"), output = Path.Combine(_dir, "opened.icink");
        OnSta(() => { using var file = File.Create(source); MakeInk().Save(file); });
        var original = File.ReadAllBytes(source);
        Assert.Empty(_manager.GetImportExtensions(includeStarting: true));
        var startup = _manager.StartEnabledAsync(new HashSet<string> { Id });
        Assert.Equal(new[] { ".icart", ".icstk", ".isf" }, _manager.GetImportExtensions(includeStarting: true).Order());
        await _manager.ConvertFileAsync(source, output);
        await startup;
        using var doc = JsonDocument.Parse(File.ReadAllBytes(output));
        Assert.Single(doc.RootElement.GetProperty("Pages")[0].GetProperty("Strokes").EnumerateArray());
        Assert.Equal(original, File.ReadAllBytes(source));
        await _manager.SetEnabledAsync(Id, false);
        Assert.Empty(_manager.GetImportExtensions(includeStarting: true));
    }

    [Theory]
    [InlineData(".isf")]
    [InlineData(".icstk")]
    public async Task OpensRealIsfAfterRejectedFile(string extension)
    {
        string source = Path.Combine(_dir, "墨迹" + extension), output = Path.Combine(_dir, "out.icink");
        Assert.Empty(_manager.ImportExtensions);
        await _manager.SetEnabledAsync(Id, true);
        Assert.Contains(extension, _manager.ImportExtensions);
        File.WriteAllText(source, "invalid");
        await Assert.ThrowsAsync<InvalidDataException>(() => _manager.ConvertFileAsync(source, output));
        Assert.False(File.Exists(output));
        OnSta(() => { using var file = File.Create(source); MakeInk().Save(file); });
        await _manager.ConvertFileAsync(source, output);
        using var doc = JsonDocument.Parse(File.ReadAllBytes(output));
        var stroke = doc.RootElement.GetProperty("Pages")[0].GetProperty("Strokes")[0];
        Assert.Equal(0xff0000ffu, stroke.GetProperty("Color").GetUInt32());
        Assert.True(stroke.GetProperty("Highlighter").GetBoolean());
        var point = stroke.GetProperty("Points")[1];
        Assert.InRange(point[0].GetDouble(), 39.95, 40.05);
        Assert.InRange(point[2].GetDouble(), .7, .8);
        Assert.Equal(8, point.GetArrayLength());
        Assert.Equal(1, point[7].GetInt32());
        await _manager.SetEnabledAsync(Id, false);
        Assert.Empty(_manager.ImportExtensions);
    }

    [Fact]
    public async Task OpensArchiveWrittenWithWpfCanvasAndOnlyUsesBundledMedia()
    {
        string path = Path.Combine(_dir, "备课.icart"), output = Path.Combine(_dir, "out.icink");
        byte[] png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADElEQVR4nGP4z8AAAAMBAQDJ/pLvAAAAAElFTkSuQmCC");
        byte[] video = { 3, 1, 4 }; // Preservation of source bytes, independent of installed video codecs.
        OnSta(() =>
        {
            string pathPng = Path.Combine(_dir, "figure one.png");
            File.WriteAllBytes(pathPng, png);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(pathPng);
            bitmap.EndInit();
            var board = new WpfCanvas { Strokes = MakeInk() };
            var image = new Image { Source = bitmap, Width = 64, Height = 32 };
            var group = new TransformGroup();
            group.Children.Add(new ScaleTransform(2, 2));
            group.Children.Add(new TranslateTransform(10, 20));
            image.RenderTransform = group;
            WpfCanvas.SetLeft(image, 5);
            board.Children.Add(image);
            board.Children.Add(new MediaElement { Source = new Uri(Path.Combine(_dir, "clip.mp4")),
                LoadedBehavior = MediaState.Manual, Width = 256, Height = 256 });
            using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
            using (var s = archive.CreateEntry("strokes.icstk").Open()) board.Strokes.Save(s);
            using (var s = archive.CreateEntry("elements.xaml").Open()) XamlWriter.Save(board, s);
            using (var s = archive.CreateEntry("File Dependency/figure one.png").Open()) s.Write(png);
            using (var s = archive.CreateEntry("File Dependency/clip.mp4").Open()) s.Write(video);
            File.Delete(pathPng);
        });
        await _manager.SetEnabledAsync(Id, true);
        await _manager.ConvertFileAsync(path, output);
        using var doc = JsonDocument.Parse(File.ReadAllBytes(output));
        var page = doc.RootElement.GetProperty("Pages")[0];
        Assert.Single(page.GetProperty("Strokes").EnumerateArray());
        var image = page.GetProperty("Images")[0];
        Assert.Equal(png, image.GetProperty("Data").GetBytesFromBase64());
        Assert.Equal(5, image.GetProperty("Left").GetDouble());
        Assert.Equal(new double[] { 2, 0, 0, 2, 5, 20 },
            image.GetProperty("Transform").EnumerateArray().Select(x => x.GetDouble()).ToArray());
        Assert.Equal(video, page.GetProperty("Media")[0].GetProperty("Data").GetBytesFromBase64());

        using (var archive = ZipFile.Open(path, ZipArchiveMode.Update))
            archive.GetEntry("File Dependency/clip.mp4")!.Delete();
        string failed = Path.Combine(_dir, "missing.icink");
        await Assert.ThrowsAsync<InvalidDataException>(() => _manager.ConvertFileAsync(path, failed));
        Assert.False(File.Exists(failed));
    }

    [Fact]
    public async Task ImportsRotatedChiselTipPressurePolicyAndTiltFromRealIsf()
    {
        string path = Path.Combine(_dir, "笔尖.isf"), output = Path.Combine(_dir, "nib.icink");
        OnSta(() =>
        {
            var description = new StylusPointDescription(new[]
            {
                new StylusPointPropertyInfo(StylusPointProperties.X), new StylusPointPropertyInfo(StylusPointProperties.Y),
                new StylusPointPropertyInfo(StylusPointProperties.NormalPressure),
                new StylusPointPropertyInfo(StylusPointProperties.XTiltOrientation),
                new StylusPointPropertyInfo(StylusPointProperties.YTiltOrientation)
            });
            var points = new StylusPointCollection(description)
            {
                new StylusPoint(1, 2, .3f, description, new[] { 150, 3300 }),
                new StylusPoint(5, 10, .8f, description, new[] { 200, 3500 })
            };
            var transform = Matrix.Identity;
            transform.Rotate(30);
            var stroke = new Stroke(points) { DrawingAttributes = new DrawingAttributes
                { Width = 3, Height = 12, StylusTipTransform = transform, IgnorePressure = true } };
            using var stream = File.Create(path);
            new StrokeCollection { stroke }.Save(stream);
        });
        await _manager.SetEnabledAsync(Id, true);
        await _manager.ConvertFileAsync(path, output);
        using var doc = JsonDocument.Parse(File.ReadAllBytes(output));
        var ink = doc.RootElement.GetProperty("Pages")[0].GetProperty("Strokes")[0];
        Assert.Equal(1, ink.GetProperty("Nib").GetInt32());
        Assert.InRange(ink.GetProperty("Width").GetDouble(), 11.95, 12.05);
        Assert.InRange(ink.GetProperty("NibRotation").GetDouble(), 2.87, 2.89);
        var point = ink.GetProperty("Points")[0];
        Assert.InRange(point[3].GetDouble(), 11.95, 12.05);
        Assert.Equal(15, point[5].GetDouble());
        Assert.Equal(-30, point[6].GetDouble());
        Assert.Equal(0, point[7].GetInt32());
    }

    [Fact]
    public async Task ImportsBundledWpfTextAndRunsAsEditableObjectsBesideHandwriting()
    {
        string path = Path.Combine(_dir, "课堂.icart"), output = Path.Combine(_dir, "text.icink");
        OnSta(() =>
        {
            var board = new WpfCanvas { Strokes = MakeInk() };
            var block = new TextBlock
            {
                Foreground = Brushes.Navy, Background = Brushes.AliceBlue, FontSize = 24,
                Width = 300, Height = 110, TextAlignment = System.Windows.TextAlignment.Center,
                RenderTransform = new TranslateTransform(5, 8)
            };
            block.Inlines.Add(new System.Windows.Documents.Run("第一行 & 例题"));
            block.Inlines.Add(new System.Windows.Documents.LineBreak());
            block.Inlines.Add(new System.Windows.Documents.Bold(new System.Windows.Documents.Run("<第二行>")));
            WpfCanvas.SetLeft(block, 40);
            WpfCanvas.SetTop(block, 60);
            board.Children.Add(block);
            board.Children.Add(new TextBox { Text = "可编辑的教案", Width = 240, Height = 60 });
            using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
            using (var file = archive.CreateEntry("strokes.icstk").Open()) board.Strokes.Save(file);
            using (var file = archive.CreateEntry("elements.xaml").Open()) XamlWriter.Save(board, file);
        });
        await _manager.SetEnabledAsync(Id, true);
        await _manager.ConvertFileAsync(path, output);
        using var doc = JsonDocument.Parse(File.ReadAllBytes(output));
        var page = doc.RootElement.GetProperty("Pages")[0];
        var texts = page.GetProperty("TextObjects");
        Assert.Equal(2, texts.GetArrayLength());
        var block = texts[0];
        Assert.Equal("第一行 & 例题\n<第二行>", block.GetProperty("Content").GetString());
        Assert.Equal("center", block.GetProperty("Align").GetString());
        Assert.Equal("#FF000080", block.GetProperty("Color").GetString());
        Assert.Equal("#FFF0F8FF", block.GetProperty("BackgroundColor").GetString());
        Assert.Equal(40, block.GetProperty("Left").GetDouble());
        Assert.Equal(24, block.GetProperty("FontSize").GetDouble());
        Assert.Equal(5, block.GetProperty("Transform")[4].GetDouble());
        Assert.Equal("可编辑的教案", texts[1].GetProperty("Content").GetString());
        Assert.True(page.GetProperty("Strokes")[0].GetProperty("LayerOrder").GetInt32() > texts[1].GetProperty("LayerOrder").GetInt32());
    }

    [Theory]
    [InlineData("<TextBlock><InlineUIContainer><Image Source='file:///unused.png'/></InlineUIContainer></TextBlock>")]
    [InlineData("<TextBox Text='1' Width='Infinity'/>")]
    public async Task DoesNotMaterializeArbitraryXamlOrInvalidTextLayouts(string fragment)
    {
        string path = Path.Combine(_dir, "unsupported.icart"), output = Path.Combine(_dir, "unsupported.icink");
        using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
        using (var writer = new StreamWriter(archive.CreateEntry("elements.xaml").Open()))
            writer.Write($"<InkCanvas xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>{fragment}</InkCanvas>");
        await _manager.SetEnabledAsync(Id, true);
        await Assert.ThrowsAsync<InvalidDataException>(() => _manager.ConvertFileAsync(path, output));
        Assert.False(File.Exists(output));
    }

    private static StrokeCollection MakeInk()
    {
        var points = new StylusPointCollection { new StylusPoint(1, 2, .25f), new StylusPoint(40, 50, .75f) };
        return new StrokeCollection { new Stroke(points) { DrawingAttributes = new DrawingAttributes
            { Color = Colors.Blue, Width = 8, IsHighlighter = true } } };
    }

    private static void OnSta(Action action)
    {
        Exception error = null;
        var thread = new Thread(() => { try { action(); } catch (Exception ex) { error = ex; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start(); thread.Join();
        if (error is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
    }

    public void Dispose() { _manager.Dispose(); Directory.Delete(_dir, true); }
}
