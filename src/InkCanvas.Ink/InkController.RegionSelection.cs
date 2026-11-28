using System.Numerics;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Selection;

namespace InkCanvas.Ink;

public sealed partial class InkController
{
    private InkSelectionMode _selectionMode;
    private bool _lassoToggle;
    public bool RequireFullRegionSelection { get; set; } = true;

    public InkSelectionMode SelectionMode
    {
        get => _selectionMode;
        set
        {
            if (!Enum.IsDefined(value) || _selectionMode == value) return;
            FinishRegionSelection(canceled: true);
            _selectionMode = value;
        }
    }

    public bool IsLassoSelecting { get; private set; }
    public bool IsRegionSelecting => IsMarqueeSelecting || IsLassoSelecting;
    internal Matrix3x2 LassoViewTransform => _lassoViewAtStart;

    public bool IsRegionSelectionPointer(uint pointerId) => IsRegionSelecting && _selectionPointerId == pointerId;

    public void UpdateRegionSelectionAfterScroll(uint pointerId, Vector2 viewPoint)
    {
        if (!IsRegionSelectionPointer(pointerId)) return;
        if (IsMarqueeSelecting) UpdateMarquee(viewPoint);
        else if (!AppendLassoPoint(TransformBetweenViews(viewPoint, ViewTransform, _lassoViewAtStart))) Invalidated?.Invoke();
    }

    private static Vector2 TransformBetweenViews(Vector2 point, Matrix3x2 from, Matrix3x2 to)
        => from != to && Matrix3x2.Invert(from, out var inverse) ? Vector2.Transform(point, inverse * to) : point;

    public void InvertSelection()
    {
        Tool = InkTool.Select;
        if (_selectionGesture) EndSelectionGesture();
        else if (_activeHandle != SelectionHandle.None) EndSelectionDrag();
        FinishRegionSelection(canceled: true);
        var selected = Selection.ToHashSet();
        var selectedGroups = Selection.Where(stroke => stroke.ShapeSource is not null)
            .Select(stroke => stroke.ShapeSource.GroupId).ToHashSet();
        var elements = SelectedElements.Select(element => element.Id).ToHashSet();
        ClearSelection();
        Selection.AddRange(Document.Strokes.Where(stroke => InActiveInkLayer(stroke) && !selected.Contains(stroke)
            && (stroke.ShapeSource is null || !selectedGroups.Contains(stroke.ShapeSource.GroupId))));
        if (ActiveInkLayer == 0 && GetSelectableElements is not null)
            SelectedElements.AddRange(GetSelectableElements().Where(element => element.IsPresent && !elements.Contains(element.Id)));
        ExpandShapeSelection();
        SelectionChanged?.Invoke(); Invalidated?.Invoke();
    }

    private void BeginRegionSelection(Vector2 viewPoint, bool additive, bool toggle = false)
    {
        _marqueeInitialStrokes = additive ? Selection.ToList() : new();
        _marqueeInitialElements = additive ? SelectedElements.ToList() : new();
        if (!additive) { Selection.Clear(); SelectedElements.Clear(); }
        _dragFromView = viewPoint;
        MarqueeBounds = Rect.Empty;
        IsLassoSelecting = SelectionMode == InkSelectionMode.Lasso;
        _lassoViewAtStart = ViewTransform;
        _lassoToggle = toggle;
        IsMarqueeSelecting = !IsLassoSelecting;
        if (IsLassoSelecting)
        {
            _lassoPath.Clear();
            _lassoBounds = new Rect(viewPoint.X, viewPoint.Y, viewPoint.X, viewPoint.Y);
            AppendLassoPoint(viewPoint, final: true);
        }
        SelectionChanged?.Invoke(); Invalidated?.Invoke();
    }

    private void UpdateRegionSelection(Vector2 viewPoint)
    {
        if (IsLassoSelecting) AppendLassoPoint(TransformBetweenViews(viewPoint, ViewTransform, _lassoViewAtStart));
        else UpdateMarquee(viewPoint);
    }

