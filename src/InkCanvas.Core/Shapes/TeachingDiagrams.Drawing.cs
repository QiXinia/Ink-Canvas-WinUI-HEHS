using System.Numerics;
using InkCanvas.Core.Ink;

namespace InkCanvas.Core.Shapes;

public static partial class TeachingDiagrams
{
    internal readonly record struct Frame(Vector2 Origin, Vector2 X, Vector2 Y)
    {
        public Vector2 Map(Vector2 point) => Origin + X * point.X + Y * point.Y;
        public Vector2 Unmap(Vector2 point)
        {
            var offset = point - Origin;
            return new(Vector2.Dot(offset, X) / X.LengthSquared(), Vector2.Dot(offset, Y) / Y.LengthSquared());
        }
    }

    internal static bool TryFrame(Preset preset, Vector2 start, Vector2 end, out Frame frame)
    {
        frame = default;
        var delta = end - start;
        float length = delta.Length();
        if (!float.IsFinite(length) || length < 2) return false;
        if (preset.Frame == FrameKind.Terminals)
        {
            var cross = new Vector2(-delta.Y, delta.X) * MathF.Min(.48f, 140 / length);
            frame = new(start - cross / 2, delta, cross);
            return true;
        }

        var size = Vector2.Abs(delta);
        if (size.X < 2 || size.Y < 2) return false;
        var origin = Vector2.Min(start, end);
        if (preset.Frame == FrameKind.Square)
        {
            float side = MathF.Min(size.X, size.Y);
            origin += (size - new Vector2(side)) / 2;
            size = new(side);
        }
        frame = new(origin, new(size.X, 0), new(0, size.Y));
        return true;
    }

    internal static Vector2 HandlePosition(Preset preset, float[] parameters, int index)
    {
        int offset = 4 + 2 * index;
        var handle = preset.Handles[index];
        if (parameters.Length < offset + 2) return handle.Position;
        var position = Vector2.Clamp(new(parameters[offset], parameters[offset + 1]), new(.06f), new(.94f));
        return handle.Motion switch
        {
            Motion.Horizontal => new(position.X, handle.Position.Y),
            Motion.Vertical => new(handle.Position.X, position.Y),
            _ => position,
        };
    }

    internal static List<InkStroke> Draw(ShapeKind kind, Vector2 start, Vector2 end, float[] parameters, StrokeAttributes attrs)
    {
        var preset = Get(kind);
        if (!TryFrame(preset, start, end, out var frame)) return [];
        var drawing = new Drawing(frame, attrs);
        var handles = new Vector2[preset.Handles.Length];
        for (int i = 0; i < handles.Length; i++) handles[i] = HandlePosition(preset, parameters, i);
        switch (preset.Subject)
        {
            case TeachingDiagramSubject.Geometry: DrawGeometry(drawing, kind, handles); break;
            case TeachingDiagramSubject.Statistics: DrawStatistics(drawing, kind, handles); break;
            case TeachingDiagramSubject.Mechanics: DrawMechanics(drawing, kind, handles); break;
            case TeachingDiagramSubject.Circuits: DrawCircuit(drawing, kind, handles); break;
            case TeachingDiagramSubject.Optics: DrawOptics(drawing, kind, handles); break;
            case TeachingDiagramSubject.FieldsAndFluids: DrawFieldsAndFluids(drawing, kind, handles); break;
            case TeachingDiagramSubject.Functions: DrawFunctions(drawing, kind); break;
            case TeachingDiagramSubject.Chemistry: DrawChemistry(drawing, kind); break;
            case TeachingDiagramSubject.MolecularStructure: DrawChemistry(drawing, kind); break;
            case TeachingDiagramSubject.ChemistryCharts: DrawChemistry(drawing, kind); break;
            case TeachingDiagramSubject.Biology: DrawBiology(drawing, kind); break;
            case TeachingDiagramSubject.Engineering: DrawEngineering(drawing, kind); break;
        }
        return drawing.Strokes;
    }

    private sealed class Drawing(Frame frame, StrokeAttributes attributes)
    {
        private StrokeAttributes _guide;
        public List<InkStroke> Strokes { get; } = [];
        public float Ratio { get; } = frame.X.Length() / frame.Y.Length();

        public void Line(float x1, float y1, float x2, float y2) => Line(new(x1, y1), new(x2, y2));

        public void Line(Vector2 a, Vector2 b)
        {
            if (Vector2.DistanceSquared(a, b) > 1e-8f)
                Strokes.Add(ShapeGenerator.Stroke(attributes, frame.Map(a), frame.Map(b)));
        }

