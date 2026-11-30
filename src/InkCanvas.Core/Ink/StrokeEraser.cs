using System.Numerics;
using Clipper2Lib;
using InkCanvas.Core.Shapes;

namespace InkCanvas.Core.Ink;

/// <summary>
/// WPF-style EraseByPoint: cuts only the portion of a centerline touched by the eraser disc,
/// returning the remaining stroke fragments. This is intentionally separate from the existing
/// whole-stroke <see cref="InkDocument.EraseAt"/> operation.
/// </summary>
public static class StrokeEraser
{
    /// <summary>Tests a continuous round sweep without constructing replacement strokes.</summary>
    public static bool HitsSweep(InkStroke stroke, Vector2 start, Vector2 end, float radius)
    {
        if (stroke.Count == 0 || !TryGetSweepInterval(stroke.Bounds.Inflate(radius), start, end, out float enter, out float leave))
            return false;
        var first = Vector2.Lerp(start, end, enter);
        var last = Vector2.Lerp(start, end, leave);
        float reach = radius + stroke.HitRadius;
        var bounds = new Rect(MathF.Min(first.X, last.X), MathF.Min(first.Y, last.Y),
            MathF.Max(first.X, last.X), MathF.Max(first.Y, last.Y)).Inflate(reach);
        var points = stroke.Points;
        if (stroke.ShapeSource?.IsFill == true)
        {
            if (stroke.DistanceTo(first) == 0) return true;
            foreach (var (offset, count) in stroke.FillContours())
            {
                if (HitsContour(offset, count) || HitsEdge(points[offset + count - 1].Position, points[offset].Position)) return true;
            }
            return false;
        }
        return HitsContour(0, points.Count);

        bool HitsContour(int offset, int count)
        {
            if (count == 1) return InkStroke.DistanceToSegment(points[offset].Position, first, last) <= reach;
            for (int index = offset + 1; index < offset + count; index++)
                if (HitsEdge(points[index - 1].Position, points[index].Position)) return true;
            return false;
        }

        bool HitsEdge(Vector2 a, Vector2 b)
        {
            if (!bounds.MayIntersectSegment(a, b)) return false;
            if (InkStroke.DistanceToSegment(a, first, last) <= reach || InkStroke.DistanceToSegment(b, first, last) <= reach
                || InkStroke.DistanceToSegment(first, a, b) <= reach || InkStroke.DistanceToSegment(last, a, b) <= reach) return true;
            // With disjoint endpoints, crossing is the remaining way for the two segments to touch.
            var motion = last - first;
            var edge = b - a;
            float divisor = Cross(motion, edge);
            if (divisor == 0) return false;
            var offset = a - first;
            return Cross(offset, edge) / divisor is >= 0 and <= 1 && Cross(offset, motion) / divisor is >= 0 and <= 1;
        }

        static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;
    }

    private static bool TryGetSweepInterval(Rect bounds, Vector2 start, Vector2 end, out float enter, out float leave)
    {
        enter = 0;
        leave = 1;
        var delta = end - start;
        return ClipAxis(start.X, delta.X, bounds.Left, bounds.Right, ref enter, ref leave)
            && ClipAxis(start.Y, delta.Y, bounds.Top, bounds.Bottom, ref enter, ref leave);
    }

    public static bool EraseDisc(InkStroke stroke, Vector2 center, float radius, out List<InkStroke> remaining)
        => EraseSweep(stroke, center, center, radius, out remaining);

