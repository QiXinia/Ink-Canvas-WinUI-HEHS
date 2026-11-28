using System.Numerics;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Shapes;
using InkCanvas.Platform.Windows;

namespace InkCanvas.Ink;

public sealed partial class InkController
{
    private readonly List<InkStroke> _geometryCandidates = [];
    private readonly HashSet<Guid> _geometryGroups = [];
    internal (Vector2 Position, Vector2? Guide)? GeometrySnap { get; private set; }
    internal bool ShowShapeMeasurements => ShapeEditEnabled && PolygonExtension?.MeasurementLabels == true;
    internal ShapeDefinition ShapeMeasurementDefinition => (_shapeEditPreview?[0].ShapeSource ?? SingleSelectedShape)?.Geometry;

    private Vector2 SnapGeometry(Vector2 world, in OverlayPointer input, Vector2? origin = null, Guid? ignored = null)
    {
        var previous = GeometrySnap;
        GeometrySnap = null;
        if (PolygonExtension?.GeometrySnapping != true || input.Shift || _shapeStep != 0) return world;
        var view = ViewTransform;
        float scale = MathF.Sqrt(MathF.Abs(view.GetDeterminant()));
        if (!float.IsFinite(scale) || scale <= 0.0001f) return world;
        float radius = 10 / scale;
        float best = radius * radius;
        var target = world;
        Vector2? guide = null;
        _geometryCandidates.Clear();
        Document.FindCandidates(new Rect(world.X - radius, world.Y - radius, world.X + radius, world.Y + radius),
            ActiveInkLayer, _geometryCandidates);
        _geometryGroups.Clear();
        if (origin is { } start && Vector2.DistanceSquared(world, start) > 4 * radius * radius)
        {
            var screen = Vector2.Transform(world, view);
            var from = Vector2.Transform(start, view);
            if (Matrix3x2.Invert(view, out var inverse))
            {
                if (MathF.Abs(screen.Y - from.Y) < 5)
                    Consider(Vector2.Transform(new Vector2(screen.X, from.Y), inverse), start, 1.6f);
                if (MathF.Abs(screen.X - from.X) < 5)
                    Consider(Vector2.Transform(new Vector2(from.X, screen.Y), inverse), start, 1.6f);
            }
        }
        foreach (var stroke in _geometryCandidates.Take(160))
        {
            if (stroke.ShapeSource is not { } source || source.GroupId == ignored || source.IsFill || stroke.Count == 0) continue;
            if (_geometryGroups.Add(source.GroupId) && source.Geometry is { IsEditable: true } definition)
            {
                var controls = definition.ControlPoints();
                foreach (var control in controls) Consider(control, origin, .75f);
                if (definition.Kind is ShapeKind.Circle or ShapeKind.CircleFromCenter or ShapeKind.DashedCircle
                    or ShapeKind.DashedCircleFromCenter or ShapeKind.Ellipse or ShapeKind.EllipseFromCenter)
                {
                    var center = stroke.Bounds.Center;
                    Consider(center, origin, .75f);
                    if (origin is { } startPoint && definition.Kind is ShapeKind.Circle or ShapeKind.CircleFromCenter)
                    {
                        var direction = startPoint - center;
                        var radial = stroke.Points[0].Position - center;
                        float distance = direction.LengthSquared(), r2 = radial.LengthSquared();
                        if (r2 > 0 && distance > r2)
                        {
                            float part = r2 / distance, side = MathF.Sqrt(part * (1 - part));
                            var foot = center + part * direction;
                            var offset = side * new Vector2(-direction.Y, direction.X);
                            Consider(foot + offset, startPoint);
                            Consider(foot - offset, startPoint);
                        }
                    }
                }
            }
            Consider(stroke.Points[0].Position, origin, .85f);
            Consider(stroke.Points[^1].Position, origin, .85f);
            if (stroke.Count is < 2 or > 40) continue;
            for (int i = 1; i < stroke.Count; i++)
            {
                var a = stroke.Points[i - 1].Position;
                var b = stroke.Points[i].Position;
                var axis = b - a;
                float length = axis.LengthSquared();
                if (length < radius * radius) continue;
                Consider((a + b) / 2, origin);
                if (origin is not { } anchor) continue;
                float t = Vector2.Dot(anchor - a, axis) / length;
                if (t is > 0 and < 1) Consider(a + t * axis, anchor);
            }
        }
        _geometryCandidates.Clear();
        if (best < radius * radius)
        {
            GeometrySnap = (target, guide);
            if (input.Kind == OverlayPointerKind.Pen &&
                (previous is null || Vector2.DistanceSquared(previous.Value.Position, target) > radius * radius * .1f))
                ProvidePenFeedback(input, InkPenFeedback.Align);
        }
        return target;

        void Consider(Vector2 candidate, Vector2? line, float weighting = 1)
        {
            float distance = Vector2.DistanceSquared(world, candidate);
            if (distance > radius * radius || distance * weighting >= best) return;
            best = distance * weighting;
            target = candidate;
            guide = line;
        }
    }
}
