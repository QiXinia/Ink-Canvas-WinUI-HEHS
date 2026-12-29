using InkCanvas.Core.Ink;

namespace InkCanvas.Pdf;

/// <summary>Older Harmony PDFs repeated a session-local four-byte ID four times.
/// Separate strokes can therefore share an ID when two edits came from different sessions.</summary>
internal static class PdfInkIdentities
{
    public static IReadOnlyList<InkStroke> Restore(IReadOnlyList<IReadOnlyList<InkStroke>> stamps, CancellationToken token)
    {
        var strokes = new List<InkStroke>();
        var indices = new Dictionary<Guid, int>(IdComparer.Instance);
        var collisions = new Dictionary<int, List<int>>();
        int remaining = PdfInkCodec.MaximumPoints;
        foreach (var stamp in stamps)
        foreach (var stroke in stamp)
        {
            token.ThrowIfCancellationRequested();
            if (indices.TryAdd(stroke.Id, strokes.Count))
            {
                strokes.Add(stroke);
                continue;
            }
            int first = indices[stroke.Id];
            if (!IsLegacy(stroke.Id))
            {
                // A later edit of an ordinary UUID replaces the previous state.
                strokes[first] = stroke;
                continue;
            }
            if (!collisions.TryGetValue(first, out var candidates))
                collisions[first] = candidates = [first];
            int previous = -1;
            foreach (int index in candidates)
            {
                if (strokes[index].Count != stroke.Count || remaining < stroke.Count) continue;
                remaining -= stroke.Count;
                if (!SameInk(strokes[index], stroke, token)) continue;
                previous = index;
                break;
            }
            if (previous >= 0)
            {
                // Matching content may have moved within the drawing order.
                strokes[previous].LayerOrder = stroke.LayerOrder;
                continue;
            }
            // Bound comparisons on malformed files. Retain an unverified fragment instead of losing it.
            if (candidates.Count < 16) candidates.Add(strokes.Count);
            strokes.Add(stroke.Clone(preserveId: false));
        }
        return InkStroke.InDrawingOrder(strokes).ToArray();
    }

    private static bool IsLegacy(Guid id)
    {
        Span<byte> bytes = stackalloc byte[16];
        id.TryWriteBytes(bytes);
        return bytes[..12].SequenceEqual(bytes[4..]);
    }

    private static bool SameInk(InkStroke left, InkStroke right, CancellationToken token)
    {
        var a = left.Attributes;
        var b = right.Attributes;
        if (left.InkLayerIndex != right.InkLayerIndex || left.IsRecognizedShape != right.IsRecognizedShape ||
            a.Color != b.Color || a.BaseWidth != b.BaseWidth || a.IsHighlighter != b.IsHighlighter ||
            a.HighlighterAlpha != b.HighlighterAlpha || a.TaperKind != b.TaperKind || a.Nib != b.Nib ||
            a.NibRotation != b.NibRotation || a.InkWash != b.InkWash || a.InkWashSeed != b.InkWashSeed) return false;
        for (int i = 0; i < left.Count; i++)
        {
            if ((i & 1023) == 0) token.ThrowIfCancellationRequested();
            var p = left.Points[i];
            var q = right.Points[i];
            if (p.X != q.X || p.Y != q.Y || p.Pressure != q.Pressure || p.Width != q.Width || p.TimeMs != q.TimeMs ||
                p.HasPressure != q.HasPressure || p.TiltX != q.TiltX || p.TiltY != q.TiltY) return false;
        }
        var x = left.ShapeSource;
        var y = right.ShapeSource;
        return x?.GroupId == y?.GroupId && x?.Provider == y?.Provider && x?.Definition == y?.Definition &&
            (x?.FilledContourLengths).AsSpan().SequenceEqual(y?.FilledContourLengths) &&
            left.ExportObjectFrame().AsSpan().SequenceEqual(right.ExportObjectFrame());
    }

    // XORing the four words of a GUID gives the same hash for every legacy stroke.
    private sealed class IdComparer : IEqualityComparer<Guid>
    {
        public static readonly IdComparer Instance = new();
        public bool Equals(Guid x, Guid y) => x == y;
        public int GetHashCode(Guid id)
        {
            Span<byte> bytes = stackalloc byte[16];
            id.TryWriteBytes(bytes);
            var hash = new HashCode();
            hash.AddBytes(bytes);
            return hash.ToHashCode();
        }
    }
}
