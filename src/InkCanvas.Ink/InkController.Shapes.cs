using System.Numerics;
using InkCanvas.Core.History;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Shapes;
using InkCanvas.Platform.Windows;

namespace InkCanvas.Ink;

public sealed partial class InkController
{
    public bool ShapeEditEnabled { get; private set; }
    public Func<IPolygonExtension> GetPolygonExtension { get; set; }
    public Func<IInlineShapeProvider> GetInlineShapeProvider { get; set; }
    public IPolygonExtension PolygonExtension => GetPolygonExtension?.Invoke();
    public bool CanDrawShape(ShapeKind kind) => kind == ShapeKind.Polygon ? PolygonExtension is not null
        : !(ShapeGenerator.IsRoundedRectangle(kind) || ShapeGenerator.IsGridShape(kind) || ShapeGenerator.IsTeachingPreset(kind))
            || PolygonExtension?.AdditionalShapes.Contains(kind) == true;
    private int _polygonVertexCount = 5;
    public int PolygonVertexCount
    {
        get => _polygonVertexCount;
        set
        {
            int count = Math.Clamp(value, 3, PolygonGeometry.MaximumVertices);
            if (_polygonVertexCount == count) return;
            _polygonVertexCount = count;
            ShapeSelectionChanged?.Invoke();
        }
    }
    private uint? _shapeEditPointer;
    private int _shapeControlIndex;
    private ShapeSource _shapeEditSource;
    private List<InkStroke> _shapeEditBefore;
    private IReadOnlyList<InkStroke> _shapeEditPreview;
    private bool _shapeControlMoved;
    private bool _hasShapeConnections;
    private IInlineShapeEditor _inlineShapeDrag;
    private long _inlinePreviewAt;
    private OverlayPointer? _pendingInlineMove;
    private CancellationTokenSource _inlineCalculation;
    private bool _inlineFinishing;

    private IInlineShapeEditor InlineSelectionEditor
    {
        get
        {
            if (Selection.Count == 0 || SelectedElements.Count != 0 || Selection[0].ShapeSource is not { Geometry: null } source
                || !Selection.All(stroke => stroke.ShapeSource?.GroupId == source.GroupId)) return null;
            return GetInlineShapeProvider?.Invoke()?.TryCreate(Selection[0]);
        }
    }

    private ShapeSource SingleSelectedShape
    {
        get
        {
            if (Selection.Count == 0 || SelectedElements.Count != 0) return null;
            var source = Selection[0].ShapeSource;
            return source?.Geometry?.IsEditable == true
                && Selection.All(stroke => stroke.ShapeSource?.GroupId == source.GroupId && stroke.ShapeSource.Geometry?.IsEditable == true)
                ? source : null;
        }
    }

    public bool CanEditShape => SingleSelectedShape is not null || InlineSelectionEditor is not null;
    public bool CanFillShapes => Selection.Any(s => s.ShapeSource?.Geometry?.CanFill == true);
    public NumberLineOptions? SelectedNumberLine => PolygonExtension is not null &&
        SingleSelectedShape?.Geometry is { Kind: ShapeKind.NumberLine } definition ? definition.NumberLine.GetValueOrDefault() : null;
    public void SetNumberLineOptions(NumberLineOptions options) => ChangeShapeDefinitions("数轴设置",
        definition => definition.Kind == ShapeKind.NumberLine ? definition with { NumberLine = options } : definition);
    public (TeachingGuides Available, TeachingGuides Enabled) SelectedTeachingGuides => PolygonExtension is not null &&
        SingleSelectedShape?.Geometry is { } shape ? (shape.AvailableGuides, shape.Guides) : default;
    public void SetTeachingGuide(TeachingGuides guide, bool enabled) => ChangeShapeDefinitions("几何辅助线",
        shape => shape.AvailableGuides.HasFlag(guide) ? shape with { Guides = enabled ? shape.Guides | guide : shape.Guides & ~guide } : shape);
    public bool HasEditableShapes => Selection.Any(s => s.ShapeSource?.Geometry?.IsEditable == true);
    public bool HasConnectedShapes => Selection.Any(s => s.ShapeSource?.Geometry is { Construction: ShapeConstruction.Connector, StartNode: not null }
        or { Construction: ShapeConstruction.Connector, EndNode: not null });
    public IReadOnlyList<Vector2> ShapeControlPoints => ShapeEditEnabled
        ? (_shapeEditPreview?[0].ShapeSource ?? SingleSelectedShape)?.Geometry?.ControlPoints()
            ?? InlineShapeHandles.Select(handle => handle.Position).ToArray()
        : Array.Empty<Vector2>();
    public IReadOnlyList<InlineShapeHandle> InlineShapeHandles => ShapeEditEnabled
        ? (_inlineShapeDrag ?? InlineSelectionEditor)?.Handles ?? Array.Empty<InlineShapeHandle>() : Array.Empty<InlineShapeHandle>();
    public bool ShowPolygonAngles => ShapeEditEnabled && PolygonExtension is not null && SingleSelectedShape?.Geometry.Vertices.Length >= 6;

