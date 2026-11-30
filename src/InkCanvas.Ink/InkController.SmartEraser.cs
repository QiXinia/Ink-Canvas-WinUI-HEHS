using System.Numerics;
using InkCanvas.Core.Ink;

namespace InkCanvas.Ink;

public sealed partial class InkController
{
    private readonly List<InkStroke> _smartCandidates = new();
    private readonly List<InkStroke> _smartNearbyCandidates = new();
    private InkDocument _smartContextDocument;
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
            _smartHoverRadius = SmartRadiusAt(ToWorld(pointer), Document);
    }

    private float SmartRadiusAt(Vector2 point, InkDocument ink)
    {
        float maximum = Math.Max(1, EraserRadius);
        float guard = Math.Max(1.25f, maximum * .08f);
        float first = maximum + guard, second = first;
        float minimum = Math.Min(maximum, Math.Max(1.5f, maximum * .12f));
        Guid nearest = Guid.Empty;
        _smartNearbyCandidates.Clear();
        var extent = new Rect(point.X, point.Y, point.X, point.Y).Inflate(second);
        ink.FindCandidates(extent, ActiveInkLayer, _smartNearbyCandidates);
        foreach (var stroke in _smartNearbyCandidates)
        {
            if (!stroke.Bounds.Inflate(second).Contains(point)) continue;
            float clearance = StrokeEraser.Clearance(stroke, point, second);
            var group = stroke.ShapeSource?.GroupId ?? stroke.Id;
            if (group == nearest) first = Math.Min(first, clearance);
            else if (clearance < first)
            {
                second = first;
                first = clearance;
                nearest = group;
            }
            else second = Math.Min(second, clearance);
            if (second <= minimum + guard) break;
        }
        _smartNearbyCandidates.Clear();

        // Leave a buffer before the second independent object. The precision limit
        // still lets the user intentionally erase through overlapping ink.
        return Math.Clamp(second - guard, minimum, maximum);
    }

    private bool EraseSmartSweep(Vector2 from, Vector2 to)
    {
        if (from == to && _gestureEraserRadius.HasValue) return false;
        float length = Vector2.Distance(from, to);
        if (!float.IsFinite(length)) return false;
        if (_smartContextDocument is null)
        {
            // Keep the original ink as the reference so its fragments cannot alter the radius.
            _smartContextDocument = new InkDocument();
            _smartContextDocument.AddRange(_eraseBeforeSnapshot);
        }

        var sweep = new Rect(Math.Min(from.X, to.X), Math.Min(from.Y, to.Y), Math.Max(from.X, to.X), Math.Max(from.Y, to.Y));
        _smartCandidates.Clear();
        Document.FindCandidates(sweep.Inflate(Math.Max(1, EraserRadius)), ActiveInkLayer, _smartCandidates);

        HashSet<Guid> cutGroups = null;
        bool changed = false;
        float radius = _gestureEraserRadius ?? SmartRadiusAt(from, _smartContextDocument);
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
                    radius = SmartRadiusAt(point, _smartContextDocument);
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
                _gestureEraserRadius = traversed == length ? radius : SmartRadiusAt(to, _smartContextDocument);
                if (cutGroups is not null) FreezeCutShapeGroups(cutGroups);
            }
            finally { update?.Dispose(); }
        }
        else _gestureEraserRadius = SmartRadiusAt(to, _smartContextDocument);
        _smartCandidates.Clear();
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
        _smartContextDocument = null;
        _smartCandidates.Clear();
        _smartNearbyCandidates.Clear();
    }
}
