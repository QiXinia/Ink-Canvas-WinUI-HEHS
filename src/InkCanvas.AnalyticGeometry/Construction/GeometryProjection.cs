using System.Numerics;

namespace InkCanvas.AnalyticGeometry.Construction;

/// <summary>One projection shared by the native view, vector exports and canvas insertion.</summary>
public sealed class GeometryProjection(ConstructionSnapshot view, double width, double height, int stereoEye = 0)
{
    private readonly double _scale = Math.Min(width / (view.XMax - view.XMin), height / (view.YMax - view.YMin));
    private readonly double _sinYaw = Math.Sin(view.Yaw), _cosYaw = Math.Cos(view.Yaw);
    private readonly double _sinPitch = Math.Sin(view.Pitch), _cosPitch = Math.Cos(view.Pitch);
    public double Scale => _scale;
    public bool IsSpatial => view.ThreeDimensional;
    public Vector2 Project(GeoVector point)
    {
        double x = point.X, y = point.Y;
        if (view.ThreeDimensional)
        {
            double horizontal = point.X * _cosYaw - point.Y * _sinYaw;
            double depth = point.X * _sinYaw + point.Y * _cosYaw;
            x = horizontal;
            y = point.Z * _cosPitch - depth * _sinPitch;
            if (view.Oblique) { x = point.X + point.Y * .3535533906; y = point.Z + point.Y * .3535533906; }
            if (view.Perspective)
            {
                double distance = (view.XMax - view.XMin) * 2;
                double scale = distance / Math.Max(distance * .15, distance - Depth(point));
                // Parallel cameras with a shared convergence plane at zero depth.
                double eye = stereoEye * (view.XMax - view.XMin) * .045;
                x = x * scale + eye * (1 - scale);
                y *= scale;
            }
        }
        return new((float)(width / 2 + (x - (view.XMin + view.XMax) / 2) * _scale),
            (float)(height / 2 - (y - (view.YMin + view.YMax) / 2) * _scale));
    }

    public double Depth(GeoVector point) => view.Oblique ? -point.Y : point.Z * _sinPitch
        + (point.X * _sinYaw + point.Y * _cosYaw) * _cosPitch;

    public GeoVector Unproject(Vector2 point, double z = 0)
    {
        double x = (view.XMin + view.XMax) / 2 + (point.X - width / 2) / _scale;
        double y = (view.YMin + view.YMax) / 2 - (point.Y - height / 2) / _scale;
        if (!view.ThreeDimensional) return new(x, y, z);
        if (TryUnprojectOnPlane(point, new(0, 0, z), new(0, 0, 1), out var position)) return position with { Z = z };
        throw new InvalidOperationException("当前视角平行于绘图平面，请旋转视图后操作。");
    }

    public bool TryUnprojectOnPlane(Vector2 pixel, GeoVector origin, GeoVector normal, out GeoVector position)
    {
        var ray = PointerRay(pixel);
        return IntersectPlane(ray.Origin, ray.Direction, origin, normal, out position) && InFrontOfNearPlane(position);
    }

    /// <summary>Return the frontmost position on a mesh under the pointer.</summary>
    public bool TryPickFace(Vector2 pixel, IReadOnlyList<GeoTriangle> faces, out GeoVector position)
    {
        var ray = PointerRay(pixel);
        double best = double.NegativeInfinity;
        position = default;
        foreach (var face in faces)
        {
            var u = face.B - face.A;
            var v = face.C - face.A;
            var normal = u.Cross(v);
            if (!IntersectPlane(ray.Origin, ray.Direction, face.A, normal, out var hit) || !InFrontOfNearPlane(hit)) continue;
            double depth = Depth(hit);
            if (depth <= best) continue;
            var delta = hit - face.A;
            double area = normal.Dot(normal);
            double s = delta.Cross(v).Dot(normal) / area;
            double t = u.Cross(delta).Dot(normal) / area;
            if (s < -1e-8 || t < -1e-8 || s + t > 1 + 1e-8) continue;
            position = hit;
            best = depth;
        }
        return double.IsFinite(best);
    }

    private bool InFrontOfNearPlane(GeoVector point)
        => !view.ThreeDimensional || !view.Perspective || view.Oblique || Depth(point) <= (view.XMax - view.XMin) * 1.7;

    public bool TryPickPath(Vector2 pixel, GeometryValue value, out GeoVector position)
    {
        position = default;
        float best = float.PositiveInfinity;
        foreach (var path in WorldPaths(value))
        for (int i = 1; i < path.Length; i++)
        {
            var from = path[i - 1];
            var to = path[i];
            if (!ClipAtNearPlane(ref from, ref to)) continue;
            var first = Project(from);
            var last = Project(to);
            var delta = last - first;
            float length = delta.LengthSquared();
            if (!float.IsFinite(length) || length < 1e-8f) continue;
            float fraction = Math.Clamp(Vector2.Dot(pixel - first, delta) / length, 0, 1);
            float distance = Vector2.DistanceSquared(pixel, first + delta * fraction);
            if (distance >= best) continue;
            double t = fraction;
            if (view.ThreeDimensional && view.Perspective && !view.Oblique)
            {
                double camera = (view.XMax - view.XMin) * 2;
                double a = Math.Max(camera * .15, camera - Depth(from));
                double b = Math.Max(camera * .15, camera - Depth(to));
                t = t * a / ((1 - t) * b + t * a);
            }
            position = from + (to - from) * t;
            best = distance;
        }
        return float.IsFinite(best) && position.Finite;
    }

