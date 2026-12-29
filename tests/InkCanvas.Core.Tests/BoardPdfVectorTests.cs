using System.IO.Compression;
using System.Text;
using InkCanvas.Core.Imaging;
using InkCanvas.Features.Board;
using InkCanvas.Pdf;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using Xunit;

namespace InkCanvas.Core.Tests;

public sealed class BoardPdfVectorTests
{
    private static readonly byte[] Preview = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+/N3sAAAAASUVORK5CYII=");

    [Fact]
    public async Task ExtractionKeepsOnlyTheSelectedPageAndItsDrawing()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(directory.FullName, "source.pdf");
            using (var document = new PdfDocument())
            {
                document.Info.Author = "Synthetic source metadata";
                AddPage(document, "First-only", 14);
                AddPage(document, "Second-only", 24);
                document.Save(path);
            }
            byte[] original = await File.ReadAllBytesAsync(path);
            using var source = await PdfAnnotationFile.OpenAsync(path);
            using var extractor = PdfBoardPageExtractor.Open(source);
            Assert.NotNull(extractor);
            var embedded = Assert.IsType<BoardPdfPage>(extractor.Extract(1, 90, 1024 * 1024, CancellationToken.None));
            using var input = PdfBoardPageExtractor.OpenBytes(embedded);
            using var selected = PdfReader.Open(input, PdfDocumentOpenMode.Import);
            Assert.True(PdfBoardPageExtractor.IsPassive(embedded, CancellationToken.None),
                $"Catalog: {string.Join(", ", selected.Internals.Catalog.Elements.Keys)}; " +
                $"page: {string.Join(", ", selected.Pages[0].Elements.Keys)}; " +
                $"objects: {selected.Internals.GetAllObjects().Length}");
            Assert.Equal(1, selected.PageCount);
            Assert.Equal(90, selected.Pages[0].Rotate);
            Assert.NotEqual("Synthetic source metadata", selected.Info.Author);
            string text = Encoding.ASCII.GetString(selected.Pages[0].Contents.CreateSingleContent().Stream.UnfilteredValue);
            Assert.Contains("Second-only", text);
            Assert.DoesNotContain("First-only", text);
            Assert.Equal(original, await File.ReadAllBytesAsync(path));
        }
        finally { directory.Delete(recursive: true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EmbeddedSourceRejectsPartialCropsAndPageActions(bool crop)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(directory.FullName, "restricted.pdf");
            using (var document = new PdfDocument())
            {
                var page = AddPage(document, "Page", 14);
                if (crop) page.CropBox = new PdfRectangle(new XRect(12, 10, 100, 90));
                else page.Elements["/AA"] = new PdfDictionary(document);
                document.Save(path);
            }
            using var source = await PdfAnnotationFile.OpenAsync(path);
            using var extractor = PdfBoardPageExtractor.Open(source);
            Assert.NotNull(extractor);
            Assert.Null(extractor.Extract(0, 0, 1024 * 1024, CancellationToken.None));
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public async Task ArchiveDeduplicatesSourcesAndDoesNotIncludeOtherPages()
    {
        using var validator = BoardPdfPage.RegisterValidator(PdfBoardPageExtractor.IsPassive);
        var directory = Directory.CreateTempSubdirectory();
        var board = new BoardService();
        var reopened = new BoardService();
        try
        {
            string full = Path.Combine(directory.FullName, "board.icink"), single = Path.Combine(directory.FullName, "page.icink");
            var first = CreateSource("First", 14);
            var second = CreateSource("Second", 24);
            Assert.True(board.AddImage(Image(first)));
            Assert.True(board.AddImage(Image(first)));
            Assert.True(board.InsertPageAfterCurrent());
            Assert.True(board.AddImage(Image(second)));
            await board.SaveBoardAsync(full);
            await board.SavePageAsync(single);
            using (var archive = ZipFile.OpenRead(full))
                Assert.Equal(2, archive.Entries.Count(entry => entry.FullName.StartsWith("pdf-source/", StringComparison.Ordinal)));
            using (var archive = ZipFile.OpenRead(single))
            {
                var only = Assert.Single(archive.Entries, entry => entry.FullName.StartsWith("pdf-source/", StringComparison.Ordinal));
                Assert.Equal(second.Reference.EntryName, only.FullName);
            }
            await reopened.LoadBoardAsync(full);
            var images = reopened.GetPageInfo(0).Images;
            Assert.Equal(first.Reference, images[0].PdfPageSource.Reference);
            Assert.Same(images[0].PdfPageSource, images[1].PdfPageSource);
            Assert.Equal(Preview, images[0].Data);

            using (var archive = ZipFile.Open(full, ZipArchiveMode.Update))
            {
                archive.GetEntry(first.Reference.EntryName)!.Delete();
                using var invalid = archive.CreateEntry(first.Reference.EntryName).Open();
                byte[] copy = first.Data.ToArray();
                copy[^1] ^= 1;
                await invalid.WriteAsync(copy);
            }
            await reopened.LoadBoardAsync(full);
            Assert.All(reopened.GetPageInfo(0).Images, image =>
            {
                Assert.Null(image.PdfPageSource);
                Assert.Equal(Preview, image.Data);
            });
            Assert.Equal(second.Reference, Assert.Single(reopened.GetPageInfo(1).Images).PdfPageSource.Reference);
        }
        finally
        {
            foreach (var page in board.Pages.Concat(reopened.Pages)) page.Dispose();
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("action")]
    [InlineData("detached")]
    [InlineData("unindexed")]
    [InlineData("author")]
    [InlineData("tail")]
    [InlineData("incremental")]
    [InlineData("resource-metadata")]
    [InlineData("content-metadata")]
    public async Task CorrectlyHashedExternalSourceCannotCarryNonPageData(string variant)
    {
        using var validator = BoardPdfPage.RegisterValidator(PdfBoardPageExtractor.IsPassive);
        Assert.True(PdfBoardPageExtractor.IsPassive(CreateExternalSource("safe"), CancellationToken.None));
        var source = CreateExternalSource(variant);
        Assert.NotNull(BoardPdfPage.TakeOwnership(source.Data.ToArray(), source.Reference));
        Assert.False(PdfBoardPageExtractor.IsPassive(source, CancellationToken.None));

        var directory = Directory.CreateTempSubdirectory();
        var board = new BoardService();
        var reopened = new BoardService();
        try
        {
            string archivePath = Path.Combine(directory.FullName, "outside.icink");
            string saved = Path.Combine(directory.FullName, "saved.icink");
            Assert.True(board.AddImage(Image(source)));
            await board.SaveBoardAsync(archivePath);
            using (var archive = ZipFile.Open(archivePath, ZipArchiveMode.Update))
            {
                Assert.Null(archive.GetEntry(source.Reference.EntryName));
                await using var entry = archive.CreateEntry(source.Reference.EntryName).Open();
                await entry.WriteAsync(source.Data);
            }
            await reopened.LoadBoardAsync(archivePath);
            var image = Assert.Single(reopened.GetPageInfo(0).Images);
            Assert.Equal(Preview, image.Data);
            Assert.Null(image.PdfPageSource);
            await reopened.SaveBoardAsync(saved);
            using var output = ZipFile.OpenRead(saved);
            Assert.Null(output.GetEntry(source.Reference.EntryName));
        }
        finally
        {
            foreach (var page in board.Pages.Concat(reopened.Pages)) page.Dispose();
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("pdf:Keywords", "pdf:PrivateX")]
    [InlineData("<pdf:Keywords></pdf:Keywords>\r\n      </rdf:Description>", "<pdf:Keywords>XY</pdf:Keywords>\r\n    </rdf:Description>")]
    public void UnexpectedXmpCannotAccompanyAnOtherwiseValidPage(string original, string replacement)
    {
        var source = CreateSource("Synthetic", 14);
        Assert.True(PdfBoardPageExtractor.IsPassive(source, CancellationToken.None));
        string pdf = Encoding.Latin1.GetString(source.Data.Span);
        Assert.Contains(original, pdf);
        Assert.Equal(original.Length, replacement.Length);
        var altered = BoardPdfPage.TakeOwnership(Encoding.Latin1.GetBytes(pdf.Replace(original, replacement, StringComparison.Ordinal)));
        Assert.False(PdfBoardPageExtractor.IsPassive(altered, CancellationToken.None));
    }

    private static BoardPdfPage CreateExternalSource(string variant)
    {
        const string drawing = "0 0 0 rg 14 12 20 25 re f\n";
        var pdf = new StringBuilder("%PDF-1.7\n%\u0081\u0081\u0081\u0081\n");
        var offsets = new List<int>();
        AddObject("<< /Type /Catalog /Pages 2 0 R" + (variant == "action" ? " /OpenAction 5 0 R" : "") + " >>");
        AddObject("<< /Type /Pages /Count 1 /Kids [3 0 R] >>");
        AddObject("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 240 140] /Contents 4 0 R /Resources <<" +
            (variant == "resource-metadata" ? " /PrivatePayload 5 0 R" : "") + " >> >>");
        string property = variant == "content-metadata" ? " /PrivatePayload 5 0 R" : "";
        AddObject($"<< /Length {drawing.Length}{property} >>\nstream\n{drawing}endstream");
        switch (variant)
        {
            case "action": AddObject("<< /Type /Action /S /JavaScript /JS (synthetic text) >>"); break;
            case "detached":
            case "content-metadata":
            case "resource-metadata": AddObject("<< /Synthetic (detached text) >>"); break;
            case "unindexed": pdf.Append("9 0 obj\n<< /Synthetic (unindexed text) >>\nendobj\n"); break;
            case "author": AddObject("<< /Author (synthetic private author) >>"); break;
        }
        int xref = pdf.Length;
        pdf.Append($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (int offset in offsets) pdf.Append($"{offset:D10} 00000 n \n");
        pdf.Append($"trailer\n<< /Root 1 0 R /Size {offsets.Count + 1}");
        if (variant == "author") pdf.Append(" /Info 5 0 R");
        if (variant == "incremental") pdf.Append(" /Prev 9");
        pdf.Append($" >>\nstartxref\n{xref}\n%%EOF\n");
        if (variant == "tail") pdf.Append("synthetic trailing text\n");
        return BoardPdfPage.TakeOwnership(Encoding.Latin1.GetBytes(pdf.ToString()));

        void AddObject(string body)
        {
            offsets.Add(pdf.Length);
            pdf.Append($"{offsets.Count} 0 obj\n{body}\nendobj\n");
        }
    }

    private static PdfPage AddPage(PdfDocument document, string marker, int x)
    {
        var page = document.AddPage();
        page.Width = XUnit.FromPoint(240);
        page.Height = XUnit.FromPoint(140);
        page.Contents.AppendContent().CreateStream(Encoding.ASCII.GetBytes($"% {marker}\n0 0 0 rg {x} 12 20 25 re f\n"));
        return page;
    }

    private static BoardPdfPage CreateSource(string marker, int x)
    {
        using var document = new PdfDocument();
        AddPage(document, marker, x);
        using var stream = new MemoryStream();
        document.Save(stream, false);
        return BoardPdfPage.TakeOwnership(stream.ToArray());
    }

    private static BoardImageAsset Image(BoardPdfPage source) => new()
    {
        Data = Preview, Width = 320, Height = 186,
        Metadata = source.Reference.ToMetadata(), PdfPageSource = source,
    };
}
