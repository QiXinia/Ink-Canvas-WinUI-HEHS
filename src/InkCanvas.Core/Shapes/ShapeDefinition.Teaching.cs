using System.Numerics;
using System.Text.Json.Serialization;
using InkCanvas.Core.Ink;

namespace InkCanvas.Core.Shapes;

public readonly record struct NumberLineOptions(bool Reversed, bool ShowInterval, bool StartClosed, bool EndClosed);
[Flags]
public enum TeachingGuides { None = 0, Axis = 1, Directrix = 2, LatusRectum = 4, Height = 8, AxialSection = 16 }

public sealed partial record ShapeDefinition
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NumberLineOptions? NumberLine { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public TeachingGuides Guides { get; init; }

    [JsonIgnore]
    public TeachingGuides AvailableGuides => Kind switch
    {
        ShapeKind.EllipseWithFoci or ShapeKind.EllipseWithFociFromCenter or ShapeKind.ParabolaUpWithFoci
        or ShapeKind.ParabolaWithFoci or ShapeKind.HyperbolaWithFoci or ShapeKind.HyperbolaWithFociAndAsymptotes
            => TeachingGuides.Axis | TeachingGuides.Directrix | TeachingGuides.LatusRectum,
        ShapeKind.Cube or ShapeKind.Cuboid or ShapeKind.Cylinder or ShapeKind.Cone or ShapeKind.Sphere
            => TeachingGuides.Height | TeachingGuides.AxialSection,
        _ => TeachingGuides.None
    };

    private float NumberParameter(int index, float minimum, float maximum, float fallback) =>
        Parameters.Length > index ? Math.Clamp(Parameters[index], minimum, maximum) : fallback;

    private Vector2[] DiagramControls(Vector2 start, Vector2 end)
    {
        var preset = TeachingDiagrams.Get(Kind);
        if (!TeachingDiagrams.TryFrame(preset, start, end, out var frame)) return [start, end];
        var controls = new Vector2[2 + preset.Handles.Length];
        controls[0] = start;
        controls[1] = end;
        for (int i = 0; i < preset.Handles.Length; i++)
            controls[i + 2] = frame.Map(TeachingDiagrams.HandlePosition(preset, Parameters, i));
        return controls;
    }

    private ShapeDefinition MoveDiagramControl(int control, Vector2 start, Vector2 end, Vector2 target)
    {
        var preset = TeachingDiagrams.Get(Kind);
        if (control == 0) start = target;
        else if (control == 1) end = target;
        if (!TeachingDiagrams.TryFrame(preset, start, end, out var frame)) return this;
        var values = new float[4 + preset.Handles.Length * 2];
        values[0] = start.X; values[1] = start.Y; values[2] = end.X; values[3] = end.Y;
        for (int i = 0; i < preset.Handles.Length; i++)
        {
            var point = TeachingDiagrams.HandlePosition(preset, Parameters, i);
            if (control == i + 2)
            {
                point = Vector2.Clamp(frame.Unmap(target), new(.06f), new(.94f));
                var handle = preset.Handles[i];
                if (handle.Motion == TeachingDiagrams.Motion.Horizontal) point.Y = handle.Position.Y;
                if (handle.Motion == TeachingDiagrams.Motion.Vertical) point.X = handle.Position.X;
                if (Kind == ShapeKind.BoxPlot)
                {
                    float min = i == 0 ? .06f : TeachingDiagrams.HandlePosition(preset, Parameters, i - 1).X;
                    float max = i == preset.Handles.Length - 1 ? .94f : TeachingDiagrams.HandlePosition(preset, Parameters, i + 1).X;
                    point.X = Math.Clamp(point.X, MathF.Min(min, max), MathF.Max(min, max));
                }
            }
            values[4 + i * 2] = point.X;
            values[5 + i * 2] = point.Y;
        }
        return values.AsSpan().SequenceEqual(Parameters) ? this : this with { Parameters = values };
    }

    private Vector2[] NumberLineControls(Vector2 start, Vector2 end)
    {
        var delta = end - start;
        float length = delta.Length();
        if (length < 8) return [start, end];
        var axis = delta / length;
        var normal = new Vector2(-axis.Y, axis.X);
        float zero = NumberParameter(4, 0, 1, .5f), spacing = NumberParameter(5, 8, 200, 24);
        var origin = start + delta * zero;
        var tick = origin + axis * (zero < .66f ? spacing : -spacing);
        return NumberLine?.ShowInterval == true
            ? [start, end, origin + normal * 14, tick + normal * 30,
                Vector2.Lerp(start, end, NumberParameter(6, 0, 1, .22f)) - normal * 18,
                Vector2.Lerp(start, end, NumberParameter(7, 0, 1, .75f)) - normal * 18]
            : [start, end, origin + normal * 14, tick + normal * 30];
    }

    private ShapeDefinition MoveNumberLineControl(int index, Vector2 start, Vector2 end, Vector2 sample)
    {
        float zero = NumberParameter(4, 0, 1, .5f), spacing = NumberParameter(5, 8, 200, 24);
        float lower = NumberParameter(6, 0, 1, .22f), upper = NumberParameter(7, 0, 1, .75f);
        var delta = end - start;
        float length = delta.Length();
        if (index == 0) start = sample;
        else if (index == 1) end = sample;
        else if (length >= 8)
        {
            float fraction = Vector2.Dot(sample - start, delta) / (length * length);
            if (index == 2) zero = Math.Clamp(fraction, 0, 1);
            else if (index == 3) spacing = Math.Clamp(MathF.Abs(fraction - zero) * length, 8, 200);
            else if (index == 4) lower = Math.Clamp(fraction, 0, upper);
            else if (index == 5) upper = Math.Clamp(fraction, lower, 1);
        }
        if (Vector2.DistanceSquared(start, end) < 64) return this;
        return this with { Parameters = [start.X, start.Y, end.X, end.Y, zero, spacing, lower, upper] };
    }

    private List<InkStroke> GenerateNumberLine(StrokeAttributes attributes)
    {
        var result = new List<InkStroke>();
        var options = NumberLine.GetValueOrDefault();
        ShapeGenerator.AddNumberLine(result, attributes, Point(0), Point(2), NumberParameter(4, 0, 1, .5f),
            NumberParameter(5, 8, 200, 24), options.Reversed,
            options.ShowInterval ? (NumberParameter(6, 0, 1, .22f), NumberParameter(7, 0, 1, .75f), options.StartClosed, options.EndClosed) : null);
        return result;
    }

    private Vector2[] AppendTeachingGuides(List<InkStroke> strokes, StrokeAttributes attributes)
    {
        var enabled = Guides & AvailableGuides;
        if (enabled == TeachingGuides.None) return null;
        var start = Point(0); var end = Point(2);
        var delta = end - start;
        float x = MathF.Abs(delta.X), y = MathF.Abs(delta.Y);
        float span = Math.Clamp(MathF.Max(x, y) * 1.15f, 5, 3000);
        var guide = attributes.Clone();
        guide.BaseWidth = Math.Clamp(attributes.BaseWidth * .7f, 1, 5);
        guide.Color = guide.Color.WithAlpha((byte)Math.Min((int)guide.Color.A, 160));
        if ((enabled & (TeachingGuides.Axis | TeachingGuides.Directrix | TeachingGuides.LatusRectum)) != 0)
        {
            var center = start;
            var axis = Vector2.UnitX;
            float focus, directrix, halfChord;
            bool pair = true;
            switch (Kind)
            {
                case ShapeKind.ParabolaUpWithFoci:
                case ShapeKind.ParabolaWithFoci:
                    bool vertical = Kind == ShapeKind.ParabolaUpWithFoci;
                    axis = vertical ? Vector2.UnitY * MathF.Sign(delta.Y) : Vector2.UnitX * MathF.Sign(delta.X);
                    focus = vertical ? x * x / (4 * y) : y * y / (4 * x);
                    directrix = -focus;
                    halfChord = 2 * focus;
                    pair = false;
                    break;
                case ShapeKind.HyperbolaWithFoci:
                case ShapeKind.HyperbolaWithFociAndAsymptotes:
                    if (Construction != ShapeConstruction.Hyperbola || x < .01f || y < .01f) return null;
                    float slope = y / x;
                    var toward = Point(4) - start;
                    bool horizontal = MathF.Abs(toward.Y) < slope * MathF.Abs(toward.X);
                    axis = horizontal ? Vector2.UnitX : Vector2.UnitY;
                    float a2 = horizontal ? toward.X * toward.X - toward.Y * toward.Y / (slope * slope)
                        : toward.Y * toward.Y - toward.X * toward.X * slope * slope;
                    float factor = horizontal ? slope : 1 / slope;
                    float b2 = a2 * factor * factor;
                    focus = MathF.Sqrt(a2 + b2);
                    directrix = a2 / focus;
                    halfChord = b2 / MathF.Sqrt(a2);
                    break;
                default:
                    if (Kind == ShapeKind.EllipseWithFoci) { center = (start + end) / 2; x /= 2; y /= 2; }
                    axis = x >= y ? Vector2.UnitX : Vector2.UnitY;
                    float major = MathF.Max(x, y), minor = MathF.Min(x, y);
                    focus = MathF.Sqrt(major * major - minor * minor);
                    directrix = major * major / focus;
                    halfChord = minor * minor / major;
                    break;
            }
            var normal = new Vector2(-axis.Y, axis.X);
            if (enabled.HasFlag(TeachingGuides.Axis)) Dashed(center - axis * span, center + axis * span);
            if (enabled.HasFlag(TeachingGuides.Directrix) && float.IsFinite(directrix) && MathF.Abs(directrix) > .1f && MathF.Abs(directrix) <= span * 6)
            {
                Cross(center + axis * directrix, normal, span, dashed: true);
                if (pair) Cross(center - axis * directrix, normal, span, dashed: true);
            }
            if (enabled.HasFlag(TeachingGuides.LatusRectum) && float.IsFinite(focus) && focus > .1f && focus <= span * 6 &&
                float.IsFinite(halfChord) && halfChord is > .1f and <= 3000)
            {
                Cross(center + axis * focus, normal, halfChord, dashed: false);
                if (pair) Cross(center - axis * focus, normal, halfChord, dashed: false);
            }
            return null;
        }

        var mid = (start + end) / 2;
        Vector2 tip, foot;
        Vector2[] section;
        if (Construction == ShapeConstruction.Solid && Kind is ShapeKind.Cube or ShapeKind.Cuboid)
        {
            var depth = Point(4);
            if (Kind == ShapeKind.Cube && depth.LengthSquared() > .001f)
                depth = Vector2.Normalize(depth) * MathF.Max(x, y) * .55f;
            tip = mid + depth; foot = mid;
            var a = new Vector2(start.X, mid.Y); var b = new Vector2(end.X, mid.Y);
            section = [a, b, b + depth, a + depth];
        }
        else
        {
            tip = new(mid.X, start.Y); foot = new(mid.X, end.Y);
            section = Kind switch
            {
                ShapeKind.Cone => [tip, new(start.X, end.Y), new(end.X, end.Y)],
                ShapeKind.Sphere => ShapeGenerator.EllipseStroke(guide, mid, x / 2, y / 2).Points.SkipLast(1).Select(point => point.Position).ToArray(),
                _ => [start, new(end.X, start.Y), end, new(start.X, end.Y)]
            };
        }
        if (enabled.HasFlag(TeachingGuides.Height))
        {
            Dashed(tip, foot);
            var height = tip - foot;
            float length = height.Length();
            if (length > 4)
            {
                var along = height * (Math.Min(length / 5, 10) / length);
                var side = new Vector2(-along.Y, along.X);
                strokes.Add(Stroke(guide, new[] { foot + along, foot + along + side, foot + side }));
            }
        }
        return enabled.HasFlag(TeachingGuides.AxialSection) ? section : null;

        void Cross(Vector2 center, Vector2 normal, float half, bool dashed)
        {
            var a = center - normal * half; var b = center + normal * half;
            if (dashed) Dashed(a, b);
            else strokes.Add(Stroke(guide, new[] { a, b }));
        }
        void Dashed(Vector2 a, Vector2 b)
        {
            float length = Vector2.Distance(a, b);
            if (!float.IsFinite(length) || length < .5f) return;
            int periods = Math.Clamp((int)(length / 13), 1, 128);
            for (int i = 0; i < periods; i++)
                strokes.Add(Stroke(guide, new[] { Vector2.Lerp(a, b, (float)i / periods),
                    Vector2.Lerp(a, b, (i + .55f) / periods) }));
        }
    }
}
