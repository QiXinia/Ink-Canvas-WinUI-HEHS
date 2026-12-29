using System.Globalization;
using System.IO.Compression;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using InkCanvas.Core.Ink;
using InkCanvas.Features.Board;
using InkCanvas.Host.Contracts;

namespace InkCanvas.Modules.FormatCompatibility;

internal sealed partial class EnbFormat : IBoardFormatExtension
{
    private const int MaxPages = 1000;
    private const int MaxEntries = 4096;
    private const int MaxElementsPerPage = 100_000;
    private const int MaxStrokePoints = 250_000;
    private const int MaxPoints = 4_000_000;
    private const long MaxArchiveBytes = 128L * 1024 * 1024;
    private const long MaxUncompressedBytes = 256L * 1024 * 1024;
    private const int MaxXmlBytes = 32 * 1024 * 1024;
    private const int MaxImageBytes = 24 * 1024 * 1024;
    private const float DefaultSlideWidth = 1920f;
    private const float DefaultSlideHeight = 1080f;
    private const string ContentTypesNamespace = "http://schemas.openxmlformats.org/package/2006/content-types";
    private const string IdentityTransform = "1.0,0.0,0.0,1.0,0.0,0.0";

    private static readonly Regex SlidePathPattern = new(@"^Slides/Slide_(\d+)\.xml$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly XmlReaderSettings SafeXmlSettings = new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        MaxCharactersInDocument = MaxXmlBytes,
        MaxCharactersFromEntities = 0,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true,
    };

    public string Extension => ".enb";
    public string Label => "EasiNote ENB";
    public string CompanionSuffix => null;

    public Task<IReadOnlyList<BoardFormatPage>> ReadAsync(string path, CancellationToken token = default) =>
        Task.Run<IReadOnlyList<BoardFormatPage>>(() => Read(path, token), token);

    public Task WriteAsync(string path, IReadOnlyList<BoardFormatPage> pages, CancellationToken token = default) =>
        Task.Run(() => Write(path, pages, token), token);

    private static BoardFormatPage[] Read(string path, CancellationToken token)
    {
        var fileInfo = new FileInfo(path);
        if (!fileInfo.Exists || fileInfo.Length is <= 0 or > MaxArchiveBytes)
            throw new InvalidDataException("ENB 文件大小超出支持范围。");

        using var archive = ZipFile.OpenRead(path);
        if (archive.Entries.Count > MaxEntries)
            throw new InvalidDataException("ENB 压缩包条目数量超出支持范围。");

        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        var slideEntries = new List<(int Index, string Name, ZipArchiveEntry Entry)>();
        foreach (var entry in archive.Entries)
        {
            token.ThrowIfCancellationRequested();
            if (NormalizeZipPath(entry.FullName) is not { } normalized) continue;
            if (!entries.TryAdd(normalized, entry))
            {
                entries[normalized] = null;
                continue;
            }
            if (SlidePathPattern.Match(normalized) is { Success: true } match
                && int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int slideIndex))
            {
                slideEntries.Add((slideIndex, normalized, entry));
            }
        }

        // Remove duplicate-collided slide entries.
        slideEntries.RemoveAll(item => entries.GetValueOrDefault(item.Name) is null);
        slideEntries.Sort((a, b) => a.Index.CompareTo(b.Index));

        if (slideEntries.Count is 0 or > MaxPages)
            throw new InvalidDataException("ENB 文件没有可打开的页面，或页数超出支持范围。");

        long totalUncompressed = 0;
        var imageCache = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var fallbackSlideIds = ReadBoardSlideIds(entries, ref totalUncompressed, token);

