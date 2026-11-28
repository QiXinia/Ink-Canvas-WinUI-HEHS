using System.Numerics;
using InkCanvas.Core.Ink;

namespace InkCanvas.Ink;

public sealed partial class InkController
{
    private readonly List<InkStroke> _smartContext = new();
    private readonly List<InkStroke> _smartCandidates = new();
    private Rect _smartContextBounds;
    private long _smartCandidatesVersion = -1;
    private float? _smartHoverRadius;
    private bool _smartEraseGesture;

    /// <summary>Persistence uses the existing menu indices, including 0 for icon switching.</summary>
    public static int EraserModeSetting(InkEraserMode mode) => (int)mode + 1;

    public void ApplyEraserModeSetting(int setting)
    {
        if (setting >= 1 && setting <= EraserModeSetting(InkEraserMode.Smart)) EraserMode = (InkEraserMode)(setting - 1);
    }

    private bool UsesPointEraser => EraserMode is InkEraserMode.Area or InkEraserMode.Smart;

    private void RefreshSmartHoverRadius()
    {
        if (!_erasing && Tool == InkTool.Eraser && EraserMode == InkEraserMode.Smart && _eraserPreviewPointer is { } pointer)
            _smartHoverRadius = SmartRadiusAt(ToWorld(pointer), Document.Strokes);
    }

    private float SmartRadiusAt(Vector2 point, IReadOnlyList<InkStroke> ink)
    {
        float maximum = Math.Max(1, EraserRadius);
        float guard = Math.Max(1.25f, maximum * .08f);
        float first = maximum + guard, second = first;
        Guid nearest = Guid.Empty;
        for (int i = 0; i < ink.Count; i++)
        {
            var stroke = ink[i];
            if (!InActiveInkLayer(stroke) || !stroke.Bounds.Inflate(second).Contains(point)) continue;
            float clearance = StrokeEraser.Clearance(stroke, point);
            var group = stroke.ShapeSource?.GroupId ?? stroke.Id;
            if (group == nearest) first = Math.Min(first, clearance);
            else if (clearance < first)
            {
                second = first;
                first = clearance;
                nearest = group;
            }
            else second = Math.Min(second, clearance);
        }

        // Leave a buffer before the second independent object. The precision limit
        // still lets the user intentionally erase through overlapping ink.
        return Math.Clamp(second - guard, Math.Min(maximum, Math.Max(1.5f, maximum * .12f)), maximum);
    }

    private bool EraseSmartSweep(Vector2 from, Vector2 to)
    {
        if (from == to && _gestureEraserRadius.HasValue) return false;
        float length = Vector2.Distance(from, to);
        if (!float.IsFinite(length)) return false;
        float maximum = Math.Max(1, EraserRadius);
        var sweep = new Rect(Math.Min(from.X, to.X), Math.Min(from.Y, to.Y), Math.Max(from.X, to.X), Math.Max(from.Y, to.Y));
        var extent = sweep.Inflate(maximum + Math.Max(1.25f, maximum * .08f));
        if (_smartContextBounds.IsEmpty || !_smartContextBounds.Contains(new(extent.Left, extent.Top))
            || !_smartContextBounds.Contains(new(extent.Right, extent.Bottom)))
        {
            // Keep the original ink as the reference for this drag. Newly cut fragments
            // must not make the radius expand or count as additional neighboring objects.
            _smartContextBounds = extent.Inflate(Math.Max(64, maximum));
            _smartContext.Clear();
            foreach (var stroke in _eraseBeforeSnapshot)
                if (InActiveInkLayer(stroke) && _smartContextBounds.Intersects(stroke.Bounds)) _smartContext.Add(stroke);
            _smartCandidatesVersion = -1;
        }

        if (_smartCandidatesVersion != Document.ChangeVersion)
        {
            _smartCandidates.Clear();
            foreach (var stroke in Document.Strokes)
                if (InActiveInkLayer(stroke) && _smartContextBounds.Intersects(stroke.Bounds)) _smartCandidates.Add(stroke);
            _smartCandidatesVersion = Document.ChangeVersion;
        }

        HashSet<Guid> cutGroups = null;
        bool changed = false;
        float radius = _gestureEraserRadius ?? SmartRadiusAt(from, _smartContext);
        float traversed = 0;
        if (_smartCandidates.Count > 0)
        {
            IDisposable update = null;
            try
            {
                do
                {
                    traversed = Math.Min(length, traversed + Math.Max(1, radius * .6f));
                    var point = length > 0 ? Vector2.Lerp(from, to, traversed / length) : to;
                    radius = SmartRadiusAt(point, _smartContext);
                    for (int i = _smartCandidates.Count - 1; i >= 0; i--)
                    {
                        var stroke = _smartCandidates[i];
                        if (!stroke.Bounds.Inflate(radius).Contains(point)
                            || !StrokeEraser.EraseDisc(stroke, point, radius, out var fragments)) continue;
                        update ??= Document.DeferNotifications();
                        if (stroke.ShapeSource is { Geometry.IsEditable: true } source) (cutGroups ??= new()).Add(source.GroupId);
                        Document.Replace(stroke, fragments);
                        _smartCandidates.RemoveAt(i);
                        _smartCandidates.AddRange(fragments);
                        changed = true;
                    }
                } while (traversed < length && _smartCandidates.Count > 0);
                _gestureEraserRadius = traversed == length ? radius : SmartRadiusAt(to, _smartContext);
                _smartCandidatesVersion = Document.ChangeVersion;
                if (cutGroups is not null) FreezeCutShapeGroups(cutGroups);
            }
            finally { update?.Dispose(); }
        }
        else _gestureEraserRadius = SmartRadiusAt(to, _smartContext);
        if (changed) Invalidated?.Invoke();
        return changed;
    }

    private void FreezeCutShapeGroups(HashSet<Guid> cutGroups)
    {
        // Keep untouched parts in the same group without letting shape tools rebuild the cut.
        foreach (var stroke in Document.Strokes.Where(stroke => InActiveInkLayer(stroke)
            && stroke.ShapeSource is { Geometry.IsEditable: true } source && cutGroups.Contains(source.GroupId)).ToArray())
        {
            var copy = stroke.Clone();
            var source = stroke.ShapeSource;
            copy.ShapeSource = ShapeSource.FromGeometry(source.GroupId, source.Geometry.AsContours());
            var replacement = new[] { copy };
            TrackParallelEraseReplacement(stroke, replacement);
            Document.Replace(stroke, replacement);
        }
    }

    private void ResetSmartEraser()
    {
        _smartEraseGesture = false;
        _smartHoverRadius = null;
        _smartContextBounds = Rect.Empty;
        _smartCandidatesVersion = -1;
        _smartContext.Clear();
        _smartCandidates.Clear();
    }
}
