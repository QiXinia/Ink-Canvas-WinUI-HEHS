using InkCanvas.Core.History;
using InkCanvas.Core.Ink;

namespace InkCanvas.Ink;

public sealed partial class InkController
{
    private readonly SmartScriptSession _handwritingSession = new();
    private readonly List<InkStroke> _recentSmartScriptStrokes = new(24);
    public SmartScriptMode SmartScriptMode { get; set; } = SmartScriptMode.Off;

    public bool HasHandwritingSelection => Selection.Count > 0
        && Selection.Any(s => SmartScriptEngine.IsHandwritingStroke(s, out _));

    private void ClearSmartScriptBuffer()
    {
        _recentSmartScriptStrokes.Clear();
        _handwritingSession.Clear();
    }

    private void TrackSmartScriptStroke(InkStroke stroke)
    {
        if (!SmartScriptEngine.IsHandwritingStroke(stroke, out _)) return;
        _recentSmartScriptStrokes.Add(stroke);
        if (_recentSmartScriptStrokes.Count > 24)
            _recentSmartScriptStrokes.RemoveAt(0);
    }

    private void ReplaceSmartScriptTracked(InkStroke oldStroke, InkStroke newStroke)
    {
        int idx = _recentSmartScriptStrokes.IndexOf(oldStroke);
        if (idx >= 0) _recentSmartScriptStrokes[idx] = newStroke;
        else TrackSmartScriptStroke(newStroke);
    }

    private bool TryCommitWithSmartScript(InkStroke latest, string name)
    {
        if (SmartScriptMode == SmartScriptMode.Off || !SmartScriptEngine.IsHandwritingStroke(latest, out _))
            return false;

        // Prune candidates that are no longer present in the document.
        _recentSmartScriptStrokes.RemoveAll(s => !Document.Strokes.Contains(s));

        var updates = _handwritingSession.RefineOnline(latest, _recentSmartScriptStrokes,
            originals => SmartScriptEngine.RefineOnline(latest, originals, SmartScriptMode));
        if (updates is null || updates.Count == 0)
            return false;

        var committedLatest = updates.TryGetValue(latest, out var refinedLatest) ? refinedLatest : latest;
        var priorOld = new List<InkStroke>();
        var priorNew = new List<InkStroke>();
        foreach (var (oldStroke, newStroke) in updates)
        {
            if (ReferenceEquals(oldStroke, latest)) continue;
            priorOld.Add(oldStroke);
            priorNew.Add(newStroke);
        }

        var undoRemove = new List<InkStroke>(priorNew.Count + 1) { committedLatest };
        undoRemove.AddRange(priorNew);
        var redoAdd = undoRemove;

        using (Document.DeferNotifications())
        {
            if (priorOld.Count > 0) Document.RemoveAll(priorOld);
            Document.AddRange(redoAdd);
            _drawingOrderDirty = true;

            foreach (var (oldStroke, newStroke) in updates)
            {
                if (!ReferenceEquals(oldStroke, latest))
                    ReplaceSmartScriptTracked(oldStroke, newStroke);
            }
            TrackSmartScriptStroke(committedLatest);

            History.Push(new DelegateAction(name,
                () =>
                {
                    using (Document.DeferNotifications())
                    {
                        if (priorOld.Count > 0) Document.RemoveAll(priorOld);
                        Document.AddRange(redoAdd);
                    }
                    _drawingOrderDirty = true;
                },
                () =>
                {
                    using (Document.DeferNotifications())
                    {
                        Document.RemoveAll(undoRemove);
                        if (priorOld.Count > 0) Document.AddRange(priorOld);
                    }
                    _drawingOrderDirty = true;
                }));
            StrokeCommitted?.Invoke(committedLatest);
        }

        StrokeCommitCompleted?.Invoke();
        Invalidated?.Invoke();
        return true;
    }

    /// <summary>Applies Smart Script beautification to currently selected handwriting strokes.</summary>
    public bool RefineSelectionWithSmartScript(SmartScriptMode? modeOverride = null)
    {
        if (Selection.Count == 0) return false;
        var mode = modeOverride ?? (SmartScriptMode != SmartScriptMode.Off ? SmartScriptMode : SmartScriptMode.Balanced);
        if (mode == SmartScriptMode.Off) return false;

        var selected = Selection.ToList();
        var refined = SmartScriptEngine.RefineStrokes(selected, mode);
        refined = SmartScriptSession.PreserveContacts(selected, refined);
        if (refined is null) return false;

        var oldStrokes = new List<InkStroke>();
        var newStrokes = new List<InkStroke>();
        var nextSelection = new List<InkStroke>(selected.Count);
        for (int i = 0; i < selected.Count; i++)
        {
            var prev = selected[i];
            var next = refined[i];
            nextSelection.Add(next);
            if (!ReferenceEquals(prev, next))
            {
                oldStrokes.Add(prev);
                newStrokes.Add(next);
            }
        }
        if (oldStrokes.Count == 0) return false;

        using (Document.DeferNotifications())
        {
            Document.RemoveAll(oldStrokes);
            Document.AddRange(newStrokes);
            _drawingOrderDirty = true;
            History.Push(new DelegateAction("smart-script",
                () =>
                {
                    using (Document.DeferNotifications())
                    {
                        Document.RemoveAll(oldStrokes);
                        Document.AddRange(newStrokes);
                    }
                    _drawingOrderDirty = true;
                },
                () =>
                {
                    using (Document.DeferNotifications())
                    {
                        Document.RemoveAll(newStrokes);
                        Document.AddRange(oldStrokes);
                    }
                    _drawingOrderDirty = true;
                }));
        }

        Selection.Clear();
        Selection.AddRange(nextSelection);
        SelectionChanged?.Invoke();
        Invalidated?.Invoke();
        return true;
    }
}
