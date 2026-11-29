using System.Numerics;

namespace InkCanvas.Core.Shapes;

public static partial class TeachingDiagrams
{
    private static void DrawMechanics(Drawing d, ShapeKind kind, Vector2[] p)
    {
        switch (kind)
        {
            case ShapeKind.ForceDiagram:
                d.Rectangle(.39f, .40f, .61f, .60f);
                foreach (var tip in p) d.Arrow(new(.50f, .50f), tip);
                break;
            case ShapeKind.InclinedPlane:
            {
                Vector2 top = new(Math.Clamp(p[0].X, .46f, .91f), Math.Clamp(p[0].Y, .12f, .69f));
                Vector2 foot = new(.09f, .85f);
                d.Poly((foot.X, foot.Y), (top.X, top.Y), (top.X, foot.Y), (foot.X, foot.Y));
                var direction = Vector2.Normalize(top - foot);
                var up = new Vector2(direction.Y, -direction.X);
                var a = Vector2.Lerp(foot, top, .53f);
                var b = a + direction * .18f;
                var c = b + up * .095f;
                var e = a + up * .095f;
                d.Poly((a.X, a.Y), (b.X, b.Y), (c.X, c.Y), (e.X, e.Y), (a.X, a.Y));
                d.Arc(foot, .15f, .15f, MathF.Atan2(direction.Y, direction.X), -MathF.Atan2(direction.Y, direction.X));
                break;
            }
            case ShapeKind.Pulley:
            {
                Vector2 center = new(.50f, .33f);
                d.Line(.28f, .08f, .72f, .08f);
                d.Line(.50f, .08f, .50f, .33f);
                d.Arc(center, .18f, .15f);
                d.Dot(center);
                d.Line(.32f, .33f, .32f, Math.Clamp(p[0].Y, .49f, .85f));
                d.Line(.68f, .33f, .68f, Math.Clamp(p[1].Y, .49f, .85f));
                foreach (var end in p)
                {
                    float y = Math.Clamp(end.Y, .49f, .85f);
                    d.Rectangle(end.X - .065f, y, end.X + .065f, y + .10f);
                }
                break;
            }
            case ShapeKind.Lever:
            {
                float pivot = Math.Clamp(p[0].X, .22f, .78f);
                d.Line(.08f, .5f, .93f, .5f);
                d.Poly((pivot, .50f), (pivot + .09f, .71f), (pivot - .09f, .71f), (pivot, .50f));
                d.Arrow(.15f, .20f, .15f, .50f);
                d.Arrow(.85f, .20f, .85f, .50f);
                d.Guide(new(.15f, .73f), new(.85f, .73f));
                foreach (float x in new[] { .15f, pivot, .85f }) d.Line(x, .71f, x, .76f);
                break;
            }
            case ShapeKind.Spring:
            {
                d.Line(0, .5f, .12f, .5f);
                for (int i = 0; i <= 12; i++)
                {
                    float x = .15f + i * .70f / 13;
                    float left = i == 0 ? .12f : x;
                    float y = i == 0 ? .5f : i % 2 == 0 ? .72f : .28f;
                    float nextY = i == 12 ? .5f : i % 2 == 0 ? .28f : .72f;
                    d.Line(left, y, i == 12 ? .88f : x + .70f / 13, nextY);
                }
                d.Line(.88f, .5f, 1, .5f);
                break;
            }
            case ShapeKind.Pendulum:
            {
                Vector2 pivot = new(.5f, .17f);
                Vector2 bob = new(p[0].X, Math.Clamp(p[0].Y, .35f, .84f));
                float length = MathF.Min(Vector2.Distance(pivot, bob), .67f);
                bob = PointOnCircle(pivot, bob, length);
                float angle = MathF.Atan2(bob.Y - pivot.Y, bob.X - pivot.X);
                d.Line(.29f, .17f, .71f, .17f);
                d.Dash(pivot, pivot + new Vector2(0, length), 8);
                d.Line(pivot, bob);
                d.Arc(bob, .048f, .048f);
                d.Arc(pivot, .17f, .17f, MathF.PI / 2, angle - MathF.PI / 2);
                break;
            }
            case ShapeKind.Projectile:
            {
                const float floor = .86f;
                float impact = Math.Clamp(p[1].X, .50f, .94f);
                var apex = new Vector2(Math.Clamp(p[0].X, .24f, impact - .12f), Math.Clamp(p[0].Y, .13f, .68f));
                float span = impact - apex.X;
                float start = MathF.Max(.08f, apex.X - span);
                d.Line(.05f, floor, .95f, floor);
                d.Curve(32, t =>
                {
                    float x = start + t * (impact - start);
                    float fromApex = (x - apex.X) / span;
                    return new(x, apex.Y + (floor - apex.Y) * fromApex * fromApex);
                });
                d.Dash(apex, new(apex.X, floor), 7);
                d.Dot(apex);
                break;
            }
            case ShapeKind.Collision:
            {
                float first = Math.Clamp(p[0].X, .14f, .41f), second = Math.Clamp(p[1].X, .59f, .86f);
                d.Dash(.06f, .6f, .94f, .6f);
                float radiusX = MathF.Min(.085f, .12f / d.Ratio);
                float radiusY = radiusX * d.Ratio;
                d.Arc(new(first, .6f), radiusX, radiusY);
                d.Arc(new(second, .6f), radiusX, radiusY);
                d.Arrow(first - .07f, .37f, first + .17f, .37f);
                d.Arrow(second + .07f, .37f, second - .17f, .37f);
                break;
            }
            case ShapeKind.CircularMotion:
            {
                Vector2 center = new(.5f);
                var dot = PointOnCircle(center, p[0], .32f);
                var radius = dot - center;
                d.Arc(center, .32f, .32f);
                d.Dash(center, dot, 7);
                d.Dot(dot, .023f);
                d.Arrow(dot, dot + new Vector2(-radius.Y, radius.X) * .52f);
                d.Arrow(dot, dot - radius * .55f);
                break;
            }
        }
    }

