using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;
using InkCanvas.AnalyticGeometry.Handwriting;
using InkCanvas.Core.Ink;
using MathInkLabelArchive = InkCanvas.AnalyticGeometry.Handwriting.MathInkLabelArchive;
using MathInkLabelArchiveImportResult = InkCanvas.AnalyticGeometry.Handwriting.MathInkLabelArchiveImportResult;
using Xunit;

namespace InkCanvas.Core.Tests;

public sealed class MathInkLabelArchiveTests
{
    [Fact]
    public async Task SavePreservesVectorPointsAndRebuildsTrainingManifest()
    {
        string root = Path.Combine(Path.GetTempPath(), "InkCanvas-MathInk-ArchiveTest-" + Guid.NewGuid().ToString("N"));
        try
        {
            var stroke = new InkStroke(new StrokeAttributes { BaseWidth = 3.5f, TaperKind = TaperKind.None });
            stroke.AddPoint(10.25f, 20.5f, .75f, 12f, hasPressure: true, tiltX: 4, tiltY: -3);
            stroke.AddPoint(30.5f, 40.75f, .5f, 25f, hasPressure: false);
            stroke.Complete();

            const string label = @"\frac{x+1}{2}";
            var receipt = await MathInkLabelArchive.SaveAsync(root, label, [stroke]);
            XDocument ink = XDocument.Load(receipt.InkMlPath);
            XNamespace ns = "http://www.w3.org/2003/InkML";
            XElement trace = Assert.Single(ink.Root!.Elements(ns + "trace"));
            Assert.Equal(label, ink.Root.Elements(ns + "annotation")
                .Single(element => (string)element.Attribute("type") == "normalizedLabel").Value);
            Assert.Equal(receipt.SampleId, ink.Root.Elements(ns + "annotation")
                .Single(element => (string)element.Attribute("type") == "sampleId").Value);
            Assert.Contains("10.25 20.5 12 0.75 true", trace.Value, StringComparison.Ordinal);
            Assert.Contains("30.5 40.75 25 0.5 false", trace.Value, StringComparison.Ordinal);

            string manifest = await File.ReadAllTextAsync(receipt.ManifestPath);
            using var row = JsonDocument.Parse(Assert.Single(manifest.Split(Environment.NewLine,
                StringSplitOptions.RemoveEmptyEntries)));
            Assert.Equal(receipt.SampleId, row.RootElement.GetProperty("SampleId").GetString());
            Assert.Equal("train", row.RootElement.GetProperty("Source").GetString());
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(label))),
                row.RootElement.GetProperty("LabelHash").GetString());
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ExportAndRepeatedImportMergeWithoutDuplicatingSamples()
    {
        string root = Path.Combine(Path.GetTempPath(), "InkCanvas-MathInk-MergeTest-" + Guid.NewGuid().ToString("N"));
        string other = Path.Combine(root, "collaborator");
        string bundle = Path.Combine(root, "collaboration.zip");
        try
        {
            var stroke = new InkStroke(new StrokeAttributes { TaperKind = TaperKind.None });
            stroke.AddPoint(1, 2, timeMs: 0);
            stroke.AddPoint(3, 4, timeMs: 8);
            stroke.Complete();

            const string mathMl = """<math xmlns="http://www.w3.org/1998/Math/MathML"><mrow><mi>x</mi><mo>+</mo><mn>1</mn></mrow></math>""";
            await MathInkLabelArchive.SaveAsync(root, "x+1", [stroke], mathMl: mathMl);
            await MathInkLabelArchive.ExportAsync(root, bundle);

            var firstImport = await MathInkLabelArchive.ImportAsync(other, bundle);
            var secondImport = await MathInkLabelArchive.ImportAsync(other, bundle);
            Assert.Equal(new MathInkLabelArchiveImportResult(1, 0, 0), firstImport);
            Assert.Equal(new MathInkLabelArchiveImportResult(0, 1, 0), secondImport);
            string sample = Assert.Single(Directory.EnumerateFiles(Path.Combine(other, "train"), "*.inkml"));
            XElement ink = XDocument.Load(sample).Root!;
            XElement annotation = Assert.Single(ink.Elements(ink.Name.Namespace + "annotationXML"));
            Assert.Equal("MathML-Presentation", (string)annotation.Attribute("encoding"));
            Assert.True(XNode.DeepEquals(XElement.Parse(mathMl), Assert.Single(annotation.Elements())));
            Assert.Single((await File.ReadAllLinesAsync(Path.Combine(other, "expressions-train.jsonl")))
                .Where(line => !string.IsNullOrWhiteSpace(line)));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task SaveRejectsMissingLabelAndEmptyInk()
    {
        string root = Path.Combine(Path.GetTempPath(), "InkCanvas-MathInk-InvalidTest-" + Guid.NewGuid().ToString("N"));
        try
        {
            await Assert.ThrowsAsync<ArgumentException>(() =>
                MathInkLabelArchive.SaveAsync(root, " ", Array.Empty<InkStroke>()));
            await Assert.ThrowsAsync<ArgumentException>(() =>
                MathInkLabelArchive.SaveAsync(root, "x+1", Array.Empty<InkStroke>()));
            Assert.False(Directory.Exists(root));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ImportReassignsConflictingIdsAndSkipsTheSameConflictOnLaterImports()
    {
        string root = Path.Combine(Path.GetTempPath(), "InkCanvas-MathInk-ConflictTest-" + Guid.NewGuid().ToString("N"));
        string original = Path.Combine(root, "original");
        string collaborator = Path.Combine(root, "collaborator");
        string destination = Path.Combine(root, "merged");
        string originalBundle = Path.Combine(root, "original.zip");
        string collaboratorBundle = Path.Combine(root, "collaborator.zip");
        string conflictBundle = Path.Combine(root, "conflict.zip");
        try
        {
            var firstStroke = Stroke((1, 2), (3, 4));
            var secondStroke = Stroke((11, 12), (13, 14));
            var first = await MathInkLabelArchive.SaveAsync(original, "x+1", [firstStroke]);
            await MathInkLabelArchive.ExportAsync(original, originalBundle);
            await MathInkLabelArchive.SaveAsync(collaborator, "x+1", [secondStroke]);
            await MathInkLabelArchive.ExportAsync(collaborator, collaboratorBundle);
            await RewriteArchiveIdAsync(collaboratorBundle, conflictBundle, first.SampleId);

            await MathInkLabelArchive.ImportAsync(destination, originalBundle);
            var firstMerge = await MathInkLabelArchive.ImportAsync(destination, conflictBundle);
            var repeatedMerge = await MathInkLabelArchive.ImportAsync(destination, conflictBundle);

            Assert.Equal(new MathInkLabelArchiveImportResult(1, 0, 1), firstMerge);
            Assert.Equal(new MathInkLabelArchiveImportResult(0, 1, 0), repeatedMerge);
            Assert.Equal(2, Directory.EnumerateFiles(Path.Combine(destination, "train"), "*.inkml").Count());
            Assert.Equal(2, (await File.ReadAllLinesAsync(Path.Combine(destination, "expressions-train.jsonl"))).Length);
            Assert.Equal(1, Directory.EnumerateFiles(Path.Combine(destination, "train"), "*.inkml")
                .Select(XDocument.Load)
                .Count(document => document.Root!.Elements(XName.Get("annotation", "http://www.w3.org/2003/InkML"))
                    .Any(annotation => (string)annotation.Attribute("type") == "sourceSampleId")));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }

        static InkStroke Stroke((float X, float Y) first, (float X, float Y) second)
        {
            var stroke = new InkStroke(new StrokeAttributes { TaperKind = TaperKind.None });
            stroke.AddPoint(first.X, first.Y);
            stroke.AddPoint(second.X, second.Y);
            stroke.Complete();
            return stroke;
        }

        static async Task RewriteArchiveIdAsync(string sourcePath, string destinationPath, string sampleId)
        {
            string manifestLine;
            byte[] inkMl;
            using (var source = ZipFile.OpenRead(sourcePath))
            {
                manifestLine = await new StreamReader(source.GetEntry("expressions-train.jsonl")!.Open()).ReadToEndAsync();
                using var memory = new MemoryStream();
                await source.Entries.Single(entry => entry.FullName.StartsWith("train/", StringComparison.Ordinal))
                    .Open().CopyToAsync(memory);
                var document = XDocument.Load(new MemoryStream(memory.ToArray()));
                document.Root!.Elements(XName.Get("annotation", "http://www.w3.org/2003/InkML"))
                    .Single(annotation => (string)annotation.Attribute("type") == "sampleId").Value = sampleId;
                using var updated = new MemoryStream();
                using (var writer = XmlWriter.Create(updated, new XmlWriterSettings { Encoding = new UTF8Encoding(false) }))
                    document.Save(writer);
                inkMl = updated.ToArray();
            }

            var row = JsonSerializer.Deserialize<ManifestEntry>(manifestLine.Trim())! with { SampleId = sampleId };
            using var result = ZipFile.Open(destinationPath, ZipArchiveMode.Create);
            var manifest = result.CreateEntry("expressions-train.jsonl");
            await using (var stream = manifest.Open())
            await using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                await writer.WriteLineAsync(JsonSerializer.Serialize(row));
            var sample = result.CreateEntry($"train/{sampleId}.inkml");
            await using (var stream = sample.Open()) await stream.WriteAsync(inkMl);
        }
    }

    private sealed record ManifestEntry(string SampleId, string Source, string LabelHash);
}