    private void FinishRegionSelection(bool canceled = false)
    {
        if (!IsRegionSelecting) return;
        if (IsLassoSelecting || canceled)
        {
            Selection.Clear(); Selection.AddRange(_marqueeInitialStrokes);
            SelectedElements.Clear(); SelectedElements.AddRange(_marqueeInitialElements);
            if (IsLassoSelecting && !canceled)
            {
                var lasso = new LassoGeometry(_lassoPath);
                if (lasso.IsValid && RequireFullRegionSelection)
                    SelectContainedObjects(new SelectionContainment(lasso, _lassoViewAtStart));
                else if (lasso.IsValid)
                {
                    var selected = Selection.ToHashSet();
                    foreach (var stroke in Document.Strokes)
                        if (InActiveInkLayer(stroke) && !selected.Contains(stroke) && lasso.IntersectsStroke(stroke, _lassoViewAtStart)) Selection.Add(stroke);
                    ExpandShapeSelection();
                    var selectedElements = SelectedElements.Select(element => element.Id).ToHashSet();
                    if (ActiveInkLayer == 0 && GetSelectableElements is not null)
                        foreach (var element in GetSelectableElements())
                            if (element.IsPresent && !selectedElements.Contains(element.Id) && lasso.IntersectsFrame(element.Frame, _lassoViewAtStart))
                                SetGroupSelected(element, true);
                }
                else if (_lassoBounds.Width <= 4 && _lassoBounds.Height <= 4 && Matrix3x2.Invert(_lassoViewAtStart, out var inverse))
                {
                    var hit = HitTestDrawingObject(Vector2.Transform(_dragFromView, inverse));
                    if (hit?.Element is { } element)
                    {
                        int index = SelectedElements.FindIndex(selected => selected.Id == element.Id);
                        SetGroupSelected(element, !(_lassoToggle && index >= 0));
                    }
                    if (hit?.Stroke is { } stroke)
                    {
                        var members = ShapeMembers(stroke).ToHashSet();
                        if (_lassoToggle && Selection.Contains(stroke)) Selection.RemoveAll(members.Contains);
                        else foreach (var member in members) if (!Selection.Contains(member)) Selection.Add(member);
                    }
                }
            }
        }
        if (IsLassoSelecting) { _lassoPath.Clear(); _lassoBounds = Rect.Empty; }
        IsMarqueeSelecting = IsLassoSelecting = false;
        MarqueeBounds = Rect.Empty;
        _marqueeInitialStrokes = null; _marqueeInitialElements = null;
        SelectionChanged?.Invoke(); Invalidated?.Invoke();
    }

    private void SelectContainedObjects(SelectionContainment region)
    {
        var strokes = new List<InkStroke>();
        var incompleteShapes = new HashSet<Guid>();
        foreach (var stroke in Document.Strokes)
        {
            if (!InActiveInkLayer(stroke) || stroke.ShapeSource is { } source && incompleteShapes.Contains(source.GroupId)) continue;
            if (region.ContainsStroke(stroke)) strokes.Add(stroke);
            else if (stroke.ShapeSource is { } shape) incompleteShapes.Add(shape.GroupId);
        }
        var selectedStrokes = Selection.ToHashSet();
        foreach (var stroke in strokes)
            if ((stroke.ShapeSource is null || !incompleteShapes.Contains(stroke.ShapeSource.GroupId)) && selectedStrokes.Add(stroke))
                Selection.Add(stroke);

        if (ActiveInkLayer != 0 || GetSelectableElements is null) return;
        var elements = new List<ISelectionElement>();
        var incompleteGroups = new HashSet<string>();
        foreach (var element in GetSelectableElements())
        {
            if (!element.IsPresent) continue;
            var group = (element as IGroupedSelectionElement)?.SelectionGroupId;
            if (!string.IsNullOrEmpty(group) && incompleteGroups.Contains(group)) continue;
            if (region.ContainsFrame(element.Frame)) elements.Add(element);
            else if (!string.IsNullOrEmpty(group)) incompleteGroups.Add(group);
        }
        var selectedElements = SelectedElements.Select(element => element.Id).ToHashSet();
        foreach (var element in elements)
        {
            var group = (element as IGroupedSelectionElement)?.SelectionGroupId;
            if (!incompleteGroups.Contains(group) && selectedElements.Add(element.Id)) SelectedElements.Add(element);
        }
    }
}
