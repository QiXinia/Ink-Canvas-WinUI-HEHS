using Clipper2Lib;

namespace InkCanvas.AnalyticGeometry.Construction;

internal sealed partial class GeometryEvaluator
{
    private GeometryValue IntersectPath(GeometryValue first, GeometryValue second)
    {
        if (first.Kind == GeometryKind.Polygon && second.Kind == GeometryKind.Polygon)
            return PolygonOperation(first, second, ClipType.Intersection);
        if (first.Kind == GeometryKind.Polygon) (first, second) = (second, first);
        if (second.Kind != GeometryKind.Polygon) return Intersect(first, second);
        if (first.Kind == GeometryKind.Plane)
        {
            var polygonPlane = new GeometryValue
            {
                Kind = GeometryKind.Plane, Origin = second.Points[0], Normal = PolygonNormal(second),
            };
            if (first.Normal.Cross(polygonPlane.Normal).Length < 1e-10) return Collection([]);
            first = Intersect(first, polygonPlane);
        }
        if (!IsLinear(first)) throw new FormatException("请选择直线、射线、线段或平面与多边形。");
        return CombineOutputs(ClipLineToPolygon(first, second));
    }

    private List<GeometryValue> ClipLineToPolygon(GeometryValue line, GeometryValue polygon)
    {
        var normal = PolygonNormal(polygon);
        var direction = line.Direction.Unit();
        if (Math.Abs(direction.Dot(normal)) > 1e-9 || Math.Abs((line.Origin - polygon.Points[0]).Dot(normal)) > 1e-8)
            return [];
        var intervals = new List<(double Start, double End)>();
        double lineStart = line.Kind == GeometryKind.Line ? double.NegativeInfinity : 0;
        double lineEnd = line.Kind == GeometryKind.Segment ? line.Direction.Length : double.PositiveInfinity;

        // The polygon's existing triangulation also covers concave polygons.
        foreach (var face in polygon.Faces)
        {
            Sample();
            var vertices = new[] { face.A, face.B, face.C };
            var faceNormal = (face.B - face.A).Cross(face.C - face.A);
            if (faceNormal.Length < 1e-10) continue;
            var orientedNormal = faceNormal.Dot(normal) > 0 ? normal : normal * -1;
            double start = lineStart, end = lineEnd;
            for (int index = 0; index < vertices.Length; index++)
            {
                var vertex = vertices[index];
                var edge = vertices[(index + 1) % vertices.Length] - vertex;
                var inward = orientedNormal.Cross(edge).Unit();
                double offset = (line.Origin - vertex).Dot(inward);
                double slope = direction.Dot(inward);
                if (Math.Abs(slope) < 1e-12)
                {
                    if (offset >= -1e-9) continue;
                    end = double.NegativeInfinity;
                    break;
                }
                double crossing = -offset / slope;
                if (slope > 0) start = Math.Max(start, crossing);
                else end = Math.Min(end, crossing);
            }
            if (end - start > 1e-9) intervals.Add((start, end));
        }

        var segments = new List<GeometryValue>();
        if (intervals.Count == 0) return segments;
        intervals.Sort((first, second) => first.Start.CompareTo(second.Start));
        var current = intervals[0];
        foreach (var next in intervals.Skip(1))
        {
            if (next.Start <= current.End + 1e-9)
            {
                current.End = Math.Max(current.End, next.End);
                continue;
            }
            segments.Add(CreateSegment(current));
            current = next;
        }
        segments.Add(CreateSegment(current));
        return segments;

        GeometryValue CreateSegment((double Start, double End) interval)
            => Line(line.Origin + direction * interval.Start, direction * (interval.End - interval.Start), GeometryKind.Segment);
    }

    private GeometryValue PolygonOperation(GeometryValue first, GeometryValue second, ClipType operation)
    {
        if (first.Kind != GeometryKind.Polygon || second.Kind != GeometryKind.Polygon)
            throw new FormatException("请选择两个多边形。");
        var origin = first.Points[0];
        var normal = PolygonNormal(first);
        var (u, v) = CircleBasis(normal);
        if (second.Points.Any(point => Math.Abs((point - origin).Dot(normal)) > 1e-8))
            throw new FormatException("两个多边形必须共面。");

        var a = Project(first);
        var b = Project(second);
        double extent = a.Concat(b).Max(point => Math.Max(Math.Abs(point.X), Math.Abs(point.Y)));
        double scale = Math.Min(1e8, 1e14 / extent);
        var paths = Clipper.BooleanOp(operation, [ToPath(a)], [ToPath(b)], FillRule.EvenOdd);
        token.ThrowIfCancellationRequested();
        if (paths.Any(path => !Clipper.IsPositive(path)) || operation == ClipType.Union && paths.Count != 1)
            throw new FormatException("此多边形运算要求结果无内孔，并集要求结果连成一块。");
        return CombineOutputs(paths.Select(path => Polygon(path.Select(point => origin
            + u * (point.X / scale) + v * (point.Y / scale)).ToArray())).ToList());

        (double X, double Y)[] Project(GeometryValue polygon) => polygon.Points.Select(point =>
        {
            var offset = point - origin;
            return (offset.Dot(u), offset.Dot(v));
        }).ToArray();

        Path64 ToPath((double X, double Y)[] points)
            => new(points.Select(point => new Point64(point.X * scale, point.Y * scale)));
    }

    private static GeoVector PolygonNormal(GeometryValue polygon)
        => polygon.Faces.Select(face => (face.B - face.A).Cross(face.C - face.A))
            .First(normal => normal.Length > 1e-10).Unit();

    private static GeometryValue CombineOutputs(IReadOnlyList<GeometryValue> outputs)
        => outputs.Count == 1 ? outputs[0]
            : Collection(outputs) with { Faces = outputs.SelectMany(output => output.Faces).ToArray() };

    private static GeometryValue PolygonOperationOutput(GeometryValue result, int kind, int index)
    {
        if (index < 1) throw new FormatException("多边形输出序号超出范围。");
        if (kind == 0) return ConstructionOutput(result, index);
        IReadOnlyList<GeometryValue> polygons = result.Kind == GeometryKind.List ? result.Items : [result];
        foreach (var polygon in polygons)
        {
            if (index > polygon.Points.Count)
            {
                index -= polygon.Points.Count;
                continue;
            }
            var point = polygon.Points[index - 1];
            if (kind == 1) return GeometryValue.Point(point);
            if (kind == 2)
                return Line(point, polygon.Points[index % polygon.Points.Count] - point, GeometryKind.Segment);
        }
        throw new FormatException("多边形输出序号超出范围。");
    }
}