        var pages = new List<BoardFormatPage>(slideEntries.Count);
        int pointBudget = MaxPoints;
        for (int i = 0; i < slideEntries.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var (_, _, slideEntry) = slideEntries[i];
            var package = LoadPackageXml(slideEntry, ref totalUncompressed, token);
            var data = ReadDataMap(package);

            var pageId = ParseGuid(data.GetValueOrDefault("Id"));
            if (pageId == Guid.Empty && i < fallbackSlideIds.Count) pageId = fallbackSlideIds[i];
            if (pageId == Guid.Empty) pageId = Guid.NewGuid();

            float slideWidth = ReadPositiveFloat(data, "Width", DefaultSlideWidth);
            float slideHeight = ReadPositiveFloat(data, "Height", DefaultSlideHeight);
            if (slideWidth is < 1 or > 100_000) slideWidth = DefaultSlideWidth;
            if (slideHeight is < 1 or > 100_000) slideHeight = DefaultSlideHeight;
            var background = BoardBackground.White;
            var strokes = new List<InkStroke>();
            var images = new List<BoardImageAsset>();

            string bgType = data.GetValueOrDefault("BackgroundType");
            string bgImage = data.GetValueOrDefault("Res_BackgroundImage");
            if (string.Equals(bgType, "ImageBrush", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(bgImage))
            {
                if (LoadResourceImage(entries, bgImage, ref totalUncompressed, imageCache, token) is { } bgAsset)
                {
                    images.Add(new BoardImageAsset
                    {
                        Name = Path.GetFileName(bgAsset.NormalizedName),
                        ContentType = bgAsset.MimeType,
                        Data = bgAsset.Bytes,
                        Left = 0,
                        Top = 0,
                        Width = slideWidth,
                        Height = slideHeight,
                        LayerOrder = 0,
                        IsPageBackground = true,
                        Opacity = 1f,
                    });
                }
            }
            else
            {
                background = MapBackgroundColor(ParseColor(data.GetValueOrDefault("BackgroundValue")));
            }

            var packagesElement = package.Element("Packages");
            if (packagesElement is not null)
            {
                int elementCount = 0;
                long layerOrder = 1;
                foreach (var child in packagesElement.Elements("Package"))
                {
                    token.ThrowIfCancellationRequested();
                    if (++elementCount > MaxElementsPerPage)
                        throw new InvalidDataException("ENB 单页元素数量超出支持范围。");

                    string type = child.Attribute("Type")?.Value ?? "";
                    var childData = ReadDataMap(child);
                    long order = layerOrder++;
                    switch (type)
                    {
                        case "Ink":
                            if (ReadInkElement(childData, order, ref pointBudget) is { } ink) strokes.Add(ink);
                            break;
                        case "Picture":
                            if (ReadPictureElement(childData, order, entries, ref totalUncompressed, imageCache, token) is { } picture)
                                images.Add(picture);
                            break;
                        case "StraightLine":
                        case "Arrow":
                        case "DottedLine":
                        case "WavyLine":
                        case "Polygon":
                        case "Rectangle":
                        case "Parallelogram":
                        case "Trapezoidal":
                        case "IsoscelesTriangle":
                        case "RightTriangle":
                        case "Ellipse":
                            ReadShapeElement(type, childData, order, strokes, ref pointBudget);
                            break;
                    }
                }
            }

            pages.Add(new BoardFormatPage(pageId, Matrix3x2.Identity, background, 1, strokes, images)
            { SlideSize = new(slideWidth, slideHeight) });
        }

        return pages.ToArray();
    }

    private static List<Guid> ReadBoardSlideIds(Dictionary<string, ZipArchiveEntry> entries,
        ref long totalUncompressed, CancellationToken token)
    {
        var ids = new List<Guid>();
        if (!entries.TryGetValue("Board.xml", out var boardEntry) || boardEntry is null) return ids;
        try
        {
            var package = LoadPackageXml(boardEntry, ref totalUncompressed, token);
            var data = ReadDataMap(package);
            if (!data.TryGetValue("Slides", out string raw) || string.IsNullOrEmpty(raw)) return ids;
            foreach (string segment in raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (ids.Count >= MaxPages) break;
                ids.Add(ParseGuid(segment));
            }
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            // Board.xml is only a fallback for missing slide IDs.
        }
        return ids;
    }

