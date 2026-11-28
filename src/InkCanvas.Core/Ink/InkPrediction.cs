using System.Numerics;

namespace InkCanvas.Core.Ink;

public enum InkPredictionMode { Off, Light, Standard }

public static class InkPrediction
{
    public static bool IsUnconfirmedLiftHook(InkStroke stroke, Vector2 lift, Matrix3x2 view)
    {
        if (stroke.Count < 4 || stroke.Attributes.IsHighlighter) return false;
        var last = stroke.Points[^1];
        var recent = stroke.Points[^2];
        var earlier = stroke.Points[^4];
        float elapsed = last.TimeMs - earlier.TimeMs;
        if (elapsed is < 5 or > 80) return false;
        Vector2 approach = Vector2.TransformNormal(last.Position - earlier.Position, view);
        Vector2 local = Vector2.TransformNormal(last.Position - recent.Position, view);
        Vector2 tip = Vector2.TransformNormal(lift - last.Position, view);
        float distance = approach.Length(), localLength = local.Length(), tipLength = tip.Length();
        if (distance < 10 || localLength < 2 || tipLength < 3 || tipLength > Math.Min(18, distance * .65f)) return false;
        return Vector2.Dot(approach, local) >= .95f * distance * localLength
            && Vector2.Dot(approach, tip) < .35f * distance * tipLength;
    }

    public static bool TryGetTail(InkStroke stroke, InkPredictionMode mode, float viewScale, out Vector2 end)
    {
        end = default;
        if (mode == InkPredictionMode.Off || stroke.IsCompleted || stroke.Count < 4
            || stroke.Attributes.IsHighlighter || stroke.Attributes.EffectiveTaper == TaperKind.InkWash
            || !float.IsFinite(viewScale) || viewScale <= 0) return false;

        var samples = stroke.Points;
        var last = samples[^1];
        var middle = samples[^2];
        var first = samples[^4];
        float duration = last.TimeMs - first.TimeMs;
        float recentDuration = last.TimeMs - middle.TimeMs;
        if (duration is < 5 or > 70 || recentDuration is < 1 or > 32) return false;
        var recent = (last.Position - middle.Position) / recentDuration;
        var average = (last.Position - first.Position) / duration;
        float recentSpeed = recent.Length(), averageSpeed = average.Length();
        if (!float.IsFinite(recentSpeed) || !float.IsFinite(averageSpeed)
            || recentSpeed * viewScale < .06f || averageSpeed * viewScale < .06f
            || Vector2.Dot(recent, average) < .94f * recentSpeed * averageSpeed
            || recentSpeed < .45f * averageSpeed) return false;

        float maxDistance = (mode == InkPredictionMode.Light ? 8 : 14) / viewScale;
        float distance = Math.Min(maxDistance, Math.Min(recentSpeed, averageSpeed)
            * (mode == InkPredictionMode.Light ? 9 : 15));
        end = last.Position + recent * (distance / recentSpeed);
        return float.IsFinite(end.X) && float.IsFinite(end.Y);
    }
}
