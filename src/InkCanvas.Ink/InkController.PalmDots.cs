using InkCanvas.Core.Ink;
using InkCanvas.Platform.Windows;

namespace InkCanvas.Ink;

public sealed partial class InkController
{
    private readonly Queue<(InkStroke Stroke, OverlayPointer Lift)> _recentPalmDots = new();

    private void RememberPalmDot(InkStroke stroke, in OverlayPointer pointer)
    {
        if (stroke.Count != 1 || stroke.ShapeSource is not null) return;
        TrimOldPalmDots(pointer.TimeMs);
        if (_recentPalmDots.Count >= 24) _recentPalmDots.Dequeue();
        _recentPalmDots.Enqueue((stroke, pointer));
    }

    private void TrimOldPalmDots(uint now)
    {
        while (_recentPalmDots.TryPeek(out var recent) && unchecked(now - recent.Lift.TimeMs) > PalmProbeMilliseconds)
            _recentPalmDots.Dequeue();
    }

    private bool RemovePalmDots(in OverlayPointer palm)
    {
        TrimOldPalmDots(palm.TimeMs);
        int count = _recentPalmDots.Count;
        bool changed = false, removedAnimation = false;
        for (int i = 0; i < count; i++)
        {
            var dot = _recentPalmDots.Dequeue();
            if (!InActiveInkLayer(dot.Stroke) || !Document.Strokes.Contains(dot.Stroke)) continue;
            if (dot.Lift.InputSurface != palm.InputSurface || !InPalmExclusion(dot.Lift))
            {
                _recentPalmDots.Enqueue(dot);
                continue;
            }
            TrackParallelEraseReplacement(dot.Stroke, []);
            Document.RemoveAll(new[] { dot.Stroke });
            removedAnimation |= _dotAnimations.RemoveAll(animation => ReferenceEquals(animation.Source, dot.Stroke)) > 0;
            changed = true;
        }
        if (removedAnimation) { DotAnimationVersion++; DotAnimationChanged?.Invoke(); }
        return changed;
    }
}