        public void Poly(params (float X, float Y)[] points)
        {
            var path = new Vector2[points.Length];
            for (int i = 0; i < points.Length; i++) path[i] = frame.Map(new(points[i].X, points[i].Y));
            Strokes.Add(ShapeGenerator.Stroke(attributes, path));
        }

        public void Rectangle(float l, float t, float r, float b) => Poly((l, t), (r, t), (r, b), (l, b), (l, t));

        public void Arrow(Vector2 a, Vector2 b)
        {
            Line(a, b);
            Head(a, b);
        }

        public void Arrow(float x1, float y1, float x2, float y2) => Arrow(new(x1, y1), new(x2, y2));

        public void Head(Vector2 a, Vector2 b)
        {
            var worldA = frame.Map(a);
            var worldB = frame.Map(b);
            var offset = worldB - worldA;
            float length = offset.Length();
            if (length <= .05f) return;
            var tip = offset * (MathF.Min(length * .30f, MathF.Min(frame.X.Length(), frame.Y.Length()) * .075f) / length);
            var side = new Vector2(-tip.Y, tip.X) * .45f;
            Strokes.Add(ShapeGenerator.Stroke(attributes, worldB - tip + side, worldB, worldB - tip - side));
        }

        public void Dash(float x1, float y1, float x2, float y2, int count = 8)
            => Dash(new(x1, y1), new(x2, y2), count);

        public void Dash(Vector2 a, Vector2 b, int count = 8)
        {
            if (Vector2.DistanceSquared(a, b) < 1e-8f) return;
            _guide ??= GuideAttributes();
            for (int i = 0; i < count; i++)
                Strokes.Add(ShapeGenerator.Stroke(_guide, frame.Map(Vector2.Lerp(a, b, (float)i / count)),
                    frame.Map(Vector2.Lerp(a, b, (i + .58f) / count))));
        }

        private StrokeAttributes GuideAttributes()
        {
            var guide = attributes.Clone();
            guide.BaseWidth *= .65f;
            guide.Color = guide.Color.WithAlpha((byte)(guide.Color.A * .75f));
            return guide;
        }

        public void Guide(Vector2 a, Vector2 b)
        {
            _guide ??= GuideAttributes();
            Strokes.Add(ShapeGenerator.Stroke(_guide, frame.Map(a), frame.Map(b)));
        }

        public void Dot(Vector2 point, float radius = .012f)
        {
            float rx = MathF.Min(radius, radius / Ratio);
            float ry = rx * Ratio;
            Curve(12, t => point + new Vector2(rx * MathF.Cos(t * MathF.Tau), ry * MathF.Sin(t * MathF.Tau)));
        }

        public void Arc(Vector2 center, float rx, float ry, float start = 0, float sweep = MathF.Tau)
        {
            int segments = Math.Clamp((int)MathF.Ceiling(MathF.Abs(sweep) * 7), 4, 44);
            Curve(segments, t => center + new Vector2(rx * MathF.Cos(start + t * sweep), ry * MathF.Sin(start + t * sweep)));
        }

        public void Curve(int segments, Func<float, Vector2> sample)
        {
            var points = new Vector2[segments + 1];
            for (int i = 0; i <= segments; i++) points[i] = frame.Map(sample(i / (float)segments));
            Strokes.Add(ShapeGenerator.Stroke(attributes, points));
        }

        public void Letter(char letter, float x, float y, float size)
        {
            switch (letter)
            {
                case 'A':
                    Poly((x - size / 2, y + size), (x, y - size), (x + size / 2, y + size));
                    Line(x - size / 3, y + size / 3, x + size / 3, y + size / 3);
                    break;
                case 'V':
                    Poly((x - size / 2, y - size), (x, y + size), (x + size / 2, y - size)); break;
                case 'M':
                    Poly((x - size / 2, y + size), (x - size / 2, y - size), (x, y), (x + size / 2, y - size), (x + size / 2, y + size));
                    break;
                case 'N':
                    Poly((x - size / 2, y + size), (x - size / 2, y - size), (x + size / 2, y + size), (x + size / 2, y - size));
                    break;
                case 'S':
                    Poly((x + size / 2, y - size), (x - size / 2, y - size), (x - size / 2, y), (x + size / 2, y),
                        (x + size / 2, y + size), (x - size / 2, y + size));
                    break;
                case '+':
                    Line(x, y - size, x, y + size); goto case '−';
                case '−':
                    Line(x - size, y, x + size, y); break;
            }
        }
    }
}