    private static void DrawCircuit(Drawing d, ShapeKind kind, Vector2[] p)
    {
        const float line = .5f;
        switch (kind)
        {
            case ShapeKind.Resistor:
            case ShapeKind.VariableResistor:
                ResistorBody(d, 0, 1, line, .16f);
                if (kind == ShapeKind.VariableResistor) d.Arrow(.30f, .82f, .70f, .18f);
                break;
            case ShapeKind.CircuitCell:
                CellSymbol(d, 0, 1, line, .23f, 1);
                break;
            case ShapeKind.CircuitBattery:
                CellSymbol(d, 0, 1, line, .23f, 2);
                break;
            case ShapeKind.CircuitSwitch:
            {
                float end = Math.Clamp(p[0].Y, .14f, .48f);
                if (end > .46f) end = line;
                d.Line(0, line, .31f, line);
                d.Line(.69f, line, 1, line);
                d.Line(.31f, line, .69f, end);
                d.Dot(new(.31f, line), .018f);
                d.Dot(new(.69f, line), .018f);
                break;
            }
            case ShapeKind.CircuitLamp:
            case ShapeKind.Ammeter:
            case ShapeKind.Voltmeter:
            case ShapeKind.CircuitMotor:
            {
                float radiusX = MathF.Min(.22f, .34f / d.Ratio);
                float radiusY = radiusX * d.Ratio;
                d.Line(0, line, .50f - radiusX, line);
                d.Line(.50f + radiusX, line, 1, line);
                d.Arc(new(.50f, line), radiusX, radiusY);
                float sideX = radiusX * .64f, sideY = radiusY * .64f;
                if (kind == ShapeKind.CircuitLamp)
                {
                    d.Line(.50f - sideX, line - sideY, .50f + sideX, line + sideY);
                    d.Line(.50f - sideX, line + sideY, .50f + sideX, line - sideY);
                }
                else d.Letter(kind == ShapeKind.Ammeter ? 'A' : kind == ShapeKind.Voltmeter ? 'V' : 'M', .50f, line, sideX);
                break;
            }
            case ShapeKind.Capacitor:
                d.Line(0, line, .45f, line); d.Line(.55f, line, 1, line);
                d.Line(.45f, .22f, .45f, .78f); d.Line(.55f, .22f, .55f, .78f);
                break;
            case ShapeKind.Inductor:
                d.Line(0, line, .16f, line); d.Line(.84f, line, 1, line);
                for (int i = 0; i < 4; i++)
                    d.Arc(new(.245f + i * .17f, line), .085f, .26f, MathF.PI, MathF.PI);
                break;
            case ShapeKind.Diode:
                d.Line(0, line, .34f, line); d.Line(.64f, line, 1, line);
                d.Poly((.34f, .22f), (.64f, line), (.34f, .78f), (.34f, .22f));
                d.Line(.64f, .22f, .64f, .78f);
                break;
            case ShapeKind.CircuitGround:
                d.Line(.50f, .16f, .50f, .54f);
                d.Line(.23f, .54f, .77f, .54f);
                d.Line(.32f, .64f, .68f, .64f);
                d.Line(.41f, .74f, .59f, .74f);
                break;
            case ShapeKind.SeriesCircuit:
                d.Poly((.12f, .28f), (.12f, .8f));
                d.Poly((.88f, .28f), (.88f, .8f));
                ResistorBody(d, .12f, .50f, .28f, .085f);
                ResistorBody(d, .50f, .88f, .28f, .085f);
                CellSymbol(d, .12f, .88f, .8f, .12f, 1);
                break;
            case ShapeKind.ParallelCircuit:
                d.Line(.12f, .21f, .12f, .82f);
                d.Line(.88f, .21f, .88f, .82f);
                ResistorBody(d, .12f, .88f, .21f, .067f);
                ResistorBody(d, .12f, .88f, .48f, .067f);
                CellSymbol(d, .12f, .88f, .82f, .10f, 1);
                d.Dot(new(.12f, .48f)); d.Dot(new(.88f, .48f));
                break;
        }
    }

    private static void ResistorBody(Drawing d, float left, float right, float y, float halfHeight)
    {
        float a = left + .26f * (right - left), b = right - .26f * (right - left);
        d.Line(left, y, a, y);
        d.Rectangle(a, y - halfHeight, b, y + halfHeight);
        d.Line(b, y, right, y);
    }

    private static void CellSymbol(Drawing d, float left, float right, float y, float height, int cells)
    {
        float width = right - left;
        float gap = width * .11f;
        float previous = left;
        float plate = (left + right) / 2 - (cells * 2 - 1) * gap / 2;
        for (int i = 0; i < cells; i++)
        {
            d.Line(previous, y, plate, y);
            d.Line(plate, y - height, plate, y + height);
            previous = plate + gap;
            d.Line(previous, y - .56f * height, previous, y + .56f * height);
            plate += 2 * gap;
        }
        d.Line(previous, y, right, y);
    }
}
