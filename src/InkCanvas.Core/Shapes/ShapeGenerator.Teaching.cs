using System.Numerics;
using InkCanvas.Core.Ink;

namespace InkCanvas.Core.Shapes;

public static partial class ShapeGenerator
{
    private static void AddNumberLine(List<InkStroke> result, StrokeAttributes attributes, Vector2 start, Vector2 end)
        => AddNumberLine(result, attributes, start, end, .5f, 24, false, null);

    internal static void AddNumberLine(List<InkStroke> result, StrokeAttributes attributes, Vector2 start, Vector2 end,
        float zero, float spacing, bool reversed, (float Start, float End, bool StartClosed, bool EndClosed)? interval)
    {
        var delta = end - start;
        float length = delta.Length();
        if (!float.IsFinite(length) || length < 8) return;
        var axis = delta / length;
        var normal = new Vector2(-axis.Y, axis.X);
        float arrow = Math.Clamp(length / 9, 5, 18);
        result.Add(Stroke(attributes, start, end));
        var tip = reversed ? start : end;
        var arrowBase = tip + (reversed ? axis : -axis) * arrow;
        result.Add(Stroke(attributes, arrowBase + normal * arrow * .45f, tip, arrowBase - normal * arrow * .45f));
        spacing = MathF.Max(spacing, length / 64);
        var origin = start + axis * (zero * length);
        int firstTick = (int)MathF.Ceiling(-zero * length / spacing);
        int lastTick = (int)MathF.Floor((1 - zero) * length / spacing);
        for (int i = firstTick; i <= lastTick; i++)
        {
            var tick = origin + axis * (i * spacing);
            var offset = normal * (i == 0 ? 7 : 4);
            result.Add(Stroke(attributes, tick - offset, tick + offset));
        }
        if (interval is not { } range) return;
        var a = Vector2.Lerp(start, end, range.Start);
        var b = Vector2.Lerp(start, end, range.End);
        const float height = 18;
        var highlight = attributes.Clone();
        highlight.Color = highlight.Color.WithAlpha((byte)Math.Min((int)highlight.Color.A, 90));
        highlight.BaseWidth = 8;
        result.Add(Stroke(highlight, a - normal * height, b - normal * height));
        result.Add(Stroke(attributes, a, a - normal * height));
        result.Add(Stroke(attributes, b, b - normal * height));
        AddEndpoint(a - normal * height, range.StartClosed);
        AddEndpoint(b - normal * height, range.EndClosed);

        void AddEndpoint(Vector2 center, bool closed)
        {
            if (closed)
            {
                var dot = attributes.Clone();
                dot.BaseWidth = Math.Max(6, dot.BaseWidth);
                result.Add(Stroke(dot, center));
                return;
            }
            var ring = new Vector2[17];
            for (int i = 0; i < ring.Length; i++)
            {
                var (sin, cos) = MathF.SinCos(MathF.Tau * i / 16);
                ring[i] = center + 4 * new Vector2(cos, sin);
            }
            result.Add(Stroke(attributes, ring));
        }
    }

    private static void AddEqualityMark(List<InkStroke> result, StrokeAttributes attributes, Vector2 start, Vector2 end)
    {
        var segment = end - start;
        float length = segment.Length();
        if (length < 3 || !float.IsFinite(length)) return;
        var midpoint = (start + end) / 2;
        var mark = new Vector2(-segment.Y, segment.X) * (Math.Clamp(length * .07f, 3, 8) / length);
        result.Add(Stroke(attributes, midpoint - mark, midpoint + mark));
    }

    private static void AddTeachingArc(List<InkStroke> result, StrokeAttributes attributes, Vector2 center, Vector2 end, bool close)
    {
        var offset = end - center;
        float radius = offset.Length();
        if (radius < 2 || !float.IsFinite(radius)) return;
        float sweep = MathF.Atan2(offset.Y, offset.X);
        if (MathF.Abs(sweep) < .035f) sweep = MathF.CopySign(.035f, sweep);
        int segments = Math.Clamp((int)MathF.Ceiling(MathF.Abs(sweep) * 20), 5, 64);
        var points = new Vector2[segments + 1 + (close ? 1 : 0)];
        for (int i = 0; i <= segments; i++)
        {
            var (sin, cos) = MathF.SinCos(sweep * i / segments);
            points[i] = center + radius * new Vector2(cos, sin);
        }
        if (close) points[^1] = points[0];
        result.Add(Stroke(attributes, points));
    }
}
