using System.Numerics;
using InkCanvas.Core.Ink;

namespace InkCanvas.Modules.FormatCompatibility;

internal sealed partial class EnbFormat
{
    private const string ShapeProvider = "enb-shape";
    private static readonly float ArrowLength = MathF.Sqrt(34f);
    private static readonly float ArrowWidthScale = 3f / ArrowLength;
    private static readonly float ArrowHeightScale = 5f / ArrowLength;

    private static void ReadShapeElement(string type, Dictionary<string, string> data, long order,
        List<InkStroke> strokes, ref int budget)
    {
        float thickness = ReadPositiveFloat(data, "Thickness", 3f);
        if (thickness > 100_000f) thickness = 100_000f;
        var color = ParseColor(data.GetValueOrDefault("ForegroundColor"));
        var groupId = Guid.NewGuid();

        switch (type)
        {
            case "Ellipse":
                ReadEllipse(data, groupId, color, thickness, order, strokes, ref budget);
                break;
            case "StraightLine":
                ReadStraightLine(data, groupId, color, thickness, order, strokes, ref budget);
                break;
            case "Arrow":
                ReadArrow(data, groupId, color, thickness, order, strokes, ref budget);
                break;
            case "DottedLine":
                ReadDottedLine(data, groupId, color, thickness, order, strokes, ref budget);
                break;
            case "WavyLine":
                ReadWavyLine(data, groupId, color, thickness, order, strokes, ref budget);
                break;
            case "Polygon":
                ReadPolygon(data, defaultClosed: false, groupId, color, thickness, order, strokes, ref budget);
                break;
            case "Rectangle":
            case "Parallelogram":
            case "Trapezoidal":
            case "IsoscelesTriangle":
            case "RightTriangle":
                ReadPolygon(data, defaultClosed: true, groupId, color, thickness, order, strokes, ref budget);
                break;
        }
    }

    private static void ReadStraightLine(Dictionary<string, string> data, Guid groupId, InkColor color,
        float thickness, long order, List<InkStroke> strokes, ref int budget)
    {
        var pts = ParsePoints(data.GetValueOrDefault("Points"), readPressure: false, ref budget);
        if (pts.Length < 2) return;
        var vectors = new Vector2[pts.Length];
        for (int i = 0; i < pts.Length; i++) vectors[i] = new(pts[i].X, pts[i].Y);
        strokes.Add(MakeShapeStroke(vectors, groupId, color, thickness, order));
    }

    private static void ReadArrow(Dictionary<string, string> data, Guid groupId, InkColor color,
        float thickness, long order, List<InkStroke> strokes, ref int budget)
    {
        var pts = ParsePoints(data.GetValueOrDefault("Points"), readPressure: false, ref budget);
        if (pts.Length < 2) return;
        var p0 = new Vector2(pts[0].X, pts[0].Y);
        var p1 = new Vector2(pts[^1].X, pts[^1].Y);
        var delta = p1 - p0;
        float length = delta.Length();
        if (length < 1e-4f || budget < 3) return;

        var u = delta / length;
        var n = new Vector2(-u.Y, u.X);
        float size = (ArrowLength * thickness) / 2f;
        if (length < ArrowLength * 4f)
            size = MathF.Min((thickness * length) / 8f, size);
        size = MathF.Min(size, length);

        var basePoint = p1 - u * (ArrowHeightScale * size);
        var wing1 = basePoint - n * (ArrowWidthScale * size);
        var wing2 = basePoint + n * (ArrowWidthScale * size);

        strokes.Add(MakeShapeStroke(new[] { p0, p1 }, groupId, color, thickness, order));
        budget -= 3;
        strokes.Add(MakeShapeStroke(new[] { wing1, p1, wing2 }, groupId, color, thickness, order));
    }

    private static void ReadDottedLine(Dictionary<string, string> data, Guid groupId, InkColor color,
        float thickness, long order, List<InkStroke> strokes, ref int budget)
    {
        var pts = ParsePoints(data.GetValueOrDefault("Points"), readPressure: false, ref budget);
        if (pts.Length < 2) return;
        var p0 = new Vector2(pts[0].X, pts[0].Y);
        var p1 = new Vector2(pts[^1].X, pts[^1].Y);
        var delta = p1 - p0;
        float length = delta.Length();
        if (length < 1e-4f) return;

        float period = thickness * 4f;
        if (period < 0.5f)
        {
            strokes.Add(MakeShapeStroke(new[] { p0, p1 }, groupId, color, thickness, order));
            return;
        }
        int maxSegments = Math.Min(MaxStrokePoints / 2, budget / 2);
        int count = (int)(length / period);
        if (count + 1 > maxSegments)
        {
            strokes.Add(MakeShapeStroke(new[] { p0, p1 }, groupId, color, thickness, order));
            return;
        }

        var u = delta / length;
        for (int i = 0; i <= count; i++)
        {
            float start = i * period;
            if (start >= length) break;
            float end = MathF.Min(length, start + thickness);
            budget -= 2;
            strokes.Add(MakeShapeStroke(new[] { p0 + u * start, p0 + u * end }, groupId, color, thickness, order));
        }
    }

