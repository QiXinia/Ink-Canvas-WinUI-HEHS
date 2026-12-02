using System.IO.Compression;
using InkCanvas.Core.Ink;
using PdfSharp.Pdf;

namespace InkCanvas.Pdf;

// Optional annotation data for filled rings owned by an external shape provider.
// The stroke stream retains its existing encoding for older Ink Canvas readers.
internal static class PdfInkContours
{
    public static byte[] Encode(IReadOnlyList<InkStroke> strokes, CancellationToken token)
    {
        if (!strokes.Any(stroke => stroke.ShapeSource?.FilledContourLengths is { Length: > 0 })) return null;
        using var output = new MemoryStream();
        using (var compressor = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
        using (var writer = new BinaryWriter(compressor))
        {
            for (int index = 0; index < strokes.Count; index++)
            {
                token.ThrowIfCancellationRequested();
                var stroke = strokes[index];
                if (stroke.ShapeSource?.FilledContourLengths is not { Length: > 0 }) continue;
                var lengths = stroke.FillContours().Select(ring => ring.Count).ToArray();
                if (lengths.Length == 0) continue;
                writer.Write(index);
                writer.Write(lengths.Length);
                foreach (int length in lengths) writer.Write(length);
            }
            writer.Write(-1);
        }
        return output.ToArray();
    }

    public static void Restore(PdfDictionary data, IReadOnlyList<InkStroke> strokes, CancellationToken token)
    {
        if (data?.Stream is not { } stream || data.Elements.GetName("/Filter") != "/FlateDecode") return;
        using var input = new MemoryStream(stream.Value, writable: false);
        using var decompressor = new ZLibStream(input, CompressionMode.Decompress);
        using var reader = new BinaryReader(decompressor);
        try
        {
            int previous = -1;
            for (int index = reader.ReadInt32(); index != -1; index = reader.ReadInt32())
            {
                token.ThrowIfCancellationRequested();
                if (index <= previous || index >= strokes.Count || strokes[index].ShapeSource is not { } source) return;
                previous = index;
                int count = reader.ReadInt32();
                var stroke = strokes[index];
                if (count <= 0 || count > stroke.Count / 3) return;
                var lengths = new int[count];
                int remaining = stroke.Count;
                for (int ring = 0; ring < lengths.Length; ring++)
                {
                    int length = reader.ReadInt32();
                    if (length < 3 || length > remaining) return;
                    lengths[ring] = length;
                    remaining -= length;
                }
                if (remaining != 0) return;
                stroke.ShapeSource = source with { FilledContourLengths = lengths };
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException)
        {
            // Keep the core ink available if optional contour data is truncated.
        }
    }
}
