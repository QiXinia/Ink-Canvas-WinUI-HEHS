using System.Numerics;
using InkCanvas.Core.Ink;

namespace InkCanvas.Ink;

/// <summary>Smooth cubic ease-out visual transition from a stroke's previous geometry to its Smart Script refined target.</summary>
public sealed class StrokeMorphAnimation
{
    public const float OnlineDurationMs = 190f;
    public const float SelectionDurationMs = 220f;

    private readonly InkPoint[] _from;
    private readonly InkPoint[] _target;
    private readonly InkPoint[] _points;
    private float _elapsed;

    public InkStroke Source { get; }
    public InkStroke Preview { get; }
    public long SourceVersion { get; }
    public float DurationMs { get; }
    public float Progress => DurationMs > 0f ? Math.Clamp(_elapsed / DurationMs, 0f, 1f) : 1f;

    internal StrokeMorphAnimation(InkStroke target, InkStroke from, float durationMs = OnlineDurationMs)
    {
        Source = target;
        SourceVersion = target.GeometryVersion;
        DurationMs = MathF.Max(16f, durationMs);
        _target = target.Points.ToArray();
        _from = from.Count == _target.Length
            ? from.Points.ToArray()
            : ResampleByArcLength(from.Points, _target.Length);
        _points = new InkPoint[_target.Length];
        Preview = new InkStroke(target.Attributes.Clone())
        {
            InkLayerIndex = target.InkLayerIndex,
            LayerOrder = target.LayerOrder,
        };
        UpdateShape();
    }

    internal bool Advance(float milliseconds)
    {
        _elapsed = Math.Clamp(_elapsed + milliseconds, 0f, DurationMs);
        UpdateShape();
        return _elapsed >= DurationMs;
    }

    private void UpdateShape()
    {
        float p = Progress;
        float inv = 1f - p;
        float eased = 1f - inv * inv * inv; // cubic ease-out
        for (int i = 0; i < _points.Length; i++)
        {
            var a = _from[i];
            var b = _target[i];
            _points[i] = new InkPoint(
                a.X + (b.X - a.X) * eased,
                a.Y + (b.Y - a.Y) * eased,
                a.Pressure + (b.Pressure - a.Pressure) * eased,
                a.Width + (b.Width - a.Width) * eased,
                b.TimeMs,
                a.HasPressure || b.HasPressure,
                a.TiltX + (b.TiltX - a.TiltX) * eased,
                a.TiltY + (b.TiltY - a.TiltY) * eased);
        }
        Preview.RestorePoints(_points);
    }

    internal static bool HasVisibleDelta(InkStroke a, InkStroke b, float thresholdSq = 0.16f)
    {
        if (a.Count != b.Count) return true;
        for (int i = 0; i < a.Count; i++)
        {
            var pa = a.Points[i];
            var pb = b.Points[i];
            if (Vector2.DistanceSquared(pa.Position, pb.Position) > thresholdSq) return true;
            if (MathF.Abs(pa.Width - pb.Width) > 0.25f) return true;
        }
        return false;
    }

    private static InkPoint[] ResampleByArcLength(IReadOnlyList<InkPoint> source, int targetCount)
    {
        var result = new InkPoint[targetCount];
        if (source.Count == 0 || targetCount == 0) return result;
        if (source.Count == 1 || targetCount == 1)
        {
            for (int i = 0; i < targetCount; i++) result[i] = source[0];
            return result;
        }

        var cum = new float[source.Count];
        for (int i = 1; i < source.Count; i++)
            cum[i] = cum[i - 1] + Vector2.Distance(source[i - 1].Position, source[i].Position);
        float total = cum[^1];
        if (total < 1e-4f)
        {
            for (int i = 0; i < targetCount; i++) result[i] = source[0];
            return result;
        }

        result[0] = source[0];
        result[^1] = source[^1];
        int cursor = 0;
        for (int i = 1; i < targetCount - 1; i++)
        {
            float targetDist = total * (i / (float)(targetCount - 1));
            while (cursor < source.Count - 2 && cum[cursor + 1] < targetDist) cursor++;
            float span = cum[cursor + 1] - cum[cursor];
            float t = span > 1e-6f ? Math.Clamp((targetDist - cum[cursor]) / span, 0f, 1f) : 0f;
            var p0 = source[cursor];
            var p1 = source[cursor + 1];
            result[i] = new InkPoint(
                p0.X + (p1.X - p0.X) * t,
                p0.Y + (p1.Y - p0.Y) * t,
                p0.Pressure + (p1.Pressure - p0.Pressure) * t,
                p0.Width + (p1.Width - p0.Width) * t,
                p0.TimeMs + (p1.TimeMs - p0.TimeMs) * t,
                p0.HasPressure || p1.HasPressure,
                p0.TiltX + (p1.TiltX - p0.TiltX) * t,
                p0.TiltY + (p1.TiltY - p0.TiltY) * t);
        }
        return result;
    }
}