    internal IReadOnlyList<InkStroke> ShapeEditPreview => _shapeEditPreview;
    internal IReadOnlyList<InkStroke> ShapeEditOriginals => _shapeEditPreview is null ? null : _shapeEditBefore;
    internal bool IsShapeEditOriginal(InkStroke stroke) => _shapeEditPreview is not null
        && stroke.ShapeSource?.GroupId == _shapeEditSource.GroupId && stroke.InkLayerIndex == _shapeEditBefore[0].InkLayerIndex;

    public void SelectPolygon(int vertices, bool sticky = false)
    {
        if (PolygonExtension is null) return;
        PolygonVertexCount = vertices;
        SelectShape(ShapeKind.Polygon, sticky);
    }

    private ShapeSource[] SelectedShapeNodes() => Selection.Where(s => s.ShapeSource?.Geometry is { Construction: not ShapeConstruction.Connector })
        .Select(s => s.ShapeSource).DistinctBy(source => source.GroupId).ToArray();
    public bool CanConnectShapes => SelectedElements.Count == 0 && SelectedShapeNodes().Length == 2;

    public void ToggleShapeEditing()
    {
        CancelAdvancedSelection();
        ShapeEditEnabled = !ShapeEditEnabled && CanEditShape;
        SelectionChanged?.Invoke(); Invalidated?.Invoke();
    }

    public void SetShapeFill(InkColor? color) => ChangeShapeDefinitions("shape fill", data => data.CanFill ? data with { FillColor = color?.PackedArgb } : data);
    public void SetShapeLineStyle(ShapeLineStyle style)
    {
        if (!Enum.IsDefined(style)) return;
        ChangeShapeDefinitions("shape line style", data => data with { LineStyle = style });
    }
    public void DetachShapeConnections() => ChangeShapeDefinitions("detach connector", data => data with { StartNode = null, EndNode = null });

    private void ChangeShapeDefinitions(string name, Func<ShapeDefinition, ShapeDefinition> update)
    {
        int inkLayer = ActiveInkLayer;
        var changes = Selection.Where(s => InActiveInkLayer(s) && s.ShapeSource?.Geometry?.IsEditable == true).GroupBy(s => s.ShapeSource.GroupId)
            .Select(group =>
            {
                var before = Document.Strokes.Where(s => s.InkLayerIndex == inkLayer && s.ShapeSource?.GroupId == group.Key).ToList();
                if (before.Any(stroke => stroke.ShapeSource?.Geometry?.IsEditable != true))
                    return (Id: group.Key, Before: before, After: new List<InkStroke>());
                var outline = before.FirstOrDefault(s => s.ShapeSource.Geometry.IsFill == false) ?? before[0];
                var data = update(outline.ShapeSource.Geometry);
                var after = data.Generate(outline.Attributes, group.Key);
                long? order = before.Min(stroke => stroke.LayerOrder);
                foreach (var stroke in after) { stroke.InkLayerIndex = inkLayer; stroke.LayerOrder = order; }
                return (Id: group.Key, Before: before, After: after);
            }).Where(change => change.After.Count > 0).ToArray();
        if (changes.Length == 0) return;
        Apply(true);
        History.Push(new DelegateAction(name, () => Apply(true), () => Apply(false)));
        void Apply(bool after)
        {
            using (Document.DeferNotifications())
                foreach (var change in changes) ReplaceShapeMembers(inkLayer, change.Id, after ? change.After : change.Before);
            SelectionChanged?.Invoke(); Invalidated?.Invoke();
        }
    }

    private void ReplaceShapeMembers(int inkLayer, Guid groupId, IReadOnlyList<InkStroke> replacement)
    {
        var result = new List<InkStroke>(); bool inserted = false;
        foreach (var stroke in Document.Strokes)
        {
            if (stroke.InkLayerIndex != inkLayer || stroke.ShapeSource?.GroupId != groupId) { result.Add(stroke); continue; }
            if (!inserted) { result.AddRange(replacement); inserted = true; }
        }
        bool selected = Selection.RemoveAll(s => s.InkLayerIndex == inkLayer && s.ShapeSource?.GroupId == groupId) > 0;
        if (selected) Selection.AddRange(replacement);
        Document.ReplaceAll(result);
    }

