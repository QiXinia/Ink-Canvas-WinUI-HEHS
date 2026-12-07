using System.IO.Compression;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using InkCanvas.Core.Ink;

namespace InkCanvas.AnalyticGeometry.Handwriting;

public sealed record MathInkLabelArchiveReceipt(
    string SampleId,
    string InkMlPath,
    string ManifestPath,
    int StrokeCount,
    int PointCount);

public sealed record MathInkLabelArchiveImportResult(int ImportedCount, int DuplicateCount, int ReassignedIdCount);

public static class MathInkLabelArchive
{
    private const string InkNamespace = "http://www.w3.org/2003/InkML";
    private const string ManifestName = "expressions-train.jsonl";
    private const int MaximumArchiveEntries = 100_000;
    private const long MaximumArchiveBytes = 4L * 1024 * 1024 * 1024;
    private static readonly SemaphoreSlim WriteGate = new(1, 1);

    public static Task<MathInkLabelArchiveReceipt> SaveAsync(
        string archiveDirectory,
        string label,
        IReadOnlyList<InkStroke> strokes,
        DateTimeOffset? createdAt = null,
        CancellationToken cancellationToken = default)
        => SaveAsync(archiveDirectory, label, strokes, null, createdAt, cancellationToken);

    public static async Task<MathInkLabelArchiveReceipt> SaveAsync(
        string archiveDirectory,
        string label,
        IReadOnlyList<InkStroke> strokes,
        string mathMl,
        DateTimeOffset? createdAt = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(archiveDirectory))
            throw new ArgumentException("存档目录不能为空。", nameof(archiveDirectory));
        if (string.IsNullOrWhiteSpace(label))
            throw new ArgumentException("请先填写公式标注。", nameof(label));
        if (label.Length > 4096)
            throw new ArgumentOutOfRangeException(nameof(label), "公式标注最多支持 4096 个字符。");
        if (strokes is null || strokes.Count == 0 || strokes.Any(stroke => stroke.Points.Count == 0))
            throw new ArgumentException("当前画板没有可保存的矢量笔画。", nameof(strokes));
        if (strokes.Count > 10000 || strokes.Sum(stroke => (long)stroke.Points.Count) > 1_000_000)
            throw new ArgumentException("样本笔画数量超出单条记录限制。", nameof(strokes));

        XElement formula = mathMl is null ? null : ParseMathMl(mathMl);
        string root = Path.GetFullPath(archiveDirectory);
        string trainingDirectory = Path.Combine(root, "train");
        Directory.CreateDirectory(trainingDirectory);

        string sampleId = Guid.NewGuid().ToString("N");
        string inkMlPath = Path.Combine(trainingDirectory, sampleId + ".inkml");
        string manifestPath = Path.Combine(root, ManifestName);
        string temporaryInkMlPath = inkMlPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        DateTimeOffset timestamp = createdAt ?? DateTimeOffset.Now;
        byte[] inkMl = CreateInkMl(sampleId, label, timestamp, strokes, formula);

