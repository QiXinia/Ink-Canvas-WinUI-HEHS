using InkCanvas.Core.Ink;
using InkCanvas.Ink;

namespace InkCanvas.Features.Board;

/// <summary>Separates strokes that must be painted in the page from those that can float above it.</summary>
public static class BoardPdfLayers
{
    public static HashSet<InkStroke> MergedInk(IReadOnlyList<DrawingObject> objects, Rect page,
        CancellationToken token = default, int maxPoints = int.MaxValue, int maxStrokes = int.MaxValue)
    {
        token.ThrowIfCancellationRequested();
        var merged = new HashSet<InkStroke>();
        Coverage coverage = null;
        bool fixedBelow = !Valid(page);
        // PDF annotations always paint above the page. A fixed stroke, in turn, may cover
        // earlier strokes even if none of those touch the object that required the merge.
        for (int i = objects.Count - 1; i >= 0; i--)
        {
            token.ThrowIfCancellationRequested();
            var entry = objects[i];
            if (entry.Stroke is not { } stroke)
            {
                if (fixedBelow || entry.Element is null or { IsPageBackground: true } or IImageSelectionElement { Opacity: <= 0 }) continue;
                var box = entry.Element.Bounds;
                if (!Valid(box)) fixedBelow = true;
                else (coverage ??= new Coverage(page)).Add(box);
                continue;
            }
            if (stroke.Count == 0) continue;
            if (fixedBelow) { merged.Add(stroke); continue; }

            int last = i;
            long points = stroke.Count;
            var bounds = stroke.Bounds;
            // Contours of a shape must remain editable as a unit.
            if (stroke.ShapeSource is { } source && source.GroupId != Guid.Empty)
            {
                while (i > 0 && objects[i - 1].Stroke?.ShapeSource?.GroupId == source.GroupId)
                {
                    token.ThrowIfCancellationRequested();
                    var part = objects[--i].Stroke;
                    if (part.Count == 0) continue;
                    points += part.Count;
                    bounds = bounds.Union(part.Bounds);
                }
            }
            if (!Valid(bounds)) fixedBelow = true;
            if (!fixedBelow && points <= maxPoints && last - i + 1 <= maxStrokes && coverage?.Intersects(bounds) != true)
            {
                maxPoints -= (int)points;
                maxStrokes -= last - i + 1;
                continue;
            }
            for (int j = i; j <= last; j++)
                if (objects[j].Stroke.Count > 0) merged.Add(objects[j].Stroke);
            if (!fixedBelow) (coverage ??= new Coverage(page)).Add(bounds);
        }
        return merged;
    }

    private static bool Valid(Rect rect) => !rect.IsEmpty && float.IsFinite(rect.Left) && float.IsFinite(rect.Top)
        && float.IsFinite(rect.Width) && float.IsFinite(rect.Height);

    // Bound the work and memory for dense overlapping pages. Each cell keeps exact rectangles
    // until full, then a conservative envelope. A crowded cell may keep extra ink in the page.
    private sealed class Coverage(Rect page)
    {
        private const int Side = 32;
        private const int Capacity = 8;
        private readonly List<Rect>[] _cells = new List<Rect>[Side * Side];

        private static int Cell(float value, float origin, float span)
            => (int)Math.Clamp(((double)value - origin) * Side / span, 0, Side - 1);

        public void Add(Rect bounds) => Visit(bounds, true);
        public bool Intersects(Rect bounds) => Visit(bounds, false);

        private bool Visit(Rect bounds, bool add)
        {
            int x0 = Cell(bounds.Left, page.Left, page.Width), x1 = Cell(bounds.Right, page.Left, page.Width);
            int y0 = Cell(bounds.Top, page.Top, page.Height), y1 = Cell(bounds.Bottom, page.Top, page.Height);
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                ref var cell = ref _cells[y * Side + x];
                if (add)
                {
                    cell ??= new List<Rect>();
                    if (cell.Count < Capacity) cell.Add(bounds);
                    else cell[0] = cell[0].Union(bounds);
                }
                else if (cell is not null)
                {
                    foreach (var rect in cell)
                        if (rect.Intersects(bounds)) return true;
                }
            }
            return false;
        }
    }
}
