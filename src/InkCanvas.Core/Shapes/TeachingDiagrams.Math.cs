using System.Numerics;

namespace InkCanvas.Core.Shapes;

public static partial class TeachingDiagrams
{
    private static void DrawGeometry(Drawing d, ShapeKind kind, Vector2[] p)
    {
        var delta = new Vector2(.5f, .5f);
        switch (kind)
        {
            case ShapeKind.AngleDiagram:
            {
                var vertex = new Vector2(.22f, .76f);
                d.Arrow(vertex, new(.93f, .76f));
                d.Arrow(vertex, p[0]);
                var ray = p[0] - vertex;
                float radius = MathF.Min(.19f, ray.Length() * .52f);
                if (radius > .01f) d.Arc(vertex, radius, radius, 0, MathF.Atan2(ray.Y, ray.X));
                break;
            }
            case ShapeKind.UnitCircle:
            {
                d.Arrow(.04f, .50f, .96f, .50f);
                d.Arrow(.50f, .96f, .50f, .04f);
                d.Arc(delta, .36f, .36f);
                Vector2 radius = PointOnCircle(delta, p[0], .36f);
                d.Arrow(delta, radius);
                d.Dash(radius, new(radius.X, delta.Y), 5);
                d.Dash(radius, new(delta.X, radius.Y), 5);
                d.Dot(radius);
                d.Arc(delta, .13f, .13f, 0, MathF.Atan2(radius.Y - delta.Y, radius.X - delta.X));
                break;
            }
            case ShapeKind.VectorParallelogram:
            {
                Vector2 origin = new(.17f, .78f);
                Vector2 sum = p[0] + p[1] - origin;
                d.Arrow(origin, p[0]); d.Arrow(origin, p[1]); d.Arrow(origin, sum);
                d.Dash(p[0], sum, 5); d.Dash(p[1], sum, 5);
                break;
            }
            case ShapeKind.CoordinateGrid:
                for (int i = 1; i <= 9; i++)
                {
                    float pos = i / 10f;
                    d.Guide(new(pos, .08f), new(pos, .92f));
                    d.Guide(new(.08f, pos), new(.92f, pos));
                    d.Line(pos, p[0].Y - .013f, pos, p[0].Y + .013f);
                    d.Line(p[0].X - .013f, pos, p[0].X + .013f, pos);
                }
                d.Arrow(.05f, p[0].Y, .96f, p[0].Y);
                d.Arrow(p[0].X, .95f, p[0].X, .04f);
                break;
            case ShapeKind.VennTwo:
                float center = Math.Clamp(p[0].X, .55f, .72f);
                d.Arc(new(1 - center, .5f), .255f, .255f);
                d.Arc(new(center, .5f), .255f, .255f);
                break;
            case ShapeKind.VennThree:
                d.Arc(new(.37f, .39f), .265f, .265f);
                d.Arc(new(.63f, .39f), .265f, .265f);
                d.Arc(new(.50f, .62f), .265f, .265f);
                break;
            case ShapeKind.FractionBar:
            {
                int count = Math.Clamp((int)MathF.Round(2 + 10 * p[0].X), 2, 12);
                int filled = Math.Clamp((int)MathF.Round(count * p[1].X), 0, count);
                const float left = .06f, top = .35f, right = .94f, bottom = .65f;
                float cell = (right - left) / count;
                d.Rectangle(left, top, right, bottom);
                for (int i = 0; i < count; i++)
                {
                    float x = left + i * cell;
                    if (i > 0) d.Line(x, top, x, bottom);
                    if (i >= filled) continue;
                    d.Guide(new(x + cell * .20f, .59f), new(x + cell * .54f, .41f));
                    d.Guide(new(x + cell * .47f, .59f), new(x + cell * .81f, .41f));
                }
                break;
            }
        }
    }

    private static void DrawStatistics(Drawing d, ShapeKind kind, Vector2[] p)
    {
        switch (kind)
        {
            case ShapeKind.BarChart:
            case ShapeKind.Histogram:
            case ShapeKind.LineChart:
            case ShapeKind.ScatterPlot:
            {
                const float baseline = .88f;
                d.Arrow(.10f, baseline, .96f, baseline);
                d.Arrow(.10f, baseline, .10f, .06f);
                for (int i = 1; i <= 3; i++) d.Guide(new(.12f, baseline - .2f * i), new(.92f, baseline - .2f * i));
                float halfWidth = kind == ShapeKind.BarChart ? .047f : .075f;
                for (int i = 0; i < p.Length; i++)
                {
                    Vector2 point = p[i];
                    point.X = Math.Clamp(point.X, .125f, .94f);
                    point.Y = Math.Clamp(point.Y, .08f, .84f);
                    if (kind is ShapeKind.BarChart or ShapeKind.Histogram)
                    {
                        float x = point.X, y = point.Y;
                        d.Poly((x - halfWidth, baseline), (x - halfWidth, y), (x + halfWidth, y), (x + halfWidth, baseline));
                    }
                    else
                    {
                        if (kind == ShapeKind.LineChart && i > 0)
                            d.Line(new(p[i - 1].X, Math.Clamp(p[i - 1].Y, .08f, .84f)), point);
                        d.Dot(point, .015f);
                    }
                }
                break;
            }
            case ShapeKind.BoxPlot:
            {
                float[] x = p.Select(point => point.X).Order().ToArray();
                d.Line(.07f, .75f, .95f, .75f);
                for (int i = 0; i < x.Length; i++) d.Line(x[i], .73f, x[i], .77f);
                d.Line(x[0], .5f, x[1], .5f);
                d.Line(x[3], .5f, x[4], .5f);
                d.Line(x[0], .43f, x[0], .57f);
                d.Line(x[4], .43f, x[4], .57f);
                d.Rectangle(x[1], .36f, x[3], .64f);
                d.Line(x[2], .36f, x[2], .64f);
                break;
            }
            case ShapeKind.PieChart:
            {
                Vector2 center = new(.5f);
                d.Arc(center, .39f, .39f);
                // Fix the first boundary at twelve o'clock. Each other boundary can be moved independently.
                d.Line(center, new(.5f, .11f));
                foreach (var point in p) d.Line(center, PointOnCircle(center, point, .39f));
                break;
            }
            case ShapeKind.ProbabilityTree:
            {
                Vector2 root = new(.10f, .5f);
                Vector2 one = new(Math.Clamp(p[0].X, .24f, .55f), Math.Clamp(p[0].Y, .12f, .43f));
                Vector2 two = new(Math.Clamp(p[1].X, one.X + .12f, .89f), Math.Clamp(p[1].Y, .16f, .38f));
                var first = new Vector2(one.X, 1 - one.Y);
                d.Line(root, one); d.Line(root, first);
                var far = new Vector2(two.X, two.Y - .10f);
                d.Line(one, far); d.Line(one, two);
                d.Line(first, new(two.X, 1 - two.Y)); d.Line(first, new(far.X, 1 - far.Y));
                d.Dot(root); d.Dot(one); d.Dot(first);
                foreach (float y in new[] { far.Y, two.Y, 1 - two.Y, 1 - far.Y }) d.Dot(new(two.X, y));
                break;
            }
        }
    }

    private static Vector2 PointOnCircle(Vector2 center, Vector2 point, float radius)
    {
        var delta = point - center;
        return center + (delta.LengthSquared() < .00001f ? Vector2.UnitX : Vector2.Normalize(delta)) * radius;
    }
}