    private static InkStroke ReadInkElement(Dictionary<string, string> data, long order, ref int budget)
    {
        if (!data.TryGetValue("Points", out string rawPoints) || string.IsNullOrWhiteSpace(rawPoints)) return null;
        float thickness = ReadPositiveFloat(data, "Thickness", 3f);
        if (thickness > 100_000f) thickness = 100_000f;
        var color = ParseColor(data.GetValueOrDefault("ForegroundColor"));
        string inkType = data.GetValueOrDefault("InkType") ?? "";
        bool isHighlighter = inkType.Equals("MarkPenStroke", StringComparison.OrdinalIgnoreCase);
        byte highlighterAlpha = isHighlighter ? (color.A < 255 ? color.A : (byte)128) : color.A;

        var parsed = ParsePoints(rawPoints, readPressure: true, ref budget);
        if (parsed.Length == 0) return null;

        var points = new InkPoint[parsed.Length];
        for (int i = 0; i < parsed.Length; i++)
        {
            var p = parsed[i];
            points[i] = new InkPoint(p.X, p.Y, p.Pressure, thickness, i, hasPressure: true);
        }

        // Do not apply StylusTipTransform: EasiNote writes an identity constant and transforms points directly.
        var stroke = new InkStroke(new StrokeAttributes
        {
            Color = color,
            BaseWidth = thickness,
            TaperKind = TaperKind.None,
            IsHighlighter = isHighlighter,
            HighlighterAlpha = highlighterAlpha,
        })
        {
            InkLayerIndex = 0,
            LayerOrder = order,
        };
        stroke.RestorePoints(points);
        stroke.Complete();
        return stroke;
    }

    private static BoardImageAsset ReadPictureElement(Dictionary<string, string> data, long order,
        Dictionary<string, ZipArchiveEntry> entries, ref long totalUncompressed,
        Dictionary<string, byte[]> imageCache, CancellationToken token)
    {
        string source = data.GetValueOrDefault("Res_SourcePath");
        if (string.IsNullOrWhiteSpace(source)) return null;
        float width = ReadPositiveFloat(data, "BitmapWidth", 0f);
        float height = ReadPositiveFloat(data, "BitmapHeight", 0f);
        if (width <= 0 || height <= 0) return null;

        if (LoadResourceImage(entries, source, ref totalUncompressed, imageCache, token) is not { } image) return null;
        var transform = ParseTransform(data.GetValueOrDefault("Transform"));
        return new BoardImageAsset
        {
            Name = Path.GetFileName(image.NormalizedName),
            ContentType = image.MimeType,
            Data = image.Bytes,
            Left = 0,
            Top = 0,
            Width = width,
            Height = height,
            LayerOrder = order,
            Opacity = 1f,
            Transform = IsIdentity(transform) ? null : [transform.M11, transform.M12, transform.M21, transform.M22, transform.M31, transform.M32],
        };
    }

    private static (string NormalizedName, string MimeType, byte[] Bytes)? LoadResourceImage(
        Dictionary<string, ZipArchiveEntry> entries, string rawPath, ref long totalUncompressed,
        Dictionary<string, byte[]> cache, CancellationToken token)
    {
        string candidate = rawPath.Replace('\\', '/').Trim();
        ZipArchiveEntry entry = null;
        string normalized = NormalizeZipPath(candidate.StartsWith("Resources/", StringComparison.OrdinalIgnoreCase)
            ? candidate
            : "Resources/" + candidate);
        if (normalized is not null) entries.TryGetValue(normalized, out entry);
        if (entry is null)
        {
            string fallback = NormalizeZipPath(candidate);
            if (fallback is not null && entries.TryGetValue(fallback, out entry)) normalized = fallback;
        }
        if (entry is null || normalized is null) return null;

        string ext = Path.GetExtension(normalized).ToLowerInvariant();
        string mime = MimeFromExtension(ext);
        if (mime is null) return null;

        if (!cache.TryGetValue(normalized, out var bytes))
        {
            bytes = ReadEntryBytes(entry, MaxImageBytes, ref totalUncompressed, token);
            if (bytes is null || !MatchesSignature(bytes, ext)) return null;
            cache[normalized] = bytes;
        }
        return (normalized, mime, bytes);
    }