    /// <summary>Erase the continuous capsule covered by a round eraser between two samples.</summary>
    public static bool EraseSweep(InkStroke stroke, Vector2 start, Vector2 end, float radius, out List<InkStroke> remaining)
    {
        remaining = new List<InkStroke>();
        if (stroke is null || stroke.Count == 0 || !float.IsFinite(radius) || radius <= 0) return false;
        var sweep = new Rect(MathF.Min(start.X, end.X), MathF.Min(start.Y, end.Y), MathF.Max(start.X, end.X), MathF.Max(start.Y, end.Y));
        if (!stroke.Bounds.Intersects(sweep.Inflate(radius)))
        {
            remaining.Add(stroke);
            return false;
        }

        if (stroke.ShapeSource?.IsFill == true)
            return EraseFill(stroke, start, end, radius, remaining);
        if (stroke.ShapeSource?.Geometry is { Construction: ShapeConstruction.Connector,
            LineStyle: ShapeLineStyle.Dashed or ShapeLineStyle.Dotted })
            return ErasePatternedConnector(stroke, start, end, radius, remaining);

        var points = stroke.Points;
        if (points.Count == 1)
        {
            if (InkStroke.DistanceToSegment(points[0].Position, start, end) <= radius + points[0].Width * 0.5f)
                return true;
            remaining.Add(stroke);
            return false;
        }

        float cutRadius = radius + stroke.MaxPointHalfWidth;
        var cutBounds = sweep.Inflate(cutRadius);
        var sweepDelta = end - start;
        float length = sweepDelta.Length();
        var axis = length > 0 ? sweepDelta / length : Vector2.UnitX;
        var normal = new Vector2(-axis.Y, axis.X);
        List<List<InkPoint>> fragments = null;
        List<InkPoint> current = null;

        for (int segment = 1; segment < points.Count; segment++)
        {
            InkPoint a = points[segment - 1], b = points[segment];
            var startPoint = a.Position;
            var endPoint = b.Position;
            if (!cutBounds.MayIntersectSegment(startPoint, endPoint)
                || !TryCut(startPoint, endPoint - startPoint, out float enter, out float leave))
            {
                if (current is not null)
                {
                    AppendDistinct(current, a);
                    AppendDistinct(current, b);
                }
                continue;
            }
            if (fragments is null)
            {
                fragments = new();
                current = new();
                for (int i = 0; i < segment - 1; i++) AppendDistinct(current, points[i]);
            }
            if (enter > 0)
            {
                AppendDistinct(current, a);
                AppendDistinct(current, Interpolate(a, b, enter));
            }
            Flush(ref current, fragments);
            if (leave < 1)
            {
                AppendDistinct(current, Interpolate(a, b, leave));
                AppendDistinct(current, b);
            }
        }

        if (fragments is null)
        {
            remaining.Add(stroke);
            return false;
        }
        Flush(ref current, fragments);

        var source = AsContours(stroke.ShapeSource);
        foreach (var fragment in fragments)
        {
            if (fragment.Count == 0) continue;
            var copy = new InkStroke(stroke.Attributes.Clone())
            {
                InkLayerIndex = stroke.InkLayerIndex,
                LayerOrder = stroke.LayerOrder,
                IsRecognizedShape = stroke.IsRecognizedShape,
                ShapeSource = source,
            };
            copy.RestoreOwnedPoints(fragment);
            copy.Complete();
            if (stroke.ShapeSource is not null) copy.ObjectFrame = stroke.ObjectFrame;
            remaining.Add(copy);
        }
        return true;

        bool TryCut(Vector2 origin, Vector2 delta, out float enter, out float leave)
        {
            var offset = origin - start;
            float low = float.PositiveInfinity, high = float.NegativeInfinity;
            if (length > 0)
            {
                float stripStart = 0, stripEnd = 1;
                if (ClipAxis(Vector2.Dot(offset, axis), Vector2.Dot(delta, axis), 0, length, ref stripStart, ref stripEnd)
                    && ClipAxis(Vector2.Dot(offset, normal), Vector2.Dot(delta, normal), -cutRadius, cutRadius, ref stripStart, ref stripEnd))
                { low = stripStart; high = stripEnd; }
                IncludeDisc(origin - end);
            }
            IncludeDisc(offset);
            enter = low; leave = high;
            return low < high;

            void IncludeDisc(Vector2 centerOffset)
            {
                float quadratic = delta.LengthSquared();
                float constant = centerOffset.LengthSquared() - cutRadius * cutRadius;
                if (quadratic <= 1e-8f)
                {
                    if (constant <= 0) { low = 0; high = 1; }
                    return;
                }
                float linear = Vector2.Dot(centerOffset, delta);
                float discriminant = linear * linear - quadratic * constant;
                if (discriminant <= 0) return;
                float root = MathF.Sqrt(discriminant);
                float first = MathF.Max(0, (-linear - root) / quadratic);
                float last = MathF.Min(1, (-linear + root) / quadratic);
                if (first >= last) return;
                low = MathF.Min(low, first);
                high = MathF.Max(high, last);
            }
        }
    }

    private static bool ClipAxis(float origin, float delta, float minimum, float maximum, ref float enter, ref float leave)
    {
        if (MathF.Abs(delta) < 1e-6f) return origin >= minimum && origin <= maximum;
        float first = (minimum - origin) / delta, last = (maximum - origin) / delta;
        enter = MathF.Max(enter, MathF.Min(first, last));
        leave = MathF.Min(leave, MathF.Max(first, last));
        return enter <= leave;
    }