    private bool BeginShapeControlDrag(in OverlayPointer pointer)
    {
        var points = ShapeControlPoints;
        int index = -1;
        float nearest = 14 * 14;
        for (int i = 0; i < points.Count; i++)
        {
            float distance = Vector2.DistanceSquared(Vector2.Transform(points[i], ViewTransform), new(pointer.X, pointer.Y));
            if (distance > nearest) continue;
            nearest = distance; index = i;
        }
        if (index < 0) return false;
        _shapeEditPointer = pointer.Id; _shapeControlIndex = index; _shapeEditSource = SingleSelectedShape ?? Selection[0].ShapeSource;
        _inlineShapeDrag = _shapeEditSource.Geometry is null ? InlineSelectionEditor : null;
        _inlinePreviewAt = 0;
        _shapeControlMoved = false;
        _shapeEditBefore = ShapeMembers(Selection[0]).ToList();
        return true;
    }

    private void UpdateShapeControlDrag(in OverlayPointer pointer, bool finish, bool canceled = false)
    {
        if (_shapeEditPointer != pointer.Id) return;
        if (_inlineShapeDrag is not null)
        {
            UpdateInlineShapeDrag(pointer, finish, canceled);
            return;
        }
        var source = _shapeEditSource;
        var before = _shapeEditBefore;
        int inkLayer = before[0].InkLayerIndex;
        var original = source.Geometry.ControlPoints()[_shapeControlIndex];
        _shapeControlMoved |= Vector2.DistanceSquared(Vector2.Transform(original, ViewTransform), new(pointer.X, pointer.Y)) >= 1;
        if (!_shapeControlMoved || canceled)
        {
            if (finish)
            {
                bool restore = canceled && _shapeControlMoved && _hasShapeConnections;
                ClearShapeControlPreview();
                if (restore) Restore(before);
                else if (canceled) Invalidated?.Invoke();
            }
            return;
        }
        var geometry = _shapeEditPreview?.FirstOrDefault(stroke => !stroke.ShapeSource.IsFill)?.ShapeSource.Geometry ?? source.Geometry;
        var data = geometry.MoveControlPoint(_shapeControlIndex, SnapGeometry(ToWorld(pointer), pointer, ignored: source.GroupId));
        if (data.Construction == ShapeConstruction.Connector)
            data = _shapeControlIndex == 0 ? data with { StartNode = null } : data with { EndNode = null };
        if (!ReferenceEquals(data, geometry))
        {
            var outline = before.FirstOrDefault(s => !s.ShapeSource.Geometry.IsFill) ?? before[0];
            var after = data.Generate(outline.Attributes, source.GroupId);
            long? order = before.Min(stroke => stroke.LayerOrder);
            foreach (var stroke in after) { stroke.InkLayerIndex = inkLayer; stroke.LayerOrder = order; }
            if (after.Count > 0)
            {
                if (_hasShapeConnections) ReplaceShapeMembers(inkLayer, source.GroupId, after);
                else _shapeEditPreview = after;
            }
        }
        if (finish)
        {
            var preview = _shapeEditPreview;
            var after = preview ?? (_hasShapeConnections ? ShapeMembers(before[0]).ToList() : before);
            ClearShapeControlPreview();
            if (preview is not null) ReplaceShapeMembers(inkLayer, source.GroupId, preview);
            if (!before.SequenceEqual(after)) History.Push(new DelegateAction("shape control point", () => Restore(after), () => Restore(before)));
        }
        if (finish || _hasShapeConnections) SelectionChanged?.Invoke();
        Invalidated?.Invoke();
        void Restore(IReadOnlyList<InkStroke> strokes)
        {
            ReplaceShapeMembers(inkLayer, source.GroupId, strokes);
            SelectionChanged?.Invoke(); Invalidated?.Invoke();
        }
    }

    private void ClearShapeControlPreview()
    {
        _shapeEditPointer = null;
        _shapeEditBefore = null;
        _shapeEditSource = null;
        _shapeEditPreview = null;
        GeometrySnap = null;
        _inlineShapeDrag?.ResetPreview();
        _inlineShapeDrag = null;
        _pendingInlineMove = null;
        _inlineCalculation?.Cancel();
        _inlineCalculation = null;
        _inlineFinishing = false;
    }

