using System.IO.Compression;
using System.Numerics;
using System.Text;
using InkCanvas.Core.Ink;
using InkCanvas.Extensibility;
using InkCanvas.Features.Board;
using InkCanvas.Host.Contracts;
using InkCanvas.Modules.FormatCompatibility;
using Xunit;

namespace InkCanvas.Core.Tests;

public sealed class EnbFormatTests
{
    private static readonly byte[] TinyPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+/m2sAAAAASUVORK5CYII=");

    [Fact]
    public async Task EnbRoundTripRetainsPagesStrokesPressureBackgroundsAndImages()
    {
        string path = Path.Combine(Path.GetTempPath(), $"enb-roundtrip-{Guid.NewGuid():N}.enb");
        try
        {
            var penStroke = new InkStroke(new StrokeAttributes
            {
                Color = InkColor.FromPackedArgb(0xFFFF1100),
                BaseWidth = 5f,
                TaperKind = TaperKind.None,
                IsHighlighter = false,
            }) { LayerOrder = 1 };
            penStroke.RestorePoints(new InkPoint[]
            {
                new(10, 20, 0.25f, 5f, 0, hasPressure: true),
                new(50, 80, 0.75f, 5f, 1, hasPressure: true),
                new(100, 120, 0.5f, 5f, 2, hasPressure: true),
            });
            penStroke.Complete();

            var highlighter = new InkStroke(new StrokeAttributes
            {
                Color = InkColor.FromPackedArgb(0xFFFFC511),
                BaseWidth = 14f,
                TaperKind = TaperKind.None,
                IsHighlighter = true,
                HighlighterAlpha = 110,
            }) { LayerOrder = 2 };
            highlighter.RestorePoints(new InkPoint[]
            {
                new(20, 40, 0.5f, 14f, 0, hasPressure: true),
                new(140, 40, 0.5f, 14f, 1, hasPressure: true),
            });
            highlighter.Complete();

            var image1 = new BoardImageAsset
            {
                Name = "a.png",
                ContentType = "image/png",
                Data = TinyPng,
                Left = 10,
                Top = 20,
                Width = 120,
                Height = 80,
                Transform = [0, 1, -1, 0, 30, 40],
                LayerOrder = 3,
            };
            var image2 = new BoardImageAsset
            {
                Name = "b.png",
                ContentType = "image/png",
                Data = TinyPng,
                Left = 200,
                Top = 100,
                Width = 60,
                Height = 60,
                LayerOrder = 4,
            };

            var pages = new BoardFormatPage[]
            {
                new(Guid.NewGuid(), Matrix3x2.Identity, BoardBackground.Green, 1, new[] { penStroke, highlighter }, new[] { image1, image2 }),
                new(Guid.NewGuid(), Matrix3x2.Identity, BoardBackground.Black, 1, Array.Empty<InkStroke>(), Array.Empty<BoardImageAsset>()),
                new(Guid.NewGuid(), Matrix3x2.Identity, BoardBackground.Cream, 1, Array.Empty<InkStroke>(), Array.Empty<BoardImageAsset>()),
                new(Guid.NewGuid(), Matrix3x2.Identity, BoardBackground.White, 1, Array.Empty<InkStroke>(), Array.Empty<BoardImageAsset>()),
            };

            var format = new EnbFormat();
            await format.WriteAsync(path, pages);

            using (var zip = ZipFile.OpenRead(path))
            {
                var resourceEntries = zip.Entries.Where(e => e.FullName.StartsWith("Resources/", StringComparison.OrdinalIgnoreCase)).ToArray();
                Assert.Single(resourceEntries);
                Assert.Contains(zip.Entries, e => e.FullName == "Board.xml");
                Assert.Contains(zip.Entries, e => e.FullName == "Config.xml");
                Assert.Contains(zip.Entries, e => e.FullName == "Document.xml");
                Assert.Contains(zip.Entries, e => e.FullName == "[Content_Types].xml");
            }

            var loaded = await format.ReadAsync(path);
            Assert.Equal(4, loaded.Count);
            Assert.Equal(pages[0].Id, loaded[0].Id);
            Assert.Equal(BoardBackground.Green, loaded[0].Background);
            Assert.Equal(BoardBackground.Black, loaded[1].Background);
            Assert.Equal(BoardBackground.Cream, loaded[2].Background);
            Assert.Equal(BoardBackground.White, loaded[3].Background);

            Assert.Equal(2, loaded[0].Strokes.Count);
            var loadedPen = loaded[0].Strokes[0];
            Assert.False(loadedPen.Attributes.IsHighlighter);
            Assert.Equal(InkColor.FromPackedArgb(0xFFFF1100), loadedPen.Attributes.EffectiveColor);
            Assert.Equal(5f, loadedPen.Attributes.BaseWidth);
            Assert.Equal(3, loadedPen.Count);
            Assert.Equal(0.25f, loadedPen.Points[0].Pressure, 3);
            Assert.Equal(0.75f, loadedPen.Points[1].Pressure, 3);
            Assert.Equal(new Vector2(100, 120), loadedPen.Points[2].Position);

            var loadedHighlighter = loaded[0].Strokes[1];
            Assert.True(loadedHighlighter.Attributes.IsHighlighter);
            Assert.Equal((byte)110, loadedHighlighter.Attributes.HighlighterAlpha);

            Assert.Equal(2, loaded[0].Images.Count);
            Assert.Equal(TinyPng, loaded[0].Images[0].Data);
            Assert.Equal(120f, loaded[0].Images[0].Width);
            Assert.Equal(80f, loaded[0].Images[0].Height);
            Assert.Equal(new float[] { 0, 1, -1, 0, 10, 50 }, loaded[0].Images[0].Transform);
            Assert.Equal(new float[] { 1, 0, 0, 1, 200, 100 }, loaded[0].Images[1].Transform);
            Assert.Empty(loaded[1].Strokes);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public async Task EnbReadsAllSeewoShapesAndSortsSlidesNumerically()
    {
        string path = Path.Combine(Path.GetTempPath(), $"enb-shapes-{Guid.NewGuid():N}.enb");
        try
        {
            var id0 = Guid.NewGuid();
            var id2 = Guid.NewGuid();
            var id10 = Guid.NewGuid();

            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                AddText(zip, "Board.xml", $"""
                    <Package Type="Board">
                      <Data>
                        <SlideCount>3</SlideCount>
                        <Slides>{id10};{id0};{id2};</Slides>
                      </Data>
                    </Package>
                    """);
                AddText(zip, "Config.xml", "<Package><Data /></Package>");
                AddText(zip, "Document.xml", "<Package Type=\"DocumentInfo\"><Data /></Package>");

                // Intentionally add Slide_10 before Slide_2 and Slide_0 to verify numeric sorting.
                AddText(zip, "Slides/Slide_10.xml", $"""
                    <Package Type="Slide">
                      <Data>
                        <Id>{id10}</Id>
                        <ElementCount>1</ElementCount>
                        <Width>1920</Width>
                        <Height>1080</Height>
                        <BackgroundType>SolidColorBrush</BackgroundType>
                        <BackgroundValue>#FF95C459</BackgroundValue>
                      </Data>
                      <Packages>
                        <Package Type="Ink">
                          <Data>
                            <Thickness>4</Thickness>
                            <ForegroundColor>#00FF00</ForegroundColor>
                            <Points>0,0,0.5;bad_token;10,10,0.8;</Points>
                            <InkType>HardPenStroke</InkType>
                            <StylusTipTransform>2.0,0.0,0.0,2.0,50.0,50.0</StylusTipTransform>
                          </Data>
                        </Package>
                      </Packages>
                    </Package>
                    """);

                AddText(zip, "Slides/Slide_2.xml", $"""
                    <Package Type="Slide">
                      <Data>
                        <Id>{id2}</Id>
                        <ElementCount>0</ElementCount>
                        <Width>1920</Width>
                        <Height>1080</Height>
                        <BackgroundType>ImageBrush</BackgroundType>
                        <Res_BackgroundImage>bg.png</Res_BackgroundImage>
                      </Data>
                    </Package>
                    """);

                AddText(zip, "Slides/Slide_0.xml", $"""
                    <Package Type="Slide">
                      <Data>
                        <Id>{id0}</Id>
                        <ElementCount>12</ElementCount>
                        <Width>1920</Width>
                        <Height>1080</Height>
                        <BackgroundType>SolidColorBrush</BackgroundType>
                        <BackgroundValue>#FFFFFF</BackgroundValue>
                      </Data>
                      <Packages>
                        <Package Type="Ink">
                          <Data>
                            <Thickness>3.0</Thickness>
                            <ForegroundColor>#FF000000</ForegroundColor>
                            <Points>10,20,0.4;30,40,0.6;</Points>
                            <InkType>BambooPenStroke</InkType>
                            <StylusTipTransform>1.0,0.0,0.0,1.0,0.0,0.0</StylusTipTransform>
                          </Data>
                        </Package>
                        <Package Type="StraightLine">
                          <Data>
                            <Thickness>3</Thickness>
                            <ForegroundColor>#FF336ED9</ForegroundColor>
                            <Points>0,0,0.5;100,0,0.5;</Points>
                          </Data>
                        </Package>
                        <Package Type="Arrow">
                          <Data>
                            <Thickness>4</Thickness>
                            <ForegroundColor>#FFFF1100</ForegroundColor>
                            <Points>0,50,0.5;200,50,0.5;</Points>
                          </Data>
                        </Package>
                        <Package Type="DottedLine">
                          <Data>
                            <Thickness>5</Thickness>
                            <ForegroundColor>#FF306D00</ForegroundColor>
                            <Points>0,100,0.5;100,100,0.5;</Points>
                          </Data>
                        </Package>
                        <Package Type="WavyLine">
                          <Data>
                            <Thickness>5</Thickness>
                            <ForegroundColor>#FFFF8B00</ForegroundColor>
                            <Points>0,150,0.5;100,150,0.5;</Points>
                          </Data>
                        </Package>
                        <Package Type="Rectangle">
                          <Data>
                            <Thickness>3</Thickness>
                            <ForegroundColor>#FF000000</ForegroundColor>
                            <BackgroundColor>#FF000000</BackgroundColor>
                            <Points>10,10;60,10;60,40;10,40;</Points>
                            <IsClosed>true</IsClosed>
                          </Data>
                        </Package>
                        <Package Type="Polygon">
                          <Data>
                            <Thickness>2</Thickness>
                            <ForegroundColor>#FF331EB5</ForegroundColor>
                            <BackgroundColor>#FF331EB5</BackgroundColor>
                            <Points>0,0;50,0;25,40;</Points>
                            <IsClosed>true</IsClosed>
                          </Data>
                        </Package>
                        <Package Type="IsoscelesTriangle">
                          <Data>
                            <Thickness>2</Thickness>
                            <ForegroundColor>#FF4FA0B7</ForegroundColor>
                            <BackgroundColor>#FF4FA0B7</BackgroundColor>
                            <Points>0,0;40,0;20,30;</Points>
                            <IsClosed>true</IsClosed>
                          </Data>
                        </Package>
                        <Package Type="Ellipse">
                          <Data>
                            <Thickness>2</Thickness>
                            <ForegroundColor>#FFFF1FCE</ForegroundColor>
                            <BackgroundColor>#FFFF1FCE</BackgroundColor>
                            <Transform>0,1,-1,0,100,200</Transform>
                            <StartPoint>0,0</StartPoint>
                            <EndPoint>80,40</EndPoint>
                          </Data>
                        </Package>
                        <Package Type="Picture">
                          <Data>
                            <Res_SourcePath>pic.png</Res_SourcePath>
                            <Transform>1,0,0,1,20,30</Transform>
                            <BitmapWidth>64</BitmapWidth>
                            <BitmapHeight>48</BitmapHeight>
                          </Data>
                        </Package>
                        <Package Type="RichText"><Data><Text>ignored</Text></Data></Package>
                        <Package Type="Media"><Data><Width>100</Width></Data></Package>
                      </Packages>
                    </Package>
                    """);

                AddBytes(zip, "Resources/bg.png", TinyPng);
                AddBytes(zip, "Resources/pic.png", TinyPng);
            }

            var format = new EnbFormat();
            var pages = await format.ReadAsync(path);

            Assert.Equal(3, pages.Count);
            Assert.Equal(id0, pages[0].Id);
            Assert.Equal(id2, pages[1].Id);
            Assert.Equal(id10, pages[2].Id);

            // Slide 0 checks: all supported shapes converted, unknown skipped, BackgroundColor never fills.
            Assert.Equal(BoardBackground.White, pages[0].Background);
            Assert.All(pages[0].Strokes, s => Assert.False(s.ShapeSource?.IsFill == true));
            Assert.True(pages[0].Strokes.Count >= 14);
            // Ink (order 1), StraightLine (2), Arrow (3 - 2 strokes), DottedLine (4 - 5+ strokes),
            // WavyLine (5), Rectangle (6), Polygon (7), IsoscelesTriangle (8), Ellipse (9).
            var arrowStrokes = pages[0].Strokes.Where(s => s.LayerOrder == 3).ToArray();
            Assert.Equal(2, arrowStrokes.Length);
            Assert.Equal(arrowStrokes[0].ShapeSource.GroupId, arrowStrokes[1].ShapeSource.GroupId);

            var rect = Assert.Single(pages[0].Strokes, s => s.LayerOrder == 6);
            Assert.Equal(5, rect.Count);
            Assert.Equal(rect.Points[0].Position, rect.Points[^1].Position);

            var ellipse = Assert.Single(pages[0].Strokes, s => s.LayerOrder == 9);
            Assert.Equal(ellipse.Points[0].Position, ellipse.Points[^1].Position);
            Assert.True(ellipse.Points[0].X < 100); // transformed by (0,1,-1,0,100,200)

            var pic = Assert.Single(pages[0].Images);
            Assert.Equal(64f, pic.Width);
            Assert.Equal(48f, pic.Height);
            Assert.Equal(new float[] { 1, 0, 0, 1, 20, 30 }, pic.Transform);

            // Slide 2: ImageBrush background loaded as bottom image asset.
            var bg = Assert.Single(pages[1].Images);
            Assert.Equal(1920f, bg.Width);
            Assert.Equal(1080f, bg.Height);
            Assert.Equal(0, bg.LayerOrder);

            // Slide 10: #95C459 maps to Green; StylusTipTransform ignored; malformed middle token recovered.
            Assert.Equal(BoardBackground.Green, pages[2].Background);
            var ink10 = Assert.Single(pages[2].Strokes);
            Assert.Equal(3, ink10.Count);
            Assert.Equal(ink10.Points[0].Position, ink10.Points[1].Position);
            Assert.Equal(new Vector2(10, 10), ink10.Points[2].Position);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public async Task EnbRejectsUnsafeXmlAndZipSlipEntries()
    {
        string dtdPath = Path.Combine(Path.GetTempPath(), $"enb-dtd-{Guid.NewGuid():N}.enb");
        string slipPath = Path.Combine(Path.GetTempPath(), $"enb-slip-{Guid.NewGuid():N}.enb");
        try
        {
            using (var zip = ZipFile.Open(dtdPath, ZipArchiveMode.Create))
            {
                AddText(zip, "Slides/Slide_0.xml", """
                    <!DOCTYPE Package [<!ENTITY xxe "boom">]>
                    <Package Type="Slide"><Data><Id>00000000-0000-0000-0000-000000000001</Id></Data></Package>
                    """);
            }
            var format = new EnbFormat();
            await Assert.ThrowsAsync<InvalidDataException>(() => format.ReadAsync(dtdPath));

            using (var zip = ZipFile.Open(slipPath, ZipArchiveMode.Create))
            {
                AddText(zip, "../../evil.xml", "<Package Type=\"Slide\"><Data /></Package>");
                AddText(zip, "Slides/Slide_0.xml", """
                    <Package Type="Slide">
                      <Data>
                        <Id>00000000-0000-0000-0000-000000000002</Id>
                        <Width>1920</Width>
                        <Height>1080</Height>
                        <BackgroundType>SolidColorBrush</BackgroundType>
                        <BackgroundValue>#FFFFFFFF</BackgroundValue>
                      </Data>
                      <Packages>
                        <Package Type="Ink">
                          <Data>
                            <Thickness>3</Thickness>
                            <ForegroundColor>#FF000000</ForegroundColor>
                            <Points>leading_bad;5,6,0.5;mid_bad;7,8,0.5;</Points>
                            <InkType>HardPenStroke</InkType>
                          </Data>
                        </Package>
                      </Packages>
                    </Package>
                    """);
            }
            var pages = await format.ReadAsync(slipPath);
            var page = Assert.Single(pages);
            var stroke = Assert.Single(page.Strokes);
            Assert.Equal(3, stroke.Count);
            Assert.Equal(new Vector2(5, 6), stroke.Points[0].Position);
            Assert.Equal(new Vector2(5, 6), stroke.Points[1].Position);
            Assert.Equal(new Vector2(7, 8), stroke.Points[2].Position);
        }
        finally
        {
            if (File.Exists(dtdPath)) File.Delete(dtdPath);
            if (File.Exists(slipPath)) File.Delete(slipPath);
        }
    }

    [Fact]
    public void FormatCompatibilityModuleExportsBothUInkAndEnb()
    {
        var context = new FakeModuleContext();
        var module = new FormatCompatibilityModule();
        module.Start(context);

        var single = context.GetExport<IBoardFormatExtension>();
        Assert.NotNull(single);
        Assert.Equal(".uink", single.Extension);

        var catalog = context.GetExport<IBoardFormatCatalog>();
        Assert.NotNull(catalog);
        Assert.Equal([".uink", ".enb"], catalog.Formats.Select(f => f.Extension).ToArray());
    }

    private static void AddText(ZipArchive zip, string entryName, string content)
    {
        var entry = zip.CreateEntry(entryName);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        writer.Write(content);
    }

    private static void AddBytes(ZipArchive zip, string entryName, byte[] data)
    {
        var entry = zip.CreateEntry(entryName);
        using var stream = entry.Open();
        stream.Write(data);
    }

    private sealed class FakeModuleContext : IModuleContext
    {
        private readonly Dictionary<Type, object> _exports = new();
        public T GetService<T>() where T : class => throw new NotSupportedException();
        public void Export<T>(T service) where T : class => _exports[typeof(T)] = service;
        public T GetExport<T>() where T : class => _exports.TryGetValue(typeof(T), out var value) ? (T)value : null;
        public void RegisterCleanup(Action cleanup) { }
        public Action Protect(Action callback) => callback;
    }
}