    /// <summary>Distance from the cursor to the ink footprint used by point erasing.</summary>
    public static float Clearance(InkStroke stroke, Vector2 center) => MathF.Max(0,
        stroke.DistanceTo(center) - (stroke.ShapeSource?.IsFill == true ? 0 : stroke.MaxPointHalfWidth));

    /// <summary>Returns the ink clearance up to the distance relevant to the current eraser query.</summary>
    public static float Clearance(InkStroke stroke, Vector2 center, float limit)
    {
        if (stroke.ShapeSource?.IsFill == true) return MathF.Min(limit, stroke.DistanceTo(center));
        float halfWidth = stroke.MaxPointHalfWidth;
        return Math.Clamp(stroke.DistanceToCenterline(center, limit + halfWidth, halfWidth) - halfWidth, 0, limit);
    }

    private static ShapeSource AsContours(ShapeSource source) => source?.Geometry is { IsEditable: true } geometry
        ? ShapeSource.FromGeometry(source.GroupId, geometry.AsContours()) : source;

    private static bool EraseFill(InkStroke stroke, Vector2 start, Vector2 end, float radius, List<InkStroke> remaining)
    {
        if (start != end || stroke.DistanceTo(start) < radius)
        {
            const double scale = 1024;
            var subject = FilledInkGeometry.ToPaths(stroke, scale);
            int segments = (int)Math.Clamp(Math.Ceiling(Math.PI * Math.Sqrt(radius / 0.25)), 32, 512);
            var capsule = new Path64(segments + 2);
            var delta = end - start;
            double direction = Math.Atan2(delta.Y, delta.X);
            if (start == end) AddArc(start, 0, Math.Tau, segments - 1, segments);
            else
            {
                AddArc(end, direction - Math.PI / 2, Math.PI, segments / 2, segments / 2);
                AddArc(start, direction + Math.PI / 2, Math.PI, segments / 2, segments / 2);
            }
            var clipped = Clipper.Difference(subject, new Paths64 { capsule }, FillRule.NonZero);
            if (Math.Abs(Clipper.Area(subject)) - Math.Abs(Clipper.Area(clipped)) > 1)
            {
                if (clipped.Count > 0)
                {
                    var fragment = FilledInkGeometry.FromPaths(stroke, clipped, scale);
                    fragment.ObjectFrame = stroke.ObjectFrame;
                    remaining.Add(fragment);
                }
                return true;
            }

            void AddArc(Vector2 center, double angle, double sweep, int last, int steps)
            {
                for (int i = 0; i <= last; i++)
                {
                    var (sin, cos) = Math.SinCos(angle + sweep * i / steps);
                    capsule.Add(new Point64((center.X + radius * cos) * scale, (center.Y + radius * sin) * scale));
                }
            }
        }
        remaining.Add(stroke);
        return false;
    }

    private static bool ErasePatternedConnector(InkStroke stroke, Vector2 start, Vector2 end, float radius, List<InkStroke> remaining)
    {
        bool touched = false;
        var source = AsContours(stroke.ShapeSource);
        foreach (var contour in ShapeDefinition.RenderContours(stroke))
        {
            contour.InkLayerIndex = stroke.InkLayerIndex;
            contour.LayerOrder = stroke.LayerOrder;
            contour.ShapeSource = source;
            contour.ObjectFrame = stroke.ObjectFrame;
            touched |= EraseSweep(contour, start, end, radius, out var fragments);
            remaining.AddRange(fragments);
        }
        if (!touched)
        {
            remaining.Clear();
            remaining.Add(stroke);
        }
        return touched;
    }

    private static InkPoint Interpolate(in InkPoint a, in InkPoint b, float t) => new(
        a.X + (b.X - a.X) * t,
        a.Y + (b.Y - a.Y) * t,
        a.Pressure + (b.Pressure - a.Pressure) * t,
        a.Width + (b.Width - a.Width) * t,
        a.TimeMs + (b.TimeMs - a.TimeMs) * t,
        a.HasPressure || b.HasPressure,
        a.TiltX + (b.TiltX - a.TiltX) * t,
        a.TiltY + (b.TiltY - a.TiltY) * t);

    private static void AppendDistinct(List<InkPoint> points, InkPoint point)
    {
        if (points.Count == 0 || Vector2.DistanceSquared(points[^1].Position, point.Position) > 1e-4f)
            points.Add(point);
    }

    private static void Flush(ref List<InkPoint> current, List<List<InkPoint>> fragments)
    {
        if (current.Count > 0)
        {
            fragments.Add(current);
            // Transfer ownership: clearing this same list also emptied the saved fragment.
            current = new List<InkPoint>();
        }
    }
}