    private static void ReadWavyLine(Dictionary<string, string> data, Guid groupId, InkColor color,
        float thickness, long order, List<InkStroke> strokes, ref int budget)
    {
        var pts = ParsePoints(data.GetValueOrDefault("Points"), readPressure: false, ref budget);
        if (pts.Length < 2) return;
        var p0 = new Vector2(pts[0].X, pts[0].Y);
        var p1 = new Vector2(pts[^1].X, pts[^1].Y);
        var delta = p1 - p0;
        float length = delta.Length();
        if (length < 1e-4f) return;

        float diameter = thickness * 2f;
        if (diameter < 0.5f)
        {
            strokes.Add(MakeShapeStroke(new[] { p0, p1 }, groupId, color, thickness, order));
            return;
        }
        const int stepsPerArc = 8;
        int arcs = (int)(length / diameter) + 1;
        int totalPoints = 1 + arcs * stepsPerArc;
        if (totalPoints > MaxStrokePoints || totalPoints > budget)
        {
            strokes.Add(MakeShapeStroke(new[] { p0, p1 }, groupId, color, thickness, order));
            return;
        }

        var u = delta / length;
        var n = new Vector2(-u.Y, u.X);
        var wave = new List<Vector2>(totalPoints) { p0 };
        for (int i = 0; i < arcs; i++)
        {
            float cx = i * diameter + thickness;
            float sign = (i % 2 == 0) ? 1f : -1f;
            for (int step = 1; step <= stepsPerArc; step++)
            {
                // Alternate upper/lower semicircles matching WavyLine.java arcTo(0, ±180).
                float angle = MathF.PI * (1f - step / (float)stepsPerArc);
                float localX = cx + thickness * MathF.Cos(angle);
                float localY = sign * thickness * MathF.Sin(angle);
                wave.Add(p0 + u * localX + n * localY);
            }
        }
        budget -= wave.Count;
        strokes.Add(MakeShapeStroke(wave, groupId, color, thickness, order));
    }

    private static void ReadPolygon(Dictionary<string, string> data, bool defaultClosed, Guid groupId,
        InkColor color, float thickness, long order, List<InkStroke> strokes, ref int budget)
    {
        var pts = ParsePoints(data.GetValueOrDefault("Points"), readPressure: false, ref budget);
        if (pts.Length < 2) return;
        bool closed = data.TryGetValue("IsClosed", out string rawClosed) && bool.TryParse(rawClosed, out bool parsedClosed)
            ? parsedClosed
            : defaultClosed;

        bool appendClosing = closed && pts.Length >= 3 && (pts[0].X != pts[^1].X || pts[0].Y != pts[^1].Y) && budget >= 1;
        var vectors = new Vector2[pts.Length + (appendClosing ? 1 : 0)];
        for (int i = 0; i < pts.Length; i++) vectors[i] = new(pts[i].X, pts[i].Y);
        if (appendClosing)
        {
            vectors[^1] = vectors[0];
            budget -= 1;
        }
        // EasiNote Polygon.java writes ForegroundColor into BackgroundColor and strokes without fill.
        strokes.Add(MakeShapeStroke(vectors, groupId, color, thickness, order));
    }

    private static void ReadEllipse(Dictionary<string, string> data, Guid groupId, InkColor color,
        float thickness, long order, List<InkStroke> strokes, ref int budget)
    {
        if (!TryParseSinglePoint(data.GetValueOrDefault("StartPoint"), readPressure: false, out var start)
            || !TryParseSinglePoint(data.GetValueOrDefault("EndPoint"), readPressure: false, out var end))
            return;

        float cx = (start.X + end.X) * 0.5f;
        float cy = (start.Y + end.Y) * 0.5f;
        float rx = MathF.Abs(end.X - start.X) * 0.5f;
        float ry = MathF.Abs(end.Y - start.Y) * 0.5f;
        if (rx <= 0 && ry <= 0) return;

        int segments = Math.Clamp((int)MathF.Ceiling(MathF.Tau * MathF.Sqrt(MathF.Max(rx, ry) * 0.5f)), 24, 512);
        if (segments + 1 > budget) return;
        budget -= segments + 1;

        var transform = ParseTransform(data.GetValueOrDefault("Transform"));
        var points = new Vector2[segments + 1];
        for (int i = 0; i < segments; i++)
        {
            float angle = MathF.Tau * i / segments;
            var local = new Vector2(cx + rx * MathF.Cos(angle), cy + ry * MathF.Sin(angle));
            points[i] = Vector2.Transform(local, transform);
        }
        points[^1] = points[0];
        strokes.Add(MakeShapeStroke(points, groupId, color, thickness, order));
    }

    private static InkStroke MakeShapeStroke(IReadOnlyList<Vector2> positions, Guid groupId, InkColor color,
        float thickness, long order)
    {
        var points = new InkPoint[positions.Count];
        for (int i = 0; i < positions.Count; i++)
            points[i] = new InkPoint(positions[i].X, positions[i].Y, 0.5f, thickness, i);

        var stroke = new InkStroke(new StrokeAttributes
        {
            Color = color,
            BaseWidth = thickness,
            TaperKind = TaperKind.None,
            IsHighlighter = false,
            HighlighterAlpha = color.A,
        })
        {
            InkLayerIndex = 0,
            LayerOrder = order,
            ShapeSource = new ShapeSource(groupId, ShapeProvider, null),
        };
        stroke.RestorePoints(points);
        stroke.Complete();
        return stroke;
    }
}