    private void UpdateInlineShapeDrag(in OverlayPointer pointer, bool finish, bool canceled)
    {
        if (canceled) { ClearShapeControlPreview(); Invalidated?.Invoke(); return; }
        if (_inlineFinishing) return;
        var handles = _inlineShapeDrag.Handles;
        _shapeControlMoved |= _shapeControlIndex < handles.Count &&
            Vector2.DistanceSquared(Vector2.Transform(handles[_shapeControlIndex].Position, ViewTransform), new(pointer.X, pointer.Y)) >= 1;
        if (!_shapeControlMoved || _shapeControlIndex >= handles.Count)
        {
            if (finish) { ClearShapeControlPreview(); Invalidated?.Invoke(); }
            return;
        }
        var world = ToWorld(pointer);
        if (!finish)
        {
            // Project only the touched handle synchronously. Keep a single trailing sample when
            // the kernel is busy, so a held pen cannot leave the construction at a stale point.
            if (_inlineShapeDrag.ProjectHandle(_shapeControlIndex, world) is { } projected)
            {
                _inlineShapeDrag.ShowHandle(_shapeControlIndex, projected);
                Invalidated?.Invoke();
            }
            if (_inlineCalculation is not null)
            {
                _pendingInlineMove = pointer;
                return;
            }
        }
        _pendingInlineMove = null;
        _inlineFinishing = finish;
        long now = Environment.TickCount64;
        int wait = finish ? 0 : (int)Math.Clamp(_inlinePreviewAt - now, 0L, 26L);
        _inlinePreviewAt = now + wait + 26;
        _inlineCalculation?.Cancel();
        var calculation = new CancellationTokenSource();
        _inlineCalculation = calculation;
        var queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        _ = ComputeAsync(_inlineShapeDrag, _shapeControlIndex, world, _shapeEditSource, _shapeEditBefore);

        async Task ComputeAsync(IInlineShapeEditor editor, int index, Vector2 position, ShapeSource source, List<InkStroke> before)
        {
            InlineShapeUpdate update = null;
            try
            {
                if (wait > 0) await Task.Delay(wait, calculation.Token);
                update = await editor.MoveAsync(index, position, !finish, calculation.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch (Exception error)
            {
                Core.Diagnostics.FileLog.WriteLogToFile("解析几何原位编辑 " + error.GetBaseException().Message);
            }
            if (queue is null || queue.HasThreadAccess) Complete();
            else if (!queue.TryEnqueue(Complete)) calculation.Dispose();

            void Complete()
            {
                try
                {
                    if (!ReferenceEquals(_inlineCalculation, calculation)) return;
                    _inlineCalculation = null;
                    if (update is { Strokes.Count: > 0 })
                    {
                        int layer = before[0].InkLayerIndex;
                        long? order = before.Min(stroke => stroke.LayerOrder);
                        foreach (var stroke in update.Strokes) { stroke.InkLayerIndex = layer; stroke.LayerOrder = order; }
                        if (!finish)
                        {
                            if (_pendingInlineMove is null) editor.ShowHandle(index, update.Handle);
                            _shapeEditPreview = update.Strokes;
                        }
                        else
                        {
                            Apply(update.Strokes);
                            History.Push(new DelegateAction("修改解析几何", () => Apply(update.Strokes), () => Apply(before)));
                        }

                        void Apply(IReadOnlyList<InkStroke> strokes)
                        {
                            ReplaceShapeMembers(layer, source.GroupId, strokes);
                            SelectionChanged?.Invoke();
                        }
                    }
                    if (finish) ClearShapeControlPreview();
                    else if (_pendingInlineMove is { } next) UpdateInlineShapeDrag(next, finish: false, canceled: false);
                    Invalidated?.Invoke();
                }
                finally { calculation.Dispose(); }
            }
        }
    }

    public bool ConnectSelectedShapes()
    {
        if (!CanConnectShapes) return false;
        var nodes = SelectedShapeNodes();
        var bounds = nodes.Select(node => NodeBounds(node.GroupId)).ToArray();
        var definition = new ShapeDefinition
        {
            Kind = ShapeKind.Arrow, Construction = ShapeConstruction.Connector,
            Parameters = new[] { bounds[0].Center.X, bounds[0].Center.Y, bounds[1].Center.X, bounds[1].Center.Y },
            StartNode = nodes[0].GroupId, EndNode = nodes[1].GroupId,
        };
        var strokes = definition.Generate(ShapeAttributes(), Guid.NewGuid());
        long layer = NextLayerOrder();
        foreach (var stroke in strokes) { stroke.InkLayerIndex = ActiveInkLayer; stroke.LayerOrder = layer; }
        Document.AddRange(strokes);
        History.Push(new DelegateAction("connect shapes", () => Document.AddRange(strokes), () => Document.RemoveAll(strokes)));
        SelectionChanged?.Invoke(); Invalidated?.Invoke(); return true;
    }

    private Rect NodeBounds(Guid id)
    {
        var bounds = Rect.Empty;
        foreach (var stroke in Document.Strokes)
            if (InActiveInkLayer(stroke) && stroke.ShapeSource?.GroupId == id) bounds = bounds.Union(stroke.Bounds);
        return bounds;
    }

    // Called before document observers render. Existing connector strokes retain their identity for undo.
    private void RefreshShapeConnections()
    {
        var connectors = Document.Strokes.Where(s => s.ShapeSource?.Geometry?.Construction == ShapeConstruction.Connector).ToArray();
        _hasShapeConnections = connectors.Any(s => s.ShapeSource.Geometry.StartNode.HasValue || s.ShapeSource.Geometry.EndNode.HasValue);
        if (connectors.Length == 0) return;
        var bounds = new Dictionary<(int Layer, Guid Group), Rect>();
        var outlines = new Dictionary<(int Layer, Guid Group), List<InkStroke>>();
        foreach (var stroke in Document.Strokes)
            if (stroke.ShapeSource is { } source && source.Geometry is { Construction: not ShapeConstruction.Connector })
            {
                var key = (stroke.InkLayerIndex, source.GroupId);
                bounds[key] = bounds.GetValueOrDefault(key, Rect.Empty).Union(stroke.Bounds);
                if (!outlines.TryGetValue(key, out var members)) outlines[key] = members = new();
                if (!source.Geometry.IsFill) members.Add(stroke);
            }
        foreach (var connector in connectors)
        {
            var data = connector.ShapeSource.Geometry;
            var points = data.ControlPoints();
            int inkLayer = connector.InkLayerIndex;
            var start = data.StartNode is { } startId ? bounds.GetValueOrDefault((inkLayer, startId), Rect.Empty) : Rect.Empty;
            var end = data.EndNode is { } endId ? bounds.GetValueOrDefault((inkLayer, endId), Rect.Empty) : Rect.Empty;
            var from = start.IsEmpty ? points[0] : start.Center;
            var to = end.IsEmpty ? points[1] : end.Center;
            var a = start.IsEmpty ? from : Port((inkLayer, data.StartNode.Value), start, to);
            var b = end.IsEmpty ? to : Port((inkLayer, data.EndNode.Value), end, from);
            if (Vector2.DistanceSquared(a, points[0]) < .0001f && Vector2.DistanceSquared(b, points[1]) < .0001f) continue;
            var next = data with { Parameters = new[] { a.X, a.Y, b.X, b.Y }, Transform = ShapeDefinition.Write(Matrix3x2.Identity) };
            var regenerated = next.Generate(connector.Attributes, connector.ShapeSource.GroupId);
            if (regenerated.Count != 1) continue;
            connector.RestorePoints(regenerated[0].Points); connector.ShapeSource = regenerated[0].ShapeSource;
            Document.InvalidateSpatialIndex();
        }
        Vector2 Port((int Layer, Guid Group) id, Rect bounds, Vector2 toward)
        {
            var delta = toward - bounds.Center;
            float furthest = 0;
            foreach (var stroke in outlines[id])
                for (int i = 1; i < stroke.Count; i++)
                {
                    var edge = stroke.Points[i].Position - stroke.Points[i - 1].Position;
                    float denominator = Cross(delta, edge);
                    if (MathF.Abs(denominator) < .00001f) continue;
                    var offset = stroke.Points[i - 1].Position - bounds.Center;
                    float t = Cross(offset, edge) / denominator, u = Cross(offset, delta) / denominator;
                    if (t > furthest && t <= 1 && u >= 0 && u <= 1) furthest = t;
                }
            if (furthest > 0) return bounds.Center + delta * furthest;
            float factor = MathF.Max(MathF.Abs(delta.X) / MathF.Max(.01f, bounds.Width / 2), MathF.Abs(delta.Y) / MathF.Max(.01f, bounds.Height / 2));
            return factor > .0001f ? bounds.Center + delta / factor : bounds.Center;
        }
        static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;
    }
}
