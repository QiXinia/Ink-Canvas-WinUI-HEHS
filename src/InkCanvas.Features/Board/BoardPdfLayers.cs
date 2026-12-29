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
        var fixedGroups = new HashSet<ShapeGroup>();
        for (int pass = 0; pass < 3; pass++)
        {
            var merged = Classify(objects, page, token, maxPoints, maxStrokes, fixedGroups);
            int before = fixedGroups.Count;
            foreach (var stroke in merged)
            {
                token.ThrowIfCancellationRequested();
                if (GroupOf(stroke) is { } group) fixedGroups.Add(group);
            }
            if (before == fixedGroups.Count) return merged;
            // A newly fixed contour may cover older ink. Repeat only when a shape straddles both layers.
            bool split = false;
            foreach (var item in objects)
            {
                token.ThrowIfCancellationRequested();
                if (item.Stroke is { Count: > 0 } stroke && GroupOf(stroke) is { } group &&
                    fixedGroups.Contains(group) && !merged.Contains(stroke)) { split = true; break; }
            }
            if (!split) return merged;
        }
        // Bound long chains of interleaved shapes while preserving the paint order of ungrouped ink.
        return Classify(objects, page, token, maxPoints, maxStrokes, fixedGroups, allGroupsFixed: true);
    }

    private readonly record struct ShapeGroup(Guid Id, int Layer, string Provider);
    private static ShapeGroup? GroupOf(InkStroke stroke) =>
        stroke?.ShapeSource is { } source && source.GroupId != Guid.Empty
            ? new ShapeGroup(source.GroupId, stroke.InkLayerIndex, source.Provider) : null;

    private static HashSet<InkStroke> Classify(IReadOnlyList<DrawingObject> objects, Rect page,
        CancellationToken token, int maxPoints, int maxStrokes, HashSet<ShapeGroup> fixedGroups, bool allGroupsFixed = false)
    {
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

            int last = i, count = 1;
            long points = stroke.Count;
            var bounds = stroke.Bounds;
            // Contours of a shape must remain editable as a unit.
            var group = GroupOf(stroke);
            if (group.HasValue)
            {
                while (i > 0 && GroupOf(objects[i - 1].Stroke) == group)
                {
                    token.ThrowIfCancellationRequested();
                    var part = objects[--i].Stroke;
                    if (part.Count == 0) continue;
                    count++;
                    points += part.Count;
                    bounds = bounds.Union(part.Bounds);
                }
            }
            if (!Valid(bounds)) fixedBelow = true;
            bool mustMerge = group.HasValue && (allGroupsFixed || fixedGroups.Contains(group.Value));
            if (!fixedBelow && !mustMerge && points <= maxPoints && count <= maxStrokes && coverage?.Intersects(bounds) != true)
            {
                maxPoints -= (int)points;
                maxStrokes -= count;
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
