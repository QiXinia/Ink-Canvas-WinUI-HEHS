using InkCanvas.Core.History;
using InkCanvas.Core.Ink;

namespace InkCanvas.Ink;

public sealed partial class InkController
{
    private readonly SmartScriptSession _handwritingSession = new();
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<InkStroke, SelectionOrigin> _selectionOrigins = new();
    private sealed record SelectionOrigin(InkStroke Origin, long Version);
    private readonly List<InkStroke> _recentSmartScriptStrokes = new(40);
    public SmartScriptMode SmartScriptMode { get; set; } = SmartScriptMode.Off;
    public SmartScriptStyle SmartScriptStyle { get; set; } = SmartScriptStyle.Natural;
    public float SmartScriptCharacterSpacing { get; set; } = 1f;
    public float SmartScriptLineSpacing { get; set; } = 1f;
    public bool SmartScriptStraightenStrokes { get; set; } = true;
    public bool SmartScriptAlignLines { get; set; } = true;

    public bool HasHandwritingSelection => Selection.Count > 0
        && Selection.Any(s => SmartScriptEngine.IsHandwritingStroke(s, out _));

    private SmartScriptOptions BuildSmartScriptOptions(SmartScriptMode mode, SmartScriptStyle? styleOverride = null) =>
        SmartScriptOptions.FromSettings(
            mode,
            SmartScriptCharacterSpacing,
            SmartScriptLineSpacing,
            SmartScriptStraightenStrokes,
            SmartScriptAlignLines,
            optimizeCjk: true,
            style: styleOverride ?? SmartScriptStyle);

    private void ClearSmartScriptBuffer()
    {
        _recentSmartScriptStrokes.Clear();
        _handwritingSession.Clear();
        _selectionOrigins.Clear();
    }

    private void TrackSmartScriptStroke(InkStroke stroke)
    {
        if (!SmartScriptEngine.IsHandwritingStroke(stroke, out _)) return;
        _recentSmartScriptStrokes.Add(stroke);
        if (_recentSmartScriptStrokes.Count > 40)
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

        _recentSmartScriptStrokes.RemoveAll(s => !Document.Strokes.Contains(s));

        var options = BuildSmartScriptOptions(SmartScriptMode);
        var updates = _handwritingSession.RefineOnline(latest, _recentSmartScriptStrokes,
            originals => SmartScriptEngine.RefineOnline(latest, originals, options));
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

        var morphPairs = new List<(InkStroke From, InkStroke Target)>();
        if (!ReferenceEquals(latest, committedLatest))
            morphPairs.Add((latest, committedLatest));
        for (int i = 0; i < priorOld.Count; i++)
            morphPairs.Add((TakeMorphStartPose(priorOld[i]), priorNew[i]));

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

        EnqueueStrokeMorphs(morphPairs, StrokeMorphAnimation.OnlineDurationMs);
        StrokeCommitCompleted?.Invoke();
        Invalidated?.Invoke();
        return true;
    }

    /// <summary>Applies Smart Script beautification (and optional font style) to currently selected handwriting strokes.</summary>
    public bool RefineSelectionWithSmartScript(SmartScriptMode? modeOverride = null, SmartScriptStyle? styleOverride = null)
    {
        if (Selection.Count == 0) return false;
        var style = styleOverride ?? SmartScriptStyle;
        var mode = modeOverride ?? (SmartScriptMode != SmartScriptMode.Off
            ? SmartScriptMode
            : style != SmartScriptStyle.Natural ? SmartScriptMode.Strong : SmartScriptMode.Balanced);
        if (mode == SmartScriptMode.Off) return false;

        var selected = Selection.ToList();
        var origins = new List<InkStroke>(selected.Count);
        foreach (var s in selected)
        {
            var origin = _selectionOrigins.TryGetValue(s, out var saved) && s.GeometryVersion == saved.Version
                ? saved.Origin
                : s;
            origins.Add(origin);
        }

        var refined = SmartScriptEngine.RefineStrokes(origins, BuildSmartScriptOptions(mode, style));
        bool applied = ApplySelectionReplacement(selected, origins, refined, "smart-script", style != SmartScriptStyle.Natural);
        return applied;
    }

    /// <summary>Adjusts character and/or line spacing of selected handwriting without altering stroke shapes.</summary>
    public bool AdjustSelectionSpacing(float? characterSpacing = null, float? lineSpacing = null)
    {
        if (Selection.Count == 0) return false;
        var selected = Selection.ToList();
        var adjusted = SmartScriptEngine.AdjustSpacing(selected, characterSpacing, lineSpacing, optimizeCjk: true);
        return ApplySelectionReplacement(selected, selected, adjusted, "smart-script-spacing", explicitStyle: false);
    }

    private bool ApplySelectionReplacement(
        List<InkStroke> selected,
        List<InkStroke> origins,
        List<InkStroke> refined,
        string actionName,
        bool explicitStyle)
    {
        refined = SmartScriptSession.PreserveContacts(origins, refined, spacingOnly: actionName == "smart-script-spacing",
            explicitLayout: SmartScriptCharacterSpacing != 1f || SmartScriptLineSpacing != 1f || explicitStyle);
        if (refined is null) return false;

        var oldStrokes = new List<InkStroke>();
        var newStrokes = new List<InkStroke>();
        var nextSelection = new List<InkStroke>(selected.Count);
        var morphPairs = new List<(InkStroke From, InkStroke Target)>();
        bool trackOrigin = actionName == "smart-script";
        for (int i = 0; i < selected.Count; i++)
        {
            var prev = selected[i];
            var next = refined[i];
            nextSelection.Add(next);
            if (!ReferenceEquals(prev, next))
            {
                oldStrokes.Add(prev);
                newStrokes.Add(next);
                morphPairs.Add((TakeMorphStartPose(prev), next));
                if (trackOrigin)
                    _selectionOrigins.AddOrUpdate(next, new SelectionOrigin(origins[i], next.GeometryVersion));
            }
        }
        if (oldStrokes.Count == 0) return false;

        using (Document.DeferNotifications())
        {
            Document.RemoveAll(oldStrokes);
            Document.AddRange(newStrokes);
            _drawingOrderDirty = true;
            History.Push(new DelegateAction(actionName,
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

        EnqueueStrokeMorphs(morphPairs, StrokeMorphAnimation.SelectionDurationMs);
        Selection.Clear();
        Selection.AddRange(nextSelection);
        SelectionChanged?.Invoke();
        Invalidated?.Invoke();
        return true;
    }
}
