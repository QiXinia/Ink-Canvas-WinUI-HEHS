using InkCanvas.Core.Imaging;
using System.IO.Compression;

namespace InkCanvas.Features.Board;

public sealed partial class BoardService
{
    private static async Task WritePdfPageSourcesAsync(ZipArchive archive, IEnumerable<BoardPageFile> pages, CancellationToken token)
    {
        var written = new HashSet<string>(StringComparer.Ordinal);
        int remaining = BoardPdfPageReference.MaximumBytes;
        foreach (var image in pages.SelectMany(page => page.Images))
        {
            token.ThrowIfCancellationRequested();
            if (image.PdfPageSource is not { } source || source.Reference != image.PdfPageReference ||
                source.Reference.Length > remaining || !source.Validate(token) || !written.Add(source.Reference.Sha256)) continue;
            remaining -= source.Reference.Length;
            var entry = archive.CreateEntry(source.Reference.EntryName, CompressionLevel.NoCompression);
            await using var content = entry.Open();
            await content.WriteAsync(source.Data, token).ConfigureAwait(false);
        }
    }

    private static async Task ReadPdfPageSourcesAsync(IReadOnlyDictionary<string, ZipArchiveEntry> entries,
        IEnumerable<BoardPageFile> pages, CancellationToken token)
    {
        int remaining = BoardPdfPageReference.MaximumBytes;
        var loaded = new Dictionary<BoardPdfPageReference, BoardPdfPage>();
        foreach (var image in pages.SelectMany(page => page.Images))
        {
            token.ThrowIfCancellationRequested();
            if (image.PdfPageReference is not { } reference) continue;
            if (!loaded.TryGetValue(reference, out var source))
            {
                if (reference.Length <= remaining && entries.TryGetValue(reference.EntryName, out var entry) &&
                    entry.Length == reference.Length)
                {
                    remaining -= reference.Length;
                    try
                    {
                        var bytes = new byte[reference.Length];
                        await using var stream = entry.Open();
                        await stream.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
                        source = BoardPdfPage.TakeOwnership(bytes, reference);
                        if (source is not null && !source.Validate(token)) source = null;
                    }
                    catch (Exception error) when (error is IOException or InvalidDataException) { }
                }
                loaded.Add(reference, source);
            }
            image.PdfPageSource = source;
        }
    }
}