        await WriteGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        bool sampleCommitted = false;
        try
        {
            await File.WriteAllBytesAsync(temporaryInkMlPath, inkMl, cancellationToken).ConfigureAwait(false);
            File.Move(temporaryInkMlPath, inkMlPath);
            sampleCommitted = true;

            await RebuildManifestAsync(root, trainingDirectory, cancellationToken).ConfigureAwait(false);
            return new MathInkLabelArchiveReceipt(sampleId, inkMlPath, manifestPath, strokes.Count,
                strokes.Sum(stroke => stroke.Points.Count));
        }
        catch
        {
            if (sampleCommitted) File.Delete(inkMlPath);
            if (File.Exists(temporaryInkMlPath)) File.Delete(temporaryInkMlPath);
            throw;
        }
        finally
        {
            WriteGate.Release();
        }
    }

    public static async Task ExportAsync(string archiveDirectory, string destinationPath,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(archiveDirectory))
            throw new ArgumentException("存档目录不能为空。", nameof(archiveDirectory));
        if (string.IsNullOrWhiteSpace(destinationPath))
            throw new ArgumentException("导出文件路径不能为空。", nameof(destinationPath));

        string root = Path.GetFullPath(archiveDirectory);
        string destination = Path.GetFullPath(destinationPath);
        string trainingDirectory = Path.Combine(root, "train");
        string manifestPath = Path.Combine(root, ManifestName);
        if (!Directory.Exists(trainingDirectory))
            throw new DirectoryNotFoundException("当前存档还没有已标注样本。");
        EnsureDirectoryContainsNoReparsePoints(trainingDirectory);

        await WriteGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        string temporaryPath = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await RebuildManifestAsync(root, trainingDirectory, cancellationToken).ConfigureAwait(false);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            using (var file = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.ReadWrite,
                       FileShare.None, 128 * 1024, FileOptions.SequentialScan))
            using (var archive = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: false, Encoding.UTF8))
            {
                foreach (string path in Directory.EnumerateFiles(trainingDirectory, "*.inkml", SearchOption.TopDirectoryOnly)
                             .OrderBy(path => path, StringComparer.Ordinal))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    archive.CreateEntryFromFile(path, "train/" + Path.GetFileName(path), CompressionLevel.Optimal);
                }
                archive.CreateEntryFromFile(manifestPath, ManifestName, CompressionLevel.Optimal);
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryPath, destination, overwrite: true);
        }
        catch
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            throw;
        }
        finally
        {
            WriteGate.Release();
        }
    }

    public static async Task<MathInkLabelArchiveImportResult> ImportAsync(string archiveDirectory,
        string sourceArchivePath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(archiveDirectory))
            throw new ArgumentException("存档目录不能为空。", nameof(archiveDirectory));
        if (string.IsNullOrWhiteSpace(sourceArchivePath) || !File.Exists(sourceArchivePath))
            throw new FileNotFoundException("请选择有效的数据标注 ZIP 文件。", sourceArchivePath);

        string root = Path.GetFullPath(archiveDirectory);
        string trainingDirectory = Path.Combine(root, "train");
        Directory.CreateDirectory(trainingDirectory);
        await WriteGate.WaitAsync(cancellationToken).ConfigureAwait(false);

        string stagingDirectory = Path.Combine(root, ".import-" + Guid.NewGuid().ToString("N"));
        var committedPaths = new List<string>();
        int duplicateCount = 0, reassignedCount = 0;
        try
        {
            Directory.CreateDirectory(stagingDirectory);
            await RebuildManifestAsync(root, trainingDirectory, cancellationToken).ConfigureAwait(false);
            Dictionary<string, byte[]> existingHashes = await ExistingHashesAsync(trainingDirectory, cancellationToken)
                .ConfigureAwait(false);
            Dictionary<string, HashSet<string>> sourceHashes = await ExistingSourceHashesAsync(trainingDirectory,
                cancellationToken).ConfigureAwait(false);
            var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
            var importedRows = new Dictionary<string, ManifestEntry>(StringComparer.Ordinal);

            using (var archive = ZipFile.OpenRead(Path.GetFullPath(sourceArchivePath)))
            {
                if (archive.Entries.Count > MaximumArchiveEntries)
                    throw new InvalidDataException("数据集文件数量超出导入限制。");
                long totalBytes = 0;
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (entry.FullName == ManifestName)
                    {
                        if (!entries.TryAdd(ManifestName, entry))
                            throw new InvalidDataException("数据集 ZIP 含有重复清单。");
                        totalBytes = checked(totalBytes + entry.Length);
                    }
                    else if (TryGetSampleId(entry.FullName, out string sampleId))
                    {
                        if (!entries.TryAdd(sampleId, entry))
                            throw new InvalidDataException("数据集 ZIP 含有重复样本路径。");
                        totalBytes = checked(totalBytes + entry.Length);
                    }
                    else
                    {
                        throw new InvalidDataException($"数据集 ZIP 含有不支持的路径：{entry.FullName}");
                    }
                    if (entry.Length < 0 || totalBytes > MaximumArchiveBytes)
                        throw new InvalidDataException("数据集 ZIP 解压后的大小超出 4 GiB 限制。");
                }

                if (!entries.TryGetValue(ManifestName, out ZipArchiveEntry manifestEntry))
                    throw new InvalidDataException($"数据集 ZIP 缺少 {ManifestName}。");
                if (manifestEntry.Length > 32 * 1024 * 1024)
                    throw new InvalidDataException("数据集训练清单超出 32 MiB 限制。");

                await using var manifestStream = manifestEntry.Open();
                using var manifestReader = new StreamReader(manifestStream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                while (await manifestReader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    ManifestEntry row = JsonSerializer.Deserialize<ManifestEntry>(line)
                        ?? throw new InvalidDataException("数据集清单含有无效记录。");
                    if (row.Source != "train" || !IsSampleId(row.SampleId)
                        || string.IsNullOrWhiteSpace(row.LabelHash) || row.LabelHash.Length != 64
                        || !importedRows.TryAdd(row.SampleId, row))
                        throw new InvalidDataException("数据集清单含有重复或无效样本。");
                }

                if (importedRows.Count == 0)
                    throw new InvalidDataException("数据集 ZIP 中没有可导入的公式样本。");
                if (entries.Count != importedRows.Count + 1
                    || importedRows.Keys.Any(id => !entries.ContainsKey(id)))
                    throw new InvalidDataException("数据集清单与 InkML 样本文件不匹配。");

                foreach (var (sampleId, row) in importedRows)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    ZipArchiveEntry entry = entries[sampleId];
                    byte[] data = await ReadEntryAsync(entry, cancellationToken).ConfigureAwait(false);
                    XDocument document = ParseInkMl(data, sampleId, row.LabelHash);
                    byte[] originalHash = SHA256.HashData(data);
                    string hashText = Convert.ToHexStringLower(originalHash);
                    bool exactLocalCopy = existingHashes.TryGetValue(sampleId, out byte[] existingHash)
                        && CryptographicOperations.FixedTimeEquals(existingHash, originalHash);
                    bool exactMergedCopy = sourceHashes.TryGetValue(sampleId, out HashSet<string> mergedHashes)
                        && mergedHashes.Contains(hashText);
                    if (exactLocalCopy || exactMergedCopy)
                    {
                        duplicateCount++;
                        continue;
                    }

                    string finalId = sampleId;
                    if (existingHashes.ContainsKey(finalId))
                    {
                        do { finalId = Guid.NewGuid().ToString("N"); }
                        while (existingHashes.ContainsKey(finalId) || importedRows.ContainsKey(finalId));
                        SetSourceSampleId(document, sampleId, hashText);
                        SetSampleId(document, finalId);
                        data = Serialize(document);
                        reassignedCount++;
                    }

                    string stagedPath = Path.Combine(stagingDirectory, finalId + ".inkml");
                    await File.WriteAllBytesAsync(stagedPath, data, cancellationToken).ConfigureAwait(false);
                    string finalPath = Path.Combine(trainingDirectory, finalId + ".inkml");
                    File.Move(stagedPath, finalPath);
                    committedPaths.Add(finalPath);
                    existingHashes.Add(finalId, SHA256.HashData(data));
                    if (finalId != sampleId)
                    {
                        if (!sourceHashes.TryGetValue(sampleId, out HashSet<string> hashes))
                            sourceHashes.Add(sampleId, hashes = new HashSet<string>(StringComparer.Ordinal));
                        hashes.Add(hashText);
                    }
                }
            }

            await RebuildManifestAsync(root, trainingDirectory, cancellationToken).ConfigureAwait(false);
            return new MathInkLabelArchiveImportResult(committedPaths.Count, duplicateCount, reassignedCount);
        }
        catch
        {
            foreach (string path in committedPaths)
                if (File.Exists(path)) File.Delete(path);
            try { await RebuildManifestAsync(root, trainingDirectory, CancellationToken.None).ConfigureAwait(false); }
            catch (Exception) { /* The index can be rebuilt on the next save. */ }
            throw;
        }
        finally
        {
            try
            {
                if (Directory.Exists(stagingDirectory)) Directory.Delete(stagingDirectory, recursive: true);
            }
            finally
            {
                WriteGate.Release();
            }
        }
    }

    private static async Task<Dictionary<string, byte[]>> ExistingHashesAsync(string trainingDirectory,
        CancellationToken cancellationToken)
    {
        var hashes = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (string path in Directory.EnumerateFiles(trainingDirectory, "*.inkml", SearchOption.TopDirectoryOnly))
        {
            cancellationToken.ThrowIfCancellationRequested();
            string sampleId = Path.GetFileNameWithoutExtension(path);
            if (!IsSampleId(sampleId)) throw new InvalidDataException($"存档目录包含无效样本文件名：{path}");
            hashes.TryAdd(sampleId, await HashFileAsync(path, cancellationToken).ConfigureAwait(false));
        }
        return hashes;
    }

    private static async Task<Dictionary<string, HashSet<string>>> ExistingSourceHashesAsync(string trainingDirectory,
        CancellationToken cancellationToken)
    {
        var hashes = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (string path in Directory.EnumerateFiles(trainingDirectory, "*.inkml", SearchOption.TopDirectoryOnly))
        {
            cancellationToken.ThrowIfCancellationRequested();
            XDocument document = XDocument.Load(path, LoadOptions.None);
            XElement root = document.Root ?? throw new InvalidDataException($"InkML 根节点缺失：{path}");
            XElement[] annotations = root.Elements(XName.Get("annotation", InkNamespace)).ToArray();
            string[] sourceIds = annotations
                .Where(annotation => (string)annotation.Attribute("type") == "sourceSampleId")
                .Select(annotation => annotation.Value).ToArray();
            string[] originalHashes = annotations
                .Where(annotation => (string)annotation.Attribute("type") == "sourceContentHash")
                .Select(annotation => annotation.Value).ToArray();
            if (sourceIds.Length != originalHashes.Length)
                throw new InvalidDataException($"InkML 来源样本 ID 与哈希不匹配：{path}");
            for (int index = 0; index < sourceIds.Length; index++)
            {
                string sourceId = sourceIds[index];
                string originalHash = originalHashes[index];
                if (!IsSampleId(sourceId) || originalHash.Length != 64)
                    throw new InvalidDataException($"InkML 来源样本 ID 或哈希无效：{path}");
                if (!hashes.TryGetValue(sourceId, out HashSet<string> values))
                    hashes.Add(sourceId, values = new HashSet<string>(StringComparer.Ordinal));
                values.Add(originalHash);
            }
        }
        return hashes;
    }

    private static async Task<byte[]> HashFileAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<byte[]> ReadEntryAsync(ZipArchiveEntry entry, CancellationToken cancellationToken)
    {
        if (entry.Length > 64L * 1024 * 1024)
            throw new InvalidDataException("单条 InkML 超出 64 MiB 限制。");
        await using var stream = entry.Open();
        using var buffer = new MemoryStream((int)entry.Length);
        await stream.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
        return buffer.ToArray();
    }

    private static bool TryGetSampleId(string path, out string sampleId)
    {
        sampleId = "";
        const string prefix = "train/";
        if (!path.StartsWith(prefix, StringComparison.Ordinal) || path.Contains('\\')
            || path.Contains("..", StringComparison.Ordinal) || path.AsSpan(prefix.Length).Contains('/'))
            return false;
        string fileName = path[prefix.Length..];
        if (!fileName.EndsWith(".inkml", StringComparison.Ordinal)) return false;
        sampleId = Path.GetFileNameWithoutExtension(fileName);
        return IsSampleId(sampleId);
    }

    private static bool IsSampleId(string sampleId)
        => sampleId.Length == 32 && sampleId.All(character => char.IsAsciiHexDigit(character));

    private static void EnsureDirectoryContainsNoReparsePoints(string directory)
    {
        foreach (string path in Directory.EnumerateFileSystemEntries(directory, "*", SearchOption.AllDirectories))
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException($"存档目录含有不支持的链接：{path}");
    }

    private static XDocument ParseInkMl(byte[] bytes, string expectedId, string expectedLabelHash)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 64L * 1024 * 1024,
        });
        XDocument document = XDocument.Load(reader, LoadOptions.None);
        XElement root = document.Root ?? throw new InvalidDataException("InkML 根节点缺失。");
        XNamespace ns = InkNamespace;
        if (root.Name != ns + "ink" || !root.Elements(ns + "trace").Any())
            throw new InvalidDataException("InkML 未包含有效公式笔迹。");
        string actualId = GetAnnotation(root, ns, "sampleId")
            ?? Path.GetFileNameWithoutExtension(expectedId);
        string label = GetAnnotation(root, ns, "normalizedLabel")
            ?? throw new InvalidDataException("InkML 缺少人工标注。");
        string hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(label)));
        if (actualId != expectedId || hash != expectedLabelHash)
            throw new InvalidDataException($"InkML 内容与训练清单不匹配：{expectedId}");
        return document;
    }

    private static string GetAnnotation(XElement root, XNamespace ns, string type)
        => root.Elements(ns + "annotation")
            .FirstOrDefault(annotation => (string)annotation.Attribute("type") == type)?.Value;

    private static void SetSampleId(XDocument document, string sampleId)
    {
        XNamespace ns = InkNamespace;
        XElement annotation = document.Root!.Elements(ns + "annotation")
            .FirstOrDefault(item => (string)item.Attribute("type") == "sampleId")
            ?? throw new InvalidDataException("InkML 缺少样本 ID。");
        annotation.Value = sampleId;
    }

    private static void SetSourceSampleId(XDocument document, string sampleId, string contentHash)
    {
        XNamespace ns = InkNamespace;
        var annotations = document.Root!.Elements(ns + "annotation").ToArray();
        string[] sourceIds = annotations
            .Where(annotation => (string)annotation.Attribute("type") == "sourceSampleId")
            .Select(annotation => annotation.Value).ToArray();
        string[] originalHashes = annotations
            .Where(annotation => (string)annotation.Attribute("type") == "sourceContentHash")
            .Select(annotation => annotation.Value).ToArray();
        if (sourceIds.Zip(originalHashes).Any(pair => pair.First == sampleId && pair.Second == contentHash)) return;
        document.Root.Add(
            new XElement(ns + "annotation", new XAttribute("type", "sourceSampleId"), sampleId),
            new XElement(ns + "annotation", new XAttribute("type", "sourceContentHash"), contentHash));
    }

    private static byte[] Serialize(XDocument document)
    {
        using var stream = new MemoryStream();
        using (var writer = XmlWriter.Create(stream, new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            Indent = false,
        }))
            document.Save(writer);
        return stream.ToArray();
    }

    private static XElement ParseMathMl(string markup)
    {
        using var input = new StringReader(markup);
        using var reader = XmlReader.Create(input, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 262_144,
        });
        XElement formula = XDocument.Load(reader).Root;
        if (formula?.Name != XName.Get("math", "http://www.w3.org/1998/Math/MathML"))
            throw new ArgumentException("公式需要有效的 MathML 根节点。", nameof(markup));
        return formula;
    }

    private static byte[] CreateInkMl(string sampleId, string label, DateTimeOffset createdAt,
        IReadOnlyList<InkStroke> strokes, XElement formula)
    {
        using var buffer = new MemoryStream();
        using (var writer = XmlWriter.Create(buffer, new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            Indent = false,
            OmitXmlDeclaration = false,
            CloseOutput = false,
        }))
        {
            writer.WriteStartDocument();
            writer.WriteStartElement("ink", InkNamespace);
            WriteAnnotation(writer, "UI", "Ink Canvas Math Ink Labeler");
            WriteAnnotation(writer, "normalizedLabel", label);
            if (formula is not null)
            {
                writer.WriteStartElement("annotationXML", InkNamespace);
                writer.WriteAttributeString("type", "truth");
                writer.WriteAttributeString("encoding", "MathML-Presentation");
                formula.WriteTo(writer);
                writer.WriteEndElement();
            }
            WriteAnnotation(writer, "sampleId", sampleId);
            WriteAnnotation(writer, "createdAt", createdAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));

            writer.WriteStartElement("traceFormat", InkNamespace);
            WriteChannel(writer, "X");
            WriteChannel(writer, "Y");
            WriteChannel(writer, "T");
            WriteChannel(writer, "P");
            WriteChannel(writer, "H", "boolean");
            WriteChannel(writer, "W");
            WriteChannel(writer, "TX");
            WriteChannel(writer, "TY");
            writer.WriteEndElement();

            for (int strokeIndex = 0; strokeIndex < strokes.Count; strokeIndex++)
            {
                InkStroke stroke = strokes[strokeIndex];
                writer.WriteStartElement("trace", InkNamespace);
                writer.WriteAttributeString("id", strokeIndex.ToString(CultureInfo.InvariantCulture));
                writer.WriteAttributeString("color", stroke.Attributes.Color.PackedArgb.ToString("x8", CultureInfo.InvariantCulture));
                writer.WriteAttributeString("baseWidth", Number(stroke.Attributes.BaseWidth));
                writer.WriteAttributeString("highlighter", XmlConvert.ToString(stroke.Attributes.IsHighlighter));
                writer.WriteAttributeString("taperKind", stroke.Attributes.TaperKind.ToString());
                writer.WriteAttributeString("nib", stroke.Attributes.Nib.ToString());
                writer.WriteAttributeString("nibRotation", Number(stroke.Attributes.NibRotation));

                for (int pointIndex = 0; pointIndex < stroke.Points.Count; pointIndex++)
                {
                    if (pointIndex > 0) writer.WriteString(",");
                    InkPoint point = stroke.Points[pointIndex];
                    writer.WriteString(string.Join(" ",
                        Number(point.X),
                        Number(point.Y),
                        Number(point.TimeMs),
                        Number(point.Pressure),
                        XmlConvert.ToString(point.HasPressure),
                        Number(point.Width),
                        Number(point.TiltX),
                        Number(point.TiltY)));
                }

                writer.WriteEndElement();
            }

            writer.WriteEndElement();
            writer.WriteEndDocument();
        }

        return buffer.ToArray();
    }

    private static void WriteAnnotation(XmlWriter writer, string type, string value)
    {
        writer.WriteStartElement("annotation", InkNamespace);
        writer.WriteAttributeString("type", type);
        writer.WriteString(value);
        writer.WriteEndElement();
    }

    private static void WriteChannel(XmlWriter writer, string name, string type = "decimal")
    {
        writer.WriteStartElement("channel", InkNamespace);
        writer.WriteAttributeString("name", name);
        writer.WriteAttributeString("type", type);
        writer.WriteEndElement();
    }

    private static string Number(float value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static async Task RebuildManifestAsync(string root, string trainingDirectory, CancellationToken cancellationToken)
    {
        var entries = new List<ManifestEntry>();
        foreach (string inkMlPath in Directory.EnumerateFiles(trainingDirectory, "*.inkml", SearchOption.TopDirectoryOnly)
                     .OrderBy(path => path, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            XDocument document = XDocument.Load(inkMlPath, LoadOptions.None);
            XElement ink = document.Root ?? throw new InvalidDataException($"InkML 根节点缺失：{inkMlPath}");
            string sampleId = ink.Elements(XName.Get("annotation", InkNamespace))
                .FirstOrDefault(annotation => (string)annotation.Attribute("type") == "sampleId")?.Value
                ?? Path.GetFileNameWithoutExtension(inkMlPath);
            string label = ink.Elements(XName.Get("annotation", InkNamespace))
                .FirstOrDefault(annotation => (string)annotation.Attribute("type") == "normalizedLabel")?.Value
                ?? throw new InvalidDataException($"InkML 标注缺失：{inkMlPath}");
            entries.Add(new ManifestEntry(sampleId, "train",
                Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(label)))));
        }

        string manifestPath = Path.Combine(root, ManifestName);
        string temporaryManifestPath = manifestPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var stream = new FileStream(temporaryManifestPath, FileMode.CreateNew, FileAccess.Write,
                             FileShare.None, 32 * 1024, FileOptions.Asynchronous | FileOptions.WriteThrough))
            await using (var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
            {
                foreach (ManifestEntry entry in entries)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await writer.WriteLineAsync(JsonSerializer.Serialize(entry)).ConfigureAwait(false);
                }
                await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporaryManifestPath, manifestPath, overwrite: true);
        }
        catch
        {
            if (File.Exists(temporaryManifestPath)) File.Delete(temporaryManifestPath);
            throw;
        }
    }

    private sealed record ManifestEntry(string SampleId, string Source, string LabelHash);
}
