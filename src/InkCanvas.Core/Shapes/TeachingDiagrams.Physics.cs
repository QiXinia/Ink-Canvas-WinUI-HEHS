using System.Numerics;

namespace InkCanvas.Core.Shapes;

public static partial class TeachingDiagrams
{
    private static void DrawOptics(Drawing d, ShapeKind kind, Vector2[] p)
    {
        switch (kind)
        {
            case ShapeKind.ConvexLens:
            case ShapeKind.ConcaveLens:
            {
                bool convex = kind == ShapeKind.ConvexLens;
                d.Dash(.05f, .53f, .95f, .53f, 10);
                for (int sign = -1; sign <= 1; sign += 2)
                    d.Curve(22, t =>
                    {
                        float spread = MathF.Sin(MathF.PI * t);
                        return new(.50f + sign * (convex ? .11f * spread : .105f - .067f * spread), .13f + .75f * t);
                    });
                if (!convex)
                {
                    d.Line(.395f, .13f, .605f, .13f);
                    d.Line(.395f, .88f, .605f, .88f);
                }
                float focalLength = Math.Clamp(p[1].X - .50f, .14f, .36f);
                d.Dot(new(.50f - focalLength, .53f)); d.Dot(new(.50f + focalLength, .53f));
                float y = Math.Clamp(p[0].Y, .20f, .46f);
                var incident = new Vector2(.48f, y);
                var focus = new Vector2(.50f + (convex ? focalLength : -focalLength), .53f);
                float slope = (focus.Y - y) / (focus.X - incident.X);
                float rayEnd = convex ? .89f : MathF.Min(.90f, incident.X + (.07f - y) / slope);
                d.Arrow(new(.07f, y), incident);
                d.Arrow(incident, new(rayEnd, y + slope * (rayEnd - incident.X)));
                if (!convex) d.Dash(focus, incident, 5);
                break;
            }
            case ShapeKind.PlaneMirror:
            case ShapeKind.Refraction:
            {
                var crossing = new Vector2(.50f, .50f);
                var incoming = new Vector2(Math.Clamp(p[0].X, .07f, .44f), Math.Clamp(p[0].Y, .08f, .43f));
                d.Line(.06f, .50f, .94f, .50f);
                d.Dash(.50f, .07f, .50f, .94f, 10);
                d.Arrow(incoming, crossing);
                d.Arc(crossing, .14f, .14f, -MathF.PI / 2,
                    MathF.Atan2(incoming.Y - .5f, incoming.X - .5f) + MathF.PI / 2);
                if (kind == ShapeKind.PlaneMirror)
                {
                    d.Arrow(crossing, new(1 - incoming.X, incoming.Y));
                    for (int i = 0; i < 8; i++)
                    {
                        float x = .08f + i * .11f;
                        d.Guide(new(x, .50f), new(x - .031f, .565f));
                    }
                }
                else
                {
                    var outgoing = new Vector2(Math.Clamp(p[1].X, .51f, .92f), Math.Clamp(p[1].Y, .57f, .94f));
                    d.Arrow(crossing, outgoing);
                    d.Arc(crossing, .14f, .14f, MathF.PI / 2,
                        MathF.Atan2(outgoing.Y - .5f, outgoing.X - .5f) - MathF.PI / 2);
                }
                break;
            }
            case ShapeKind.OpticalPrism:
                d.Poly((.5f, .15f), (.18f, .81f), (.82f, .81f), (.5f, .15f));
                d.Arrow(.06f, .36f, .342f, .475f);
                d.Line(.342f, .475f, .71f, .583f);
                d.Arrow(.71f, .583f, .93f, .72f);
                d.Guide(new(.71f, .583f), new(.93f, .81f));
                d.Guide(new(.71f, .583f), new(.93f, .88f));
                break;
            case ShapeKind.SineWave:
            case ShapeKind.StandingWave:
            {
                float amplitude = Math.Clamp(.50f - p[1].Y, .05f, .41f);
                float wavelength = Math.Clamp(p[0].X - .06f, .15f, .85f);
                const float width = .87f;
                d.Dash(.055f, .50f, .95f, .50f, 9);
                if (kind == ShapeKind.SineWave)
                {
                    int samples = Math.Clamp((int)MathF.Ceiling(width / wavelength * 22), 24, 140);
                    d.Curve(samples, t => new(.055f + t * width, .50f - amplitude * MathF.Sin(MathF.Tau * width * t / wavelength)));
                }
                else
                {
                    int lobes = Math.Clamp((int)MathF.Round(width * 2 / wavelength), 2, 8);
                    d.Curve(lobes * 10, t => new(.055f + t * width, .50f - amplitude * MathF.Sin(MathF.PI * lobes * t)));
                    d.Curve(lobes * 10, t => new(.055f + t * width, .50f + amplitude * MathF.Sin(MathF.PI * lobes * t)));
                    for (int i = 0; i <= lobes; i++) d.Dot(new(.055f + width * i / lobes, .50f), .009f);
                }
                break;
            }
            case ShapeKind.WavePulse:
            {
                var peak = new Vector2(Math.Clamp(p[0].X, .18f, .82f), Math.Clamp(p[0].Y, .08f, .43f));
                float width = MathF.Min(.18f, MathF.Min(peak.X - .06f, .94f - peak.X));
                d.Line(.06f, .56f, peak.X - width, .56f);
                d.Curve(32, t => new(peak.X + (2 * t - 1) * width, .56f - (.56f - peak.Y) * MathF.Pow(MathF.Sin(t * MathF.PI), 2)));
                d.Line(peak.X + width, .56f, .94f, .56f);
                break;
            }
            case ShapeKind.WaveInterference:
            {
                float left = Math.Clamp(p[0].X, .29f, .47f), right = Math.Clamp(p[1].X, .53f, .71f);
                for (int i = 1; i <= 4; i++)
                {
                    d.Arc(new(left, .50f), i * .068f, i * .068f);
                    d.Arc(new(right, .50f), i * .068f, i * .068f);
                }
                d.Dot(new(left, .50f)); d.Dot(new(right, .50f));
                break;
            }
        }
    }