    private static void Write(string path, IReadOnlyList<BoardFormatPage> pages, CancellationToken token)
    {
        if (pages.Count is 0 or > MaxPages)
            throw new InvalidDataException("ENB 白板页数超出支持范围。");

        string directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";

        var usedExtensions = new SortedSet<string>(StringComparer.OrdinalIgnoreCase) { "xml" };
        var writtenResources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var slideIds = new List<string>(pages.Count);
        var uniqueIds = new HashSet<Guid>();
        int pointCount = 0;
        long resourceBytes = 0;

        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var archive = new ZipArchive(output, ZipArchiveMode.Create))
            {
                for (int i = 0; i < pages.Count; i++)
                {
                    token.ThrowIfCancellationRequested();
                    var page = pages[i];
                    var pageId = page.Id;
                    if (pageId == Guid.Empty || !uniqueIds.Add(pageId))
                    {
                        pageId = Guid.NewGuid();
                        uniqueIds.Add(pageId);
                    }
                    slideIds.Add(pageId.ToString());

                    var elements = new List<(int Layer, long Order, int Sequence, InkStroke Stroke, BoardImageAsset Image)>();
                    int seq = 0;
                    foreach (var stroke in page.Strokes)
                    {
                        if (stroke is null || stroke.Count == 0) continue;
                        elements.Add((stroke.InkLayerIndex, stroke.LayerOrder ?? long.MaxValue, seq++, stroke, null));
                    }
                    foreach (var image in page.Images)
                    {
                        if (image is null || image.Data is not { Length: > 0 } || image.Width <= 0 || image.Height <= 0) continue;
                        elements.Add((0, image.LayerOrder ?? long.MaxValue, seq++, null, image));
                    }
                    elements.Sort((a, b) =>
                    {
                        int cmp = a.Layer.CompareTo(b.Layer);
                        if (cmp != 0) return cmp;
                        cmp = a.Order.CompareTo(b.Order);
                        return cmp != 0 ? cmp : a.Sequence.CompareTo(b.Sequence);
                    });

                    var size = page.SlideSize == default ? new Vector2(DefaultSlideWidth, DefaultSlideHeight) : page.SlideSize;
                    if (!BoardSlide.ValidSize(size)) throw new InvalidDataException("ENB 页面尺寸超出支持范围。");
                    string backgroundResource = null;
                    var children = new List<XElement>(elements.Count);
                    foreach (var item in elements)
                    {
                        token.ThrowIfCancellationRequested();
                        if (item.Stroke is { } stroke)
                        {
                            pointCount += stroke.Count;
                            if (stroke.Count > MaxStrokePoints || pointCount > MaxPoints)
                                throw new InvalidDataException("ENB 笔迹点数超出支持范围。");
                            children.Add(BuildInkXml(stroke));
                        }
                        else if (item.Image is { } image)
                        {
                            string ext = ExtensionFromMime(image.ContentType);
                            if (ext is null || image.Data.Length > MaxImageBytes || !MatchesSignature(image.Data, ext))
                                continue;

                            string hash = Convert.ToHexString(SHA256.HashData(image.Data))[..16].ToLowerInvariant();
                            string fileName = $"Image_{hash}{ext}";
                            if (!writtenResources.TryGetValue(fileName, out _))
                            {
                                resourceBytes += image.Data.Length;
                                if (resourceBytes > MaxArchiveBytes || writtenResources.Count >= MaxEntries)
                                    throw new InvalidDataException("ENB 图片资源超出支持范围。");
                                var resEntry = archive.CreateEntry($"Resources/{fileName}", CompressionLevel.NoCompression);
                                using (var stream = resEntry.Open())
                                    stream.Write(image.Data);
                                writtenResources[fileName] = ext;
                                usedExtensions.Add(ext.TrimStart('.'));
                            }
                            if (backgroundResource is null && image.IsPageBackground && BoardSlide.CoversPage(image, size))
                                backgroundResource = fileName;
                            else
                                children.Add(BuildPictureXml(fileName, image));
                        }
                    }

                    var slideData = new XElement("Data",
                        new XElement("Id", pageId.ToString()),
                        new XElement("ElementCount", children.Count.ToString(CultureInfo.InvariantCulture)),
                        new XElement("Width", size.X.ToString("G9", CultureInfo.InvariantCulture)),
                        new XElement("Height", size.Y.ToString("G9", CultureInfo.InvariantCulture)),
                        new XElement("BackgroundType", backgroundResource is null ? "SolidColorBrush" : "ImageBrush"),
                        backgroundResource is null
                            ? new XElement("BackgroundValue", FormatColor(BackgroundColor(page.Background)))
                            : new XElement("Res_BackgroundImage", backgroundResource));

                    var slideRoot = new XElement("Package", new XAttribute("Type", "Slide"), slideData);
                    if (children.Count > 0)
                        slideRoot.Add(new XElement("Packages", children));
                    WriteXmlEntry(archive, $"Slides/Slide_{i}.xml", new XDocument(new XDeclaration("1.0", "utf-8", "no"), slideRoot));
                }

                var boardRoot = new XElement("Package",
                    new XAttribute("Type", "Board"),
                    new XElement("Data",
                        new XElement("SlideCount", pages.Count.ToString(CultureInfo.InvariantCulture)),
                        new XElement("Slides", string.Concat(slideIds.Select(id => id + ";")))));
                WriteXmlEntry(archive, "Board.xml", new XDocument(new XDeclaration("1.0", "utf-8", "no"), boardRoot));

                var configRoot = new XElement("Package", new XElement("Data"));
                WriteXmlEntry(archive, "Config.xml", new XDocument(new XDeclaration("1.0", "utf-8", "no"), configRoot));

                string timestamp = DateTime.Now.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
                var docRoot = new XElement("Package",
                    new XAttribute("Type", "DocumentInfo"),
                    new XElement("Data",
                        new XElement("Creator", "InkCanvas"),
                        new XElement("LastModifiedBy", "InkCanvas"),
                        new XElement("CreatedDateTime", timestamp),
                        new XElement("ModifiedDateTime", timestamp),
                        new XElement("CreatedDocumentVersion", "1.0.0.00"),
                        new XElement("DocumentVersion", "1.0.0.00"),
                        new XElement("CreatedAppVersion", "3.0.4.00")));
                WriteXmlEntry(archive, "Document.xml", new XDocument(new XDeclaration("1.0", "utf-8", "no"), docRoot));

                XNamespace ctNs = ContentTypesNamespace;
                var ctRoot = new XElement(ctNs + "Types",
                    usedExtensions.Select(ext => new XElement(ctNs + "Default",
                        new XAttribute("Extension", ext),
                        new XAttribute("ContentType", ""))));
                WriteXmlEntry(archive, "[Content_Types].xml", new XDocument(new XDeclaration("1.0", "utf-8", "no"), ctRoot));
            }

