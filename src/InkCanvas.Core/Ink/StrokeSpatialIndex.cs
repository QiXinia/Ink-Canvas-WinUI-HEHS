namespace InkCanvas.Core.Ink;

internal sealed class StrokeSpatialIndex
{
    private const float CellSize = 256;
    private const int MaxCellsPerStroke = 64;
    private readonly record struct CellRange(int Left, int Top, int Right, int Bottom);
    private readonly Dictionary<(int X, int Y), HashSet<InkStroke>> _cells = new();
    private readonly Dictionary<InkStroke, (CellRange? Range, int Count)> _entries = new();
    private readonly HashSet<InkStroke> _wideStrokes = new();
    private readonly HashSet<InkStroke> _visited = new();

    public StrokeSpatialIndex(IEnumerable<InkStroke> strokes)
    {
        foreach (var stroke in strokes) Add(stroke);
    }

    public void Add(InkStroke stroke)
    {
        if (_entries.TryGetValue(stroke, out var entry))
        {
            _entries[stroke] = (entry.Range, entry.Count + 1);
            return;
        }
        var range = GetRange(stroke.Bounds, MaxCellsPerStroke);
        _entries.Add(stroke, (range, 1));
        if (range is not { } cells) { _wideStrokes.Add(stroke); return; }
        for (int y = cells.Top; y <= cells.Bottom; y++)
            for (int x = cells.Left; x <= cells.Right; x++)
            {
                if (!_cells.TryGetValue((x, y), out var bucket)) _cells.Add((x, y), bucket = new());
                bucket.Add(stroke);
            }
    }

    public void Remove(InkStroke stroke)
    {
        if (!_entries.TryGetValue(stroke, out var entry)) return;
        if (entry.Count > 1) _entries[stroke] = (entry.Range, entry.Count - 1);
        else RemoveAll(stroke);
    }

    public void RemoveAll(InkStroke stroke)
    {
        if (!_entries.Remove(stroke, out var entry)) return;
        if (entry.Range is not { } cells) { _wideStrokes.Remove(stroke); return; }
        for (int y = cells.Top; y <= cells.Bottom; y++)
            for (int x = cells.Left; x <= cells.Right; x++)
            {
                var bucket = _cells[(x, y)];
                bucket.Remove(stroke);
                if (bucket.Count == 0) _cells.Remove((x, y));
            }
    }

    public bool TryQuery(Rect bounds, int inkLayer, List<InkStroke> results)
    {
        if (GetRange(bounds, MaxCellsPerStroke) is not { } cells) return false;
        _visited.Clear();
        for (int y = cells.Top; y <= cells.Bottom; y++)
            for (int x = cells.Left; x <= cells.Right; x++)
                if (_cells.TryGetValue((x, y), out var bucket))
                    foreach (var stroke in bucket)
                        if (_visited.Add(stroke)) Include(stroke);
        _visited.Clear();
        foreach (var stroke in _wideStrokes) Include(stroke);
        return true;

        void Include(InkStroke stroke)
        {
            if (stroke.InkLayerIndex != inkLayer || !bounds.Intersects(stroke.Bounds)) return;
            int count = _entries[stroke].Count;
            for (int i = 0; i < count; i++) results.Add(stroke);
        }
    }

    private static CellRange? GetRange(Rect bounds, int maxCells)
    {
        float left = MathF.Floor(bounds.Left / CellSize), right = MathF.Floor(bounds.Right / CellSize);
        float top = MathF.Floor(bounds.Top / CellSize), bottom = MathF.Floor(bounds.Bottom / CellSize);
        if (!float.IsFinite(left + right + top + bottom) || left < -1_000_000 || right > 1_000_000
            || top < -1_000_000 || bottom > 1_000_000 || (right - left + 1) * (bottom - top + 1) > maxCells) return null;
        return new CellRange((int)left, (int)top, (int)right, (int)bottom);
    }
}