    private static void DrawFieldsAndFluids(Drawing d, ShapeKind kind, Vector2[] p)
    {
        switch (kind)
        {
            case ShapeKind.BarMagnet:
            case ShapeKind.MagneticField:
            {
                d.Rectangle(.29f, .40f, .71f, .60f);
                d.Line(.50f, .40f, .50f, .60f);
                d.Letter('N', .395f, .50f, .061f);
                d.Letter('S', .605f, .50f, .061f);
                if (kind == ShapeKind.BarMagnet) break;
                for (int side = -1; side <= 1; side += 2)
                for (int i = 1; i <= 3; i++)
                {
                    float distance = i * .17f * side;
                    Vector2 Curve(float t)
                    {
                        float u = 1 - t;
                        float reach = i * .062f;
                        float x = .29f * u * u * u + (.21f - reach) * 3 * u * u * t
                            + (.79f + reach) * 3 * u * t * t + .71f * t * t * t;
                        return new(x, .50f + 3 * u * t * distance);
                    }
                    d.Curve(30, Curve);
                    d.Head(Curve(.43f), Curve(.55f));
                }
                break;
            }
            case ShapeKind.FieldBetweenPlates:
            {
                float top = Math.Clamp(p[0].Y, .21f, .44f);
                float bottom = 1 - top;
                d.Line(.09f, top, .91f, top);
                d.Line(.09f, bottom, .91f, bottom);
                for (int i = 0; i < 5; i++)
                {
                    float x = .18f + i * .16f;
                    d.Letter('+', x, top - .055f, .023f);
                    d.Letter('−', x, bottom + .055f, .023f);
                    d.Arrow(x, top + .025f, x, bottom - .025f);
                }
                break;
            }
            case ShapeKind.Buoyancy:
            {
                d.Poly((.08f, .15f), (.08f, .89f), (.92f, .89f), (.92f, .15f));
                var body = new Vector2(Math.Clamp(p[1].X, .24f, .76f), Math.Clamp(p[1].Y, .29f, .74f));
                float level = Math.Clamp(p[0].Y, .26f, .80f);
                bool intersects = MathF.Abs(level - body.Y) <= .095f;
                d.Line(.08f, level, intersects ? body.X - .11f : .92f, level);
                if (intersects) d.Line(body.X + .11f, level, .92f, level);
                d.Rectangle(body.X - .11f, body.Y - .095f, body.X + .11f, body.Y + .095f);
                d.Arrow(body.X, body.Y, body.X, body.Y - .23f);
                d.Arrow(body.X, body.Y, body.X, body.Y + .14f);
                break;
            }
            case ShapeKind.CommunicatingVessels:
            {
                d.Poly((.19f, .18f), (.19f, .85f), (.81f, .85f), (.81f, .18f));
                d.Poly((.38f, .18f), (.38f, .69f), (.62f, .69f), (.62f, .18f));
                float level = Math.Clamp(p[0].Y, .23f, .65f);
                d.Line(.19f, level, .38f, level);
                d.Line(.62f, level, .81f, level);
                d.Dash(.38f, level, .62f, level, 4);
                break;
            }
            case ShapeKind.HydraulicPress:
            {
                d.Poly((.14f, .28f), (.14f, .85f), (.89f, .85f), (.89f, .22f));
                d.Poly((.30f, .28f), (.30f, .69f), (.55f, .69f), (.55f, .22f));
                float small = Math.Clamp(p[0].Y, .30f, .65f), large = Math.Clamp(p[1].Y, .24f, .64f);
                d.Rectangle(.14f, small, .30f, small + .028f);
                d.Rectangle(.55f, large, .89f, large + .028f);
                d.Line(.22f, small - .13f, .22f, small);
                d.Line(.72f, large - .13f, .72f, large);
                d.Arrow(.22f, small - .20f, .22f, small - .12f);
                d.Arrow(.72f, large - .10f, .72f, large - .20f);
                d.Arrow(.36f, .77f, .63f, .77f);
                break;
            }
        }
    }
}
