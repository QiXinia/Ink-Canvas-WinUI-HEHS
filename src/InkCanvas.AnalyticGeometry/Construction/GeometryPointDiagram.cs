namespace InkCanvas.AnalyticGeometry.Construction;

internal sealed partial class GeometryEvaluator
{
    private readonly record struct DiagramTriangle(int A, int B, int C)
    {
        public IEnumerable<(int From, int To)> Edges()
        {
            yield return (A, B);
            yield return (B, C);
            yield return (C, A);
        }
    }

    private IReadOnlyList<GeoVector[]> PointDiagram(GeoVector[] points, bool voronoi)
    {
        if (points.Length > 2048) throw new FormatException("三角剖分和 Voronoi 图最多支持 2048 个点。");
        var ordered = points.OrderBy(point => point.X).ThenBy(point => point.Y).ToArray();
        double xmin = ordered[0].X, xmax = ordered[^1].X;
        double ymin = ordered.Min(point => point.Y), ymax = ordered.Max(point => point.Y);
        double scale = Math.Max(xmax - xmin, ymax - ymin);
        if (!double.IsFinite(scale) || scale == 0) throw new FormatException("点坐标超出三角剖分范围。");
        var offset = new GeoVector(xmin + (xmax - xmin) / 2, ymin + (ymax - ymin) / 2, points[0].Z);
        var vertices = new GeoVector[ordered.Length + 3];
        for (int index = 0; index < ordered.Length; index++)
            vertices[index] = new((ordered[index].X - offset.X) / scale, (ordered[index].Y - offset.Y) / scale);
        var paths = new List<GeoVector[]>();
        var sites = vertices[..ordered.Length];
        if (ConvexHull(sites).Length == 3)
        {
            for (int index = 1; index < ordered.Length; index++)
            {
                var first = ordered[index - 1];
                var second = ordered[index];
                if (!voronoi) paths.Add([first, second]);
                else
                {
                    var middle = first + (second - first) / 2;
                    var direction = new GeoVector(first.Y - second.Y, second.X - first.X).Unit();
                    AddClipped(middle, direction, double.NegativeInfinity, double.PositiveInfinity);
                }
            }
            return paths;
        }

        // The artificial vertices must be outside the circumcircles of the actual mesh.
        // Very thin triangles may need a larger starting triangle.
        int expected = 2 * ordered.Length - 1 - ConvexHull(sites, includeCollinear: true).Length;
        List<DiagramTriangle> triangles = null;
        foreach (double extent in new[] { 32d, 32768d, 1e8, 1e12 })
        {
            vertices[^3] = new(-extent, -extent);
            vertices[^2] = new(extent, -extent);
            vertices[^1] = new(0, extent);
            triangles = BuildDelaunay(vertices, ordered.Length);
            if (triangles.Count == expected) break;
        }
        if (triangles.Count != expected)
            throw new FormatException("点集过于接近退化构造，无法稳定计算三角剖分。");

        var adjacent = new Dictionary<(int, int), (int Triangle, int From, int To)>();
        var centers = voronoi ? triangles.Select(Circumcenter).ToArray() : [];
        for (int index = 0; index < triangles.Count; index++)
        foreach (var (from, to) in triangles[index].Edges())
        {
            token.ThrowIfCancellationRequested();
            var key = EdgeKey(from, to);
            if (adjacent.Remove(key, out var other))
            {
                if (voronoi) AddClipped(centers[other.Triangle], centers[index] - centers[other.Triangle], 0, 1);
                else paths.Add([ordered[key.Item1], ordered[key.Item2]]);
            }
            else adjacent.Add(key, (index, from, to));
        }
        foreach (var (index, from, to) in adjacent.Values)
        {
            if (!voronoi) paths.Add([ordered[from], ordered[to]]);
            else
            {
                var edge = vertices[to] - vertices[from];
                var outward = new GeoVector(edge.Y, -edge.X).Unit();
                AddClipped(centers[index], outward, 0, double.PositiveInfinity);
            }
        }
        return paths;

        GeoVector Circumcenter(DiagramTriangle triangle)
        {
            var origin = vertices[triangle.A];
            var u = vertices[triangle.B] - origin;
            var v = vertices[triangle.C] - origin;
            double determinant = 2 * u.Cross(v).Z;
            double uu = u.Dot(u), vv = v.Dot(v);
            return offset + (origin + new GeoVector((v.Y * uu - u.Y * vv) / determinant,
                (u.X * vv - v.X * uu) / determinant)) * scale;
        }

        void AddClipped(GeoVector origin, GeoVector direction, double start, double end)
        {
            if (!origin.Finite || !direction.Finite || direction.Length < 1e-12) return;
            if (!ClipAxis(origin.X, direction.X, view.XMin, view.XMax, ref start, ref end)
                || !ClipAxis(origin.Y, direction.Y, view.YMin, view.YMax, ref start, ref end) || end <= start) return;
            paths.Add([origin + direction * start, origin + direction * end]);
        }
    }

    private List<DiagramTriangle> BuildDelaunay(GeoVector[] vertices, int size)
    {
        var triangles = new List<DiagramTriangle> { new(size, size + 1, size + 2) };
        var boundary = new Dictionary<(int, int), (int From, int To)>();
        for (int index = 0; index < size; index++)
        {
            token.ThrowIfCancellationRequested();
            boundary.Clear();
            int kept = 0;
            for (int position = 0; position < triangles.Count; position++)
            {
                var triangle = triangles[position];
                var a = vertices[triangle.A] - vertices[index];
                var b = vertices[triangle.B] - vertices[index];
                var c = vertices[triangle.C] - vertices[index];
                double determinant = a.Dot(a) * b.Cross(c).Z + b.Dot(b) * c.Cross(a).Z + c.Dot(c) * a.Cross(b).Z;
                if (determinant <= 0)
                {
                    triangles[kept++] = triangle;
                    continue;
                }
                foreach (var (from, to) in triangle.Edges())
                {
                    var key = EdgeKey(from, to);
                    if (!boundary.Remove(key)) boundary.Add(key, (from, to));
                }
            }
            triangles.RemoveRange(kept, triangles.Count - kept);
            foreach (var (from, to) in boundary.Values)
                if ((vertices[to] - vertices[from]).Cross(vertices[index] - vertices[from]).Z > 0)
                    triangles.Add(new(from, to, index));
        }
        triangles.RemoveAll(triangle => triangle.A >= size || triangle.B >= size || triangle.C >= size);
        return triangles;
    }

    private static (int, int) EdgeKey(int a, int b) => a < b ? (a, b) : (b, a);

    private static bool ClipAxis(double origin, double direction, double minimum, double maximum, ref double start, ref double end)
    {
        if (direction == 0) return origin >= minimum && origin <= maximum;
        double first = (minimum - origin) / direction, last = (maximum - origin) / direction;
        start = Math.Max(start, Math.Min(first, last));
        end = Math.Min(end, Math.Max(first, last));
        return end >= start;
    }
}
