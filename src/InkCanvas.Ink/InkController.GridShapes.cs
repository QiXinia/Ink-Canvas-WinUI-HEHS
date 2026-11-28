using System.Numerics;
using InkCanvas.Core.History;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Selection;
using InkCanvas.Core.Shapes;

namespace InkCanvas.Ink;

public sealed partial class InkController
{
    private Guid? _gridOptionsRequest;
    private GridShapeAdjustment _gridAdjustment;

    public (Guid Id, ShapeDefinition Definition)? SelectedGridShape
        => SingleSelectedShape is { Geometry: { } definition } source && ShapeGenerator.IsGridShape(definition.Kind)
            ? (source.GroupId, definition) : null;

    public bool TakeGridOptionsRequest(Guid id)
    {
        if (_gridOptionsRequest != id) return false;
        _gridOptionsRequest = null;
        return true;
    }

    private void SelectDrawnGrid(IReadOnlyList<InkStroke> strokes)
    {
        // PDF can route parts of the committed drawing to other pages before the selection opens.
        var members = strokes.ToHashSet();
        int present = Document.Strokes.Count(stroke => InActiveInkLayer(stroke) && members.Contains(stroke));
        if (present != strokes.Count)
        {
            Tool = InkTool.Pen;
            return;
        }
        Tool = InkTool.Select;
        ClearSelection();
        Selection.AddRange(strokes);
        _gridOptionsRequest = strokes[0].ShapeSource.GroupId;
        SelectionChanged?.Invoke();
        Invalidated?.Invoke();
    }

    private SelectionFrame? GetGridSelectionFrame()
    {
        if (SelectedGridShape is not { } grid) return null;
        var points = grid.Definition.Parameters;
        return new SelectionFrame(new Rect(MathF.Min(points[0], points[2]), MathF.Min(points[1], points[3]),
            MathF.Max(points[0], points[2]), MathF.Max(points[1], points[3])), grid.Definition.Matrix);
    }

    public void AdjustGridShape(Guid id, GridShapeOptions options, object gesture = null)
    {
        if (Tool != InkTool.Select || HasActiveInteraction || Playback is not null
            || SelectedGridShape is not { } grid || grid.Id != id) return;
        options = options.Normalize();
        if (options == (grid.Definition.GridOptions ?? GridShapeOptions.Default).Normalize()) return;
        int layer = ActiveInkLayer;
        var before = Document.Strokes.Where(stroke => stroke.InkLayerIndex == layer && stroke.ShapeSource?.GroupId == id).ToList();
        if (before.Count == 0 || before.Any(stroke => stroke.ShapeSource.Geometry?.IsEditable != true)) return;
        var after = (grid.Definition with { GridOptions = options }).Generate(before[0].Attributes, id);
        if (after.Count == 0) return;
        long? order = before.Min(stroke => stroke.LayerOrder);
        foreach (var stroke in after)
        {
            stroke.InkLayerIndex = layer;
            stroke.LayerOrder = order;
        }

        var adjustment = _gridAdjustment;
        if (gesture is not null && adjustment?.Gesture == gesture && History.IsLatest(adjustment) && before.SequenceEqual(adjustment.After))
        {
            adjustment.After = after;
            adjustment.Apply();
        }
        else
        {
            adjustment = new GridShapeAdjustment(gesture, before, after, Replace);
            _gridAdjustment = gesture is null ? null : adjustment;
            adjustment.Apply();
            History.Push(adjustment);
        }

        void Replace(IReadOnlyList<InkStroke> strokes)
        {
            ReplaceShapeMembers(layer, id, strokes);
            SelectionChanged?.Invoke();
            Invalidated?.Invoke();
        }
    }

    public void EndGridShapeAdjustment(object gesture)
    {
        if (_gridAdjustment?.Gesture == gesture) _gridAdjustment = null;
    }

    private sealed class GridShapeAdjustment(object gesture, List<InkStroke> before, List<InkStroke> after,
        Action<IReadOnlyList<InkStroke>> replace) : IUndoableAction
    {
        public string Name => "grid spacing";
        public object Gesture { get; } = gesture;
        public List<InkStroke> After { get; set; } = after;
        public void Apply() => replace(After);
        public void Revert() => replace(before);
    }
}