            token.ThrowIfCancellationRequested();
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static XElement BuildInkXml(InkStroke stroke)
    {
        var color = stroke.Attributes.EffectiveColor;
        float thickness = Math.Clamp(stroke.Attributes.BaseWidth, 0.001f, 100_000f);
        var sb = new StringBuilder(stroke.Count * 24);
        foreach (var point in stroke.Points)
        {
            float pressure = float.IsFinite(point.Pressure) ? Math.Clamp(point.Pressure, 0f, 1f) : 0.5f;
            sb.Append(point.X.ToString("G9", CultureInfo.InvariantCulture)).Append(',')
              .Append(point.Y.ToString("G9", CultureInfo.InvariantCulture)).Append(',')
              .Append(pressure.ToString("G9", CultureInfo.InvariantCulture)).Append(';');
        }
        return new XElement("Package",
            new XAttribute("Type", "Ink"),
            new XElement("Data",
                new XElement("Thickness", thickness.ToString("G9", CultureInfo.InvariantCulture)),
                new XElement("ForegroundColor", FormatColor(color)),
                new XElement("Points", sb.ToString()),
                new XElement("InkType", stroke.Attributes.IsHighlighter ? "MarkPenStroke" : "HardPenStroke"),
                new XElement("StylusTipTransform", IdentityTransform)));
    }

    private static XElement BuildPictureXml(string fileName, BoardImageAsset image)
    {
        var transform = Matrix3x2.CreateTranslation(image.Left, image.Top);
        if (image.Transform is [var a, var b, var c, var d, var e, var f]
            && float.IsFinite(a) && float.IsFinite(b) && float.IsFinite(c)
            && float.IsFinite(d) && float.IsFinite(e) && float.IsFinite(f))
        {
            transform *= new Matrix3x2(a, b, c, d, e, f);
        }
        string matrixText = string.Join(',',
            transform.M11.ToString("G9", CultureInfo.InvariantCulture),
            transform.M12.ToString("G9", CultureInfo.InvariantCulture),
            transform.M21.ToString("G9", CultureInfo.InvariantCulture),
            transform.M22.ToString("G9", CultureInfo.InvariantCulture),
            transform.M31.ToString("G9", CultureInfo.InvariantCulture),
            transform.M32.ToString("G9", CultureInfo.InvariantCulture));
        return new XElement("Package",
            new XAttribute("Type", "Picture"),
            new XElement("Data",
                new XElement("Res_SourcePath", fileName),
                new XElement("Transform", matrixText),
                new XElement("BitmapWidth", Math.Max(1, image.Width).ToString("G9", CultureInfo.InvariantCulture)),
                new XElement("BitmapHeight", Math.Max(1, image.Height).ToString("G9", CultureInfo.InvariantCulture)),
                new XElement("BitmapBright", "0"),
                new XElement("BitmapContrast", "0")));
    }