    private (GeoVector Origin, GeoVector Direction) PointerRay(Vector2 pixel)
    {
        double x = (view.XMin + view.XMax) / 2 + (pixel.X - width / 2) / _scale;
        double y = (view.YMin + view.YMax) / 2 - (pixel.Y - height / 2) / _scale;
        if (!view.ThreeDimensional) return (new(x, y), new(0, 0, 1));
        if (view.Oblique) return (new(x, 0, y), new(.3535533906, -1, .3535533906));
        var horizontal = new GeoVector(_cosYaw, -_sinYaw);
        var vertical = new GeoVector(-_sinYaw * _sinPitch, -_cosYaw * _sinPitch, _cosPitch);
        var normal = new GeoVector(_sinYaw * _cosPitch, _cosYaw * _cosPitch, _sinPitch);
        var origin = horizontal * x + vertical * y;
        if (!view.Perspective) return (origin, normal);
        double span = view.XMax - view.XMin;
        return (origin, normal + (horizontal * (stereoEye * span * .045) - origin) / (span * 2));
    }

    private static bool IntersectPlane(GeoVector start, GeoVector direction, GeoVector origin, GeoVector normal, out GeoVector result)
    {
        double divisor = direction.Dot(normal);
        result = default;
        if (Math.Abs(divisor) <= 1e-10 * direction.Length * normal.Length) return false;
        result = start + direction * ((origin - start).Dot(normal) / divisor);
        return result.Finite;
    }

    private IEnumerable<GeoVector[]> WorldPaths(GeometryValue value)
    {
        if (value.Kind is not (GeometryKind.Line or GeometryKind.Ray)) return value.Paths;
        double reach = 4 * (Math.Abs(view.XMin) + Math.Abs(view.XMax) + Math.Abs(view.YMin) + Math.Abs(view.YMax) + value.Origin.Length);
        var direction = value.Direction.Unit() * reach;
        return [[value.Kind == GeometryKind.Line ? value.Origin - direction : value.Origin, value.Origin + direction]];
    }

    private bool ClipAtNearPlane(ref GeoVector from, ref GeoVector to)
    {
        if (!view.ThreeDimensional || !view.Perspective || view.Oblique) return true;
        double near = (view.XMax - view.XMin) * 1.7;
        double first = Depth(from), last = Depth(to);
        if (first > near && last > near) return false;
        if (first > near) from += (to - from) * ((near - first) / (last - first));
        else if (last > near) to = from + (to - from) * ((near - first) / (last - first));
        return true;
    }

    public IEnumerable<Vector2[]> Paths(GeometryValue value)
    {
        if (value.Kind == GeometryKind.List)
        {
            foreach (var item in value.Items)
            foreach (var path in Paths(item))
                yield return path;
            yield break;
        }
        foreach (var path in WorldPaths(value))
        {
            var current = new List<Vector2>();
            for (int i = 1; i < path.Length; i++)
            {
                var from = path[i - 1];
                var to = path[i];
                if (ClipAtNearPlane(ref from, ref to) && ClipSegment(from, to, out var a, out var b))
                {
                    if (current.Count > 0 && Vector2.DistanceSquared(current[^1], a) > .01f)
                    {
                        if (current.Count > 1) yield return current.ToArray();
                        current.Clear();
                    }
                    if (current.Count == 0) current.Add(a);
                    current.Add(b);
                }
                else if (current.Count > 0)
                {
                    if (current.Count > 1) yield return current.ToArray();
                    current.Clear();
                }
            }
            if (current.Count > 1) yield return current.ToArray();
        }
        if (value.Kind == GeometryKind.Vector && value.Paths.Count > 0 && value.Paths[0].Length >= 2)
        {
            var start = Project(value.Paths[0][0]);
            var tip = Project(value.Paths[0][^1]);
            var direction = tip - start;
            float length = direction.Length();
            if (length > 1 && float.IsFinite(length) && tip.X >= 0 && tip.X <= width && tip.Y >= 0 && tip.Y <= height)
            {
                var back = direction * (Math.Min(12, length * .5f) / length);
                var side = new Vector2(-back.Y, back.X) * .45f;
                yield return [tip - back + side, tip, tip - back - side];
            }
        }
    }

    private bool ClipSegment(GeoVector from, GeoVector to, out Vector2 a, out Vector2 b)
    {
        a = Project(from);
        b = Project(to);
        return Clip(ref a, ref b, (float)width, (float)height);
    }

    private static bool Clip(ref Vector2 a, ref Vector2 b, float width, float height)
    {
        if (!float.IsFinite(a.X + a.Y + b.X + b.Y)) return false;
        var start = a;
        var delta = b - a;
        float low = 0, high = 1;
        bool Edge(float p, float q)
        {
            if (Math.Abs(p) < 1e-8) return q >= 0;
            float t = q / p;
            if (p < 0) low = Math.Max(low, t);
            else high = Math.Min(high, t);
            return low <= high;
        }
        if (!Edge(-delta.X, a.X) || !Edge(delta.X, width - a.X)
            || !Edge(-delta.Y, a.Y) || !Edge(delta.Y, height - a.Y)) return false;
        a = start + delta * low;
        b = start + delta * high;
        return true;
    }
}