    private static void WriteXmlEntry(ZipArchive archive, string name, XDocument document)
    {
        var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
        using var stream = entry.Open();
        using var writer = XmlWriter.Create(stream, new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            Indent = true,
            OmitXmlDeclaration = false,
        });
        document.Save(writer);
    }

    private static XElement LoadPackageXml(ZipArchiveEntry entry, ref long totalUncompressed, CancellationToken token)
    {
        byte[] bytes = ReadEntryBytes(entry, MaxXmlBytes, ref totalUncompressed, token)
            ?? throw new InvalidDataException($"ENB XML 条目无效或超出限制: {entry.FullName}");
        using var input = new MemoryStream(bytes, writable: false);
        using var reader = XmlReader.Create(input, SafeXmlSettings);
        XDocument doc;
        try
        {
            doc = XDocument.Load(reader, LoadOptions.None);
        }
        catch (XmlException ex)
        {
            throw new InvalidDataException($"ENB XML 解析失败: {entry.FullName}", ex);
        }
        if (doc.Root is not { Name.LocalName: "Package" } root)
            throw new InvalidDataException($"ENB XML 根节点无效: {entry.FullName}");
        return root;
    }

    private static byte[] ReadEntryBytes(ZipArchiveEntry entry, int maxBytes, ref long totalUncompressed, CancellationToken token)
    {
        if (entry.Length < 0 || entry.Length > maxBytes) return null;
        if (entry.CompressedLength > 0 && entry.Length > entry.CompressedLength * 250L) return null;
        if (totalUncompressed + entry.Length > MaxUncompressedBytes) return null;

        token.ThrowIfCancellationRequested();
        using var stream = entry.Open();
        using var buffer = new MemoryStream(entry.Length > 0 ? (int)Math.Min(entry.Length, maxBytes) : 256);
        var chunk = new byte[16384];
        long readTotal = 0;
        int read;
        while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
        {
            token.ThrowIfCancellationRequested();
            readTotal += read;
            if (readTotal > maxBytes || totalUncompressed + readTotal > MaxUncompressedBytes) return null;
            buffer.Write(chunk, 0, read);
        }
        totalUncompressed += readTotal;
        return buffer.ToArray();
    }

    private static Dictionary<string, string> ReadDataMap(XElement package)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (package.Element("Data") is not { } dataElement) return map;
        foreach (var child in dataElement.Elements())
            map[child.Name.LocalName] = child.Value ?? "";
        return map;
    }

    private static string NormalizeZipPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > 512) return null;
        string normalized = path.Replace('\\', '/');
        if (normalized.EndsWith('/')) return null;
        if (normalized.Any(char.IsControl) || normalized.Contains(':')) return null;
        foreach (string segment in normalized.Split('/'))
            if (segment is "" or "." or "..") return null;
        return normalized.Normalize(NormalizationForm.FormC);
    }

    private static InkColor ParseColor(string value)
    {
        if (string.IsNullOrEmpty(value) || value[0] != '#') return InkColor.Black;
        if (value.Length == 7 && uint.TryParse(value.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint rgb))
            return InkColor.FromPackedArgb(0xFF000000u | rgb);
        if (value.Length == 9 && uint.TryParse(value.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint argb))
            return InkColor.FromPackedArgb(argb);
        return InkColor.Black;
    }

    private static string FormatColor(InkColor color) => $"#{color.PackedArgb:X8}";

    private static BoardBackground MapBackgroundColor(InkColor color)
    {
        if (color.G > color.R * 1.15f && color.G > color.B * 1.15f) return BoardBackground.Green;
        if (color.R > 220 && color.G > 210 && color.B is >= 170 and <= 235 && color.R - color.B >= 15) return BoardBackground.Cream;
        return color.R + color.G + color.B < 384 ? BoardBackground.Black : BoardBackground.White;
    }

    private static InkColor BackgroundColor(BoardBackground background) => background switch
    {
        BoardBackground.Black => InkColor.Black,
        BoardBackground.Green => InkColor.Opaque(23, 63, 49),
        BoardBackground.Cream => InkColor.Opaque(250, 245, 224),
        _ => InkColor.White,
    };

    private static Matrix3x2 ParseTransform(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return Matrix3x2.Identity;
        var parts = raw.Split(',');
        if (parts.Length < 6) return Matrix3x2.Identity;
        Span<float> m = stackalloc float[6];
        for (int i = 0; i < 6; i++)
        {
            if (!float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out float value)
                || !float.IsFinite(value) || MathF.Abs(value) > 1e8f)
                return Matrix3x2.Identity;
            m[i] = value;
        }
        return new Matrix3x2(m[0], m[1], m[2], m[3], m[4], m[5]);
    }

    private static bool IsIdentity(Matrix3x2 matrix) =>
        MathF.Abs(matrix.M11 - 1f) < 1e-6f && MathF.Abs(matrix.M12) < 1e-6f &&
        MathF.Abs(matrix.M21) < 1e-6f && MathF.Abs(matrix.M22 - 1f) < 1e-6f &&
        MathF.Abs(matrix.M31) < 1e-6f && MathF.Abs(matrix.M32) < 1e-6f;

    private static (float X, float Y, float Pressure)[] ParsePoints(string raw, bool readPressure, ref int budget)
    {
        if (string.IsNullOrEmpty(raw)) return [];
        var tokens = raw.Split(';');
        int count = tokens.Length > 0 && tokens[^1].Length == 0 ? tokens.Length - 1 : tokens.Length;
        if (count <= 0) return [];
        if (count > MaxStrokePoints || count > budget)
            throw new InvalidDataException("ENB 点数超出支持范围。");

        var list = new List<(float X, float Y, float Pressure)>(count);
        for (int i = 0; i < count; i++)
        {
            if (TryParseSinglePoint(tokens[i], readPressure, out var point))
            {
                list.Add(point);
            }
            else if (list.Count > 0)
            {
                // Match EasiNote's malformed-token fallback safely (skipping leading bad tokens to avoid arr[-1]).
                list.Add(list[^1]);
            }
        }
        budget -= list.Count;
        return list.ToArray();
    }

    private static bool TryParseSinglePoint(string token, bool readPressure, out (float X, float Y, float Pressure) point)
    {
        point = default;
        if (string.IsNullOrWhiteSpace(token)) return false;
        var parts = token.Split(',');
        if (parts.Length is not (2 or 3)) return false;
        if (!float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x)
            || !float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float y)
            || !float.IsFinite(x) || !float.IsFinite(y)
            || MathF.Abs(x) > 1e8f || MathF.Abs(y) > 1e8f)
            return false;
        float pressure = 0.5f;
        if (readPressure && parts.Length == 3
            && float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float rawPressure)
            && float.IsFinite(rawPressure))
        {
            pressure = Math.Clamp(rawPressure, 0f, 1f);
        }
        point = (x, y, pressure);
        return true;
    }

    private static float ReadPositiveFloat(Dictionary<string, string> data, string key, float fallback)
    {
        if (!data.TryGetValue(key, out string raw)
            || !float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out float value)
            || !float.IsFinite(value) || value <= 0 || value > 1e8f)
            return fallback;
        return value;
    }

    private static Guid ParseGuid(string raw) =>
        Guid.TryParse(raw, out var id) ? id : Guid.Empty;

    private static string MimeFromExtension(string ext) => ext.ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".bmp" => "image/bmp",
        ".webp" => "image/webp",
        _ => null,
    };

    private static string ExtensionFromMime(string mime) => mime?.ToLowerInvariant() switch
    {
        "image/png" => ".png",
        "image/jpeg" => ".jpg",
        "image/gif" => ".gif",
        "image/bmp" => ".bmp",
        "image/webp" => ".webp",
        _ => null,
    };

    private static bool MatchesSignature(ReadOnlySpan<byte> data, string extension) => extension switch
    {
        ".png" => data.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }),
        ".jpg" or ".jpeg" => data.StartsWith(new byte[] { 255, 216, 255 }),
        ".gif" => data.StartsWith("GIF87a"u8) || data.StartsWith("GIF89a"u8),
        ".bmp" => data.StartsWith("BM"u8),
        ".webp" => data.Length >= 12 && data.StartsWith("RIFF"u8) && data[8..].StartsWith("WEBP"u8),
        _ => false,
    };
}
