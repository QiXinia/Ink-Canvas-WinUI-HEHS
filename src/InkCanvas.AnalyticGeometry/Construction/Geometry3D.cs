using InkCanvas.AnalyticGeometry.Algebra;
using InkCanvas.Core.Localization;

namespace InkCanvas.AnalyticGeometry.Construction;

internal sealed partial class GeometryEvaluator
{
    private GeometryValue Plane(string[] args, string command)
    {
        if (args.Length is < 1 or > 3 || command != "plane" && args.Length != 2)
            throw new FormatException("平面需要多边形、圆锥曲线、共面直线或定位点。");
        var first = Evaluate(args[0]);
        if (args.Length == 1)
        {
            if (first.Kind == GeometryKind.Polygon)
            {
                var face = first.Faces.FirstOrDefault() ?? throw new FormatException("多边形没有可用的平面。");
                var faceNormal = (face.B - face.A).Cross(face.C - face.A).Unit();
                if (first.Points.Any(point => Math.Abs((point - face.A).Dot(faceNormal)) > 1e-8 * Math.Max(1, (point - face.A).Length)))
                    throw new FormatException("多边形顶点不共面。");
                return PlaneAt(face.A, faceNormal);
            }
            if (first.Kind == GeometryKind.Circle) return PlaneAt(first.Origin, first.Normal.Unit());
            if (first.ConicEquation is not null || first.Kind == GeometryKind.Conic)
                return PlaneAt(first.Origin, new(0, 0, 1));
            throw new FormatException("此对象没有可用的平面。");
        }

        var second = Evaluate(args[1]);
        if (IsLinear(first) && IsLinear(second) && args.Length == 2 && command == "plane")
        {
            var direction = first.Direction.Unit();
            var between = second.Origin - first.Origin;
            var lineNormal = direction.Cross(second.Direction.Unit());
            if (lineNormal.Length <= 1e-8) lineNormal = direction.Cross(between);
            else if (Math.Abs(lineNormal.Unit().Dot(between)) > 1e-8 * Math.Max(1, between.Length))
                throw new FormatException("两条直线异面。");
            return PlaneAt(first.Origin, lineNormal.Unit());
        }
        if (first.Kind != GeometryKind.Point) throw new FormatException("平面需要定位点。");
        var origin = first.Origin;
        GeoVector normal;
        if (command == "perpendicularplane") normal = Direction(second).Unit();
        else if (command == "parallelplane" && second.Kind != GeometryKind.Plane)
            throw new FormatException("平行平面需要一个点和一个平面。");
        else if (args.Length == 3)
        {
            var third = Evaluate(args[2]);
            normal = second.Kind == GeometryKind.Vector && third.Kind == GeometryKind.Vector
                ? second.Direction.Cross(third.Direction).Unit()
                : (Point(second) - origin).Cross(Point(third) - origin).Unit();
        }
        else if (second.Kind == GeometryKind.Plane) normal = second.Normal.Unit();
        else if (second.Kind == GeometryKind.Vector && command == "plane") normal = second.Direction.Unit();
        else normal = (origin - second.Origin).Cross(Direction(second)).Unit();
        return PlaneAt(origin, normal);
    }

    private static GeometryValue PlaneAt(GeoVector origin, GeoVector normal)
    {
        var (u, v) = CircleBasis(normal);
        var corners = new[] { origin - u * 6 - v * 6, origin + u * 6 - v * 6, origin + u * 6 + v * 6, origin - u * 6 + v * 6 };
        var polygon = Polygon(corners);
        return polygon with
        {
            Kind = GeometryKind.Plane,
            Origin = origin,
            Normal = normal,
            Display = $"{normal.X:G5} x + {normal.Y:G5} y + {normal.Z:G5} z = {normal.Dot(origin):G5}"
        };
    }

    private GeometryValue PerpendicularLine(string[] args)
    {
        if (args.Length is < 2 or > 3) throw new FormatException("垂线需要两个参数或一个方向约束。");
        var first = Evaluate(args[0]);
        var second = Evaluate(args[1]);
        if (first.Kind == GeometryKind.Line && second.Kind == GeometryKind.Line && args.Length == 2)
        {
            var intersection = Point(Intersect(first, second));
            return Line(intersection, first.Direction.Cross(second.Direction));
        }

        var origin = Point(first);
        if (second.Kind == GeometryKind.Plane && args.Length == 2) return Line(origin, second.Normal);
        var direction = Direction(second);
        if (args.Length == 3 && args[2] == "space")
        {
            var unit = direction.Unit();
            var offset = origin - second.Origin;
            return Line(origin, unit * offset.Dot(unit) - offset);
        }
        if (args.Length == 3)
        {
            var constraint = Evaluate(args[2]);
            return Line(origin, direction.Cross(constraint.Kind == GeometryKind.Plane ? constraint.Normal : Direction(constraint)));
        }
        return Line(origin, new(-direction.Y, direction.X));
    }

    private static GeoVector Direction(GeometryValue value) => value.Kind is GeometryKind.Line or GeometryKind.Segment
        or GeometryKind.Ray or GeometryKind.Vector ? value.Direction : throw new FormatException("此处需要直线、线段、射线或向量。");

    private GeometryValue Solid(string command, string[] args)
    {
        GeoVector P(int i) => Point(Evaluate(args[i]));
        double D(int i) => N(args[i]);
        if (command is "prism" or "pyramid")
        {
            if (args.Length != 2 && args.Length < 4) throw new FormatException("棱柱、棱锥需要底面和顶点或高度。");
            var polygon = args.Length >= 4 ? Polygon(Points(args[..^1])) : Evaluate(args[0]);
            if (polygon.Kind != GeometryKind.Polygon) throw new FormatException("棱柱、棱锥需要一个底面多边形。");
            var points = polygon.Points.ToArray();
            var face = polygon.Faces.First();
            var normal = (face.B - face.A).Cross(face.C - face.A).Unit();
            var argument = Evaluate(args[^1]);
            var offset = argument.Kind == GeometryKind.Scalar ? normal * argument.Number : Point(argument) - points[0];
            double signedHeight = offset.Dot(normal);
            if (!double.IsFinite(signedHeight) || Math.Abs(signedHeight) < 1e-10)
                throw new FormatException("立体的高度必须非零，顶点不能落在底面上。");
            var bottom = Enumerable.Range(0, points.Length).Reverse().ToArray();
            if (command == "prism")
            {
                var faces = new[] { bottom, Enumerable.Range(points.Length, points.Length).ToArray() }
                    .Concat(Enumerable.Range(0, points.Length).Select(i => new[] { i, (i + 1) % points.Length, (i + 1) % points.Length + points.Length, i + points.Length })).ToArray();
                OrientFaces(faces);
                return Polyhedron(points.Concat(points.Select(p => p + offset)).ToArray(), faces, Area(polygon) * Math.Abs(signedHeight), Loc.T("modules.geometry.coreLabels.prism"));
            }
            var apex = argument.Kind == GeometryKind.Scalar ? points.Aggregate(default(GeoVector), (a, p) => a + p) / points.Length + offset : Point(argument);
            var pyramid = new[] { bottom }.Concat(Enumerable.Range(0, points.Length).Select(i => new[] { i, (i + 1) % points.Length, points.Length })).ToArray();
            OrientFaces(pyramid);
            return Polyhedron(points.Append(apex).ToArray(), pyramid, Area(polygon) * Math.Abs(signedHeight) / 3, Loc.T("modules.geometry.coreLabels.pyramid"));

            void OrientFaces(int[][] faces)
            {
                if (signedHeight < 0)
                    foreach (var faceIndices in faces) Array.Reverse(faceIndices);
            }
        }
        if (command is "sphere" or "cylinder" or "cone")
        {
            if (args.Length is not (2 or 3) || command == "sphere" && args.Length != 2)
                throw new FormatException("需要球心与半径、底面圆与高度，或轴端点与半径。");
            var first = Evaluate(args[0]);
            var second = Evaluate(args[1]);
            if (command == "cone" && args.Length == 3 && second.Kind == GeometryKind.Vector)
                return InfiniteQuadric("infinitecone", args);
            bool fromCircle = command != "sphere" && args.Length == 2;
            if (fromCircle && first.Kind != GeometryKind.Circle) throw new FormatException("请选择圆作为底面。");
            var center = fromCircle ? first.Origin : Point(first);
            GeoVector top = command == "sphere" ? center : fromCircle ? center + first.Normal.Unit() * ScalarNumber(second) : Point(second);
            var radiusValue = command == "sphere" ? second : fromCircle ? null : Evaluate(args[2]);
            double radius = fromCircle ? first.Radius : radiusValue.Kind == GeometryKind.Scalar
                ? radiusValue.Number : (Point(radiusValue) - center).Length;
            if (radius <= 0 || !double.IsFinite(radius)) throw new FormatException("半径必须为正数。");
            if (command == "sphere")
            {
                return ParametricSurface((u, v) => center + new GeoVector(Math.Cos(u) * Math.Sin(v), Math.Sin(u) * Math.Sin(v), -Math.Cos(v)) * radius,
                    0, Math.Tau, 0, Math.PI, 32, 20) with
                {
                    Kind = GeometryKind.Solid,
                    Origin = center,
                    Radius = radius,
                    Number = 4 * Math.PI * radius * radius * radius / 3,
                    ExactSurfaceArea = 4 * Math.PI * radius * radius,
                    Expression = "sphere",
                    Display = Loc.T("modules.geometry.coreLabels.sphere")
                };
            }
            var axis = top - center; double height = axis.Length; var basis = CircleBasis(axis);
            var result = RoundSide(center, axis, radius, command == "cone");
            var faces = result.Faces.ToList();
            for (int i = 0; i < 48; i++)
            {
                var start = basis.U * (radius * Math.Cos(i * Math.Tau / 48)) + basis.V * (radius * Math.Sin(i * Math.Tau / 48));
                var last = basis.U * (radius * Math.Cos((i + 1) * Math.Tau / 48)) + basis.V * (radius * Math.Sin((i + 1) * Math.Tau / 48));
                faces.Add(new(center, center + last, center + start));
                if (command == "cylinder") faces.Add(new(top, top + start, top + last));
            }
            return result with
            {
                Kind = GeometryKind.Solid,
                Faces = faces,
                Origin = center,
                Direction = axis,
                Expression = command,
                Radius = radius,
                Number = Math.PI * radius * radius * height / (command == "cone" ? 3 : 1),
                ExactSurfaceArea = Math.PI * radius * (command == "cone" ? radius + Math.Sqrt(radius * radius + height * height) : 2 * (radius + height)),
                Display = command == "cone" ? Loc.T("modules.geometry.coreLabels.cone") : Loc.T("modules.geometry.coreLabels.cylinder")
            };
        }
        if (command == "cube") return Cube(args);
        var origin = args.Length > 0 ? P(0) : new GeoVector();
        double size = args.Length > 1 ? D(1) : 2;
        if (size <= 0 || !double.IsFinite(size)) throw new FormatException("边长必须为正数。");
        if (command == "tetrahedron")
        {
            var points = new[] { new GeoVector(1, 1, 1), new GeoVector(1, -1, -1), new GeoVector(-1, 1, -1), new GeoVector(-1, -1, 1) }.Select(p => origin + p * (size / Math.Sqrt(8))).ToArray();
            return Polyhedron(points, new[] { new[] { 0, 2, 1 }, new[] { 0, 1, 3 }, new[] { 0, 3, 2 }, new[] { 1, 2, 3 } }, Math.Pow(size, 3) / (6 * Math.Sqrt(2)), Loc.T("modules.geometry.coreLabels.tetrahedron"));
        }
        if (command == "octahedron")
        {
            var p = new[] { new GeoVector(1, 0, 0), new GeoVector(-1, 0, 0), new GeoVector(0, 1, 0), new GeoVector(0, -1, 0), new GeoVector(0, 0, 1), new GeoVector(0, 0, -1) }.Select(v => origin + v * (size / Math.Sqrt(2))).ToArray();
            return Polyhedron(p, new[] { new[] { 0, 2, 4 }, new[] { 2, 1, 4 }, new[] { 1, 3, 4 }, new[] { 3, 0, 4 }, new[] { 2, 0, 5 }, new[] { 1, 2, 5 }, new[] { 3, 1, 5 }, new[] { 0, 3, 5 } }, Math.Sqrt(2) * Math.Pow(size, 3) / 3, Loc.T("modules.geometry.coreLabels.octahedron"));
        }
        double phi = (1 + Math.Sqrt(5)) / 2;
        var ico = new[] {new GeoVector(-1,phi,0),new GeoVector(1,phi,0),new GeoVector(-1,-phi,0),new GeoVector(1,-phi,0),
            new GeoVector(0,-1,phi),new GeoVector(0,1,phi),new GeoVector(0,-1,-phi),new GeoVector(0,1,-phi),new GeoVector(phi,0,-1),new GeoVector(phi,0,1),new GeoVector(-phi,0,-1),new GeoVector(-phi,0,1)};
        var polygons = new List<int[]>();
        for (int a = 0; a < ico.Length; a++) for (int b = a + 1; b < ico.Length; b++) for (int c = b + 1; c < ico.Length; c++)
        {
            if (Math.Abs((ico[a] - ico[b]).Length - 2) > 1e-8 || Math.Abs((ico[a] - ico[c]).Length - 2) > 1e-8 || Math.Abs((ico[b] - ico[c]).Length - 2) > 1e-8) continue;
            polygons.Add((ico[b] - ico[a]).Cross(ico[c] - ico[a]).Dot(ico[a]) > 0 ? new[] { a, b, c } : new[] { a, c, b });
        }
        if (command == "icosahedron") return Polyhedron(ico.Select(p => origin + p * (size / 2)).ToArray(), polygons.ToArray(), 5 * (3 + Math.Sqrt(5)) * Math.Pow(size, 3) / 12, Loc.T("modules.geometry.coreLabels.icosahedron"));
        // The dual of the icosahedron gives a regular dodecahedron with ordered pentagonal faces.
        var centers = polygons.Select(face => (ico[face[0]] + ico[face[1]] + ico[face[2]]) / 3).ToArray();
        var dualFaces = new List<int[]>();
        for (int vertex = 0; vertex < ico.Length; vertex++)
        {
            var normal = ico[vertex].Unit(); var basis = CircleBasis(normal);
            dualFaces.Add(Enumerable.Range(0, polygons.Count).Where(i => polygons[i].Contains(vertex))
                .OrderBy(i => Math.Atan2(centers[i].Dot(basis.V), centers[i].Dot(basis.U))).ToArray());
        }
        double edge = (centers[dualFaces[0][0]] - centers[dualFaces[0][1]]).Length;
        return Polyhedron(centers.Select(p => origin + p * (size / edge)).ToArray(), dualFaces.ToArray(), (15 + 7 * Math.Sqrt(5)) * Math.Pow(size, 3) / 4, Loc.T("modules.geometry.coreLabels.dodecahedron"));
    }

    private GeometryValue RoundSide(GeoVector center, GeoVector axis, double radius, bool cone)
    {
        var basis = CircleBasis(axis);
        return ParametricSurface((u, v) => center + axis * v
            + (basis.U * Math.Cos(u) + basis.V * Math.Sin(u)) * (radius * (cone ? 1 - v : 1)), 0, Math.Tau, 0, 1, 48, 8);
    }

    private GeometryValue InfiniteQuadric(string command, string[] args)
    {
        bool cone = command == "infinitecone";
        if (args.Length is < 2 or > 3 || cone && args.Length != 3)
            throw new FormatException("需要轴或轴上的两个点，以及半径或半顶角。");
        var first = Evaluate(args[0]);
        GeoVector center, axis;
        if (args.Length == 2 && IsLinear(first)) (center, axis) = (first.Origin, first.Direction.Unit());
        else
        {
            if (args.Length != 3) throw new FormatException("需要一条直线作为轴。");
            center = Point(first);
            var second = Evaluate(args[1]);
            axis = (second.Kind == GeometryKind.Point ? second.Origin - center : Direction(second)).Unit();
        }
        double parameter = N(args[^1]);
        if (!(parameter > 0) || cone && parameter >= Math.PI / 2)
            throw new FormatException("半径须为正数，圆锥半顶角须小于 90°。");
        var basis = CircleBasis(axis);
        double span = Math.Max(view.XMax - view.XMin, view.YMax - view.YMin) * 1.4;
        double target = (new GeoVector((view.XMin + view.XMax) / 2, (view.YMin + view.YMax) / 2) - center).Dot(axis);
        double firstEnd = target - span, lastEnd = target + span;
        var cylinder = ParametricSurface((u, t) =>
        {
            double radius = cone ? Math.Abs(t) * Math.Tan(parameter) : parameter;
            return center + axis * t + (basis.U * Math.Cos(u) + basis.V * Math.Sin(u)) * radius;
        }, 0, Math.Tau, firstEnd, lastEnd, 32, 20);
        return cylinder with { Origin = center, Direction = axis, Radius = cone ? 0 : parameter,
            Expression = command, Display = cone ? Loc.T("modules.geometry.coreLabels.infiniteCone") : Loc.T("modules.geometry.coreLabels.infiniteCylinder") };
    }

    private GeometryValue RoundSide(GeoVector center, GeoVector axis, double radius, bool cone)
    {
        var basis = CircleBasis(axis);
        return ParametricSurface((u, v) => center + axis * v
            + (basis.U * Math.Cos(u) + basis.V * Math.Sin(u)) * (radius * (cone ? 1 - v : 1)), 0, Math.Tau, 0, 1, 48, 8);
    }

    private GeometryValue InfiniteQuadric(string command, string[] args)
    {
        bool cone = command == "infinitecone";
        if (args.Length is < 2 or > 3 || cone && args.Length != 3)
            throw new FormatException("需要轴或轴上的两个点，以及半径或半顶角。");
        var first = Evaluate(args[0]);
        GeoVector center, axis;
        if (args.Length == 2 && IsLinear(first)) (center, axis) = (first.Origin, first.Direction.Unit());
        else
        {
            if (args.Length != 3) throw new FormatException("需要一条直线作为轴。");
            center = Point(first);
            var second = Evaluate(args[1]);
            axis = (second.Kind == GeometryKind.Point ? second.Origin - center : Direction(second)).Unit();
        }
        double parameter = N(args[^1]);
        if (!(parameter > 0) || cone && parameter >= Math.PI / 2)
            throw new FormatException("半径须为正数，圆锥半顶角须小于 90°。");
        var basis = CircleBasis(axis);
        double span = Math.Max(view.XMax - view.XMin, view.YMax - view.YMin) * 1.4;
        double target = (new GeoVector((view.XMin + view.XMax) / 2, (view.YMin + view.YMax) / 2) - center).Dot(axis);
        double firstEnd = target - span, lastEnd = target + span;
        var cylinder = ParametricSurface((u, t) =>
        {
            double radius = cone ? Math.Abs(t) * Math.Tan(parameter) : parameter;
            return center + axis * t + (basis.U * Math.Cos(u) + basis.V * Math.Sin(u)) * radius;
        }, 0, Math.Tau, firstEnd, lastEnd, 32, 20);
        return cylinder with { Origin = center, Direction = axis, Radius = cone ? 0 : parameter,
            Expression = command, Display = cone ? "无限圆锥" : "无限圆柱" };
    }

    private GeometryValue Cube(string[] args)
    {
        if (args.Length > 3) throw new FormatException("立方体需要一个正方形、起点和边长，或一条边和方向。");
        var first = args.Length > 0 ? Evaluate(args[0]) : GeometryValue.Point(default);
        if (args.Length == 1 && first.Kind == GeometryKind.Polygon)
        {
            var corners = first.Points;
            if (corners.Count != 4 || (corners[0] + corners[2] - corners[1] - corners[3]).Length > 1e-8)
                throw new FormatException("立方体底面需要正方形。");
            return CubeFromEdges(corners[0], corners[1] - corners[0], corners[2] - corners[1]);
        }
        var origin = Point(first);
        var second = args.Length > 1 ? Evaluate(args[1]) : GeometryValue.Scalar(2);
        if (second.Kind == GeometryKind.Scalar && args.Length <= 2)
        {
            double size = second.Number;
            if (size <= 0 || !double.IsFinite(size)) throw new FormatException("边长必须为正数。");
            return CubeFromEdges(origin, new(size, 0, 0), new(0, size, 0));
        }
        var end = Point(second);
        var edge = end - origin;
        if (edge.Length < 1e-10) throw new FormatException("立方体的两个顶点必须不同。");
        if (args.Length == 2) return CubeFromEdges(origin, edge, CircleBasis(edge).U * edge.Length);

        var orientation = Evaluate(args[2]);
        if (orientation.Kind == GeometryKind.Point) return CubeFromEdges(origin, edge, orientation.Origin - end);
        var normal = orientation.Kind switch
        {
            GeometryKind.Plane => orientation.Normal,
            GeometryKind.Polygon => (orientation.Points[1] - orientation.Points[0]).Cross(orientation.Points[2] - orientation.Points[0]),
            _ => Direction(orientation),
        };
        var unitNormal = normal.Unit();
        if (Math.Abs(unitNormal.Dot(edge)) > 1e-8 * edge.Length) throw new FormatException("立方体底面方向与给定边不兼容。");
        return CubeFromEdges(origin, edge, unitNormal.Cross(edge));
    }

    private static GeometryValue CubeFromEdges(GeoVector origin, GeoVector first, GeoVector second)
    {
        double size = first.Length;
        if (size < 1e-10 || Math.Abs(size - second.Length) > 1e-8 * size || Math.Abs(first.Dot(second)) > 1e-8 * size * size)
            throw new FormatException("立方体的相邻边必须等长且垂直。");
        var height = first.Cross(second).Unit() * size;
        var bottom = new[] { origin, origin + first, origin + first + second, origin + second };
        var corners = bottom.Concat(bottom.Select(point => point + height)).ToArray();
        return Polyhedron(corners, [[0, 3, 2, 1], [4, 5, 6, 7], [0, 1, 5, 4], [1, 2, 6, 5], [2, 3, 7, 6], [3, 0, 4, 7]],
            size * size * size, Loc.T("modules.geometry.coreLabels.cube"));
    }

    private static GeometryValue Polyhedron(GeoVector[] points, int[][] polygons, double volume, string name)
    {
        var edges = SolidEdges(polygons);
        var faces = polygons.SelectMany(polygon => Triangulate(polygon.Select(index => points[index]).ToArray())).ToArray();
        return new() { Kind = GeometryKind.Solid, Points = points, Faces = faces, FaceLoops = polygons.Select(face => face.Select(index => points[index]).ToArray()).ToArray(), Paths = edges.Select(edge => new[] { points[edge.Item1], points[edge.Item2] }).ToArray(), Number = volume, Display = name };
    }

    private static double SurfaceArea(GeometryValue value)
        => value.ExactSurfaceArea ?? value.Faces.Sum(face => (face.B - face.A).Cross(face.C - face.A).Length / 2);
    internal static IReadOnlyList<(int First, int Second)> SolidEdges(IEnumerable<int[]> polygons)
    {
        var known = new HashSet<(int, int)>();
        var edges = new List<(int, int)>();
        foreach (var polygon in polygons)
        for (int index = 0; index < polygon.Length; index++)
        {
            int a = polygon[index], b = polygon[(index + 1) % polygon.Length];
            var edge = (Math.Min(a, b), Math.Max(a, b));
            if (known.Add(edge)) edges.Add(edge);
        }
        return edges;
    }

    private GeometryValue Surface(string[] args)
    {
        if (args.Length >= 9)
        {
            string first = args[3], second = args[6];
            var x = CompileBound(args[0], (first,"u"),(second,"v"));
            var y = CompileBound(args[1], (first,"u"),(second,"v"));
            var z = CompileBound(args[2], (first,"u"),(second,"v"));
            return ParametricSurface((u, v) => new(x(0, 0, 0, 0, u, v), y(0, 0, 0, 0, u, v), z(0, 0, 0, 0, u, v)), N(args[4]), N(args[5]), N(args[7]), N(args[8]), 36, 36);
        }
        var function = CompileBound(args[0], ("x", "x"), ("y", "y"));
        double xmin = args.Length > 1 ? N(args[1]) : view.XMin, xmax = args.Length > 2 ? N(args[2]) : view.XMax;
        double ymin = args.Length > 3 ? N(args[3]) : view.YMin, ymax = args.Length > 4 ? N(args[4]) : view.YMax;
        double Height(double x, double y) => function(x, y, 0, 0, 0, 0);
        return ParametricSurface((x, y) => new(x, y, Height(x, y)), xmin, xmax, ymin, ymax, 40, 40) with { SurfaceFunction = Height };
    }

    private GeometryValue SurfaceFunction(string[] args)
    {
        if (args.Length != 3 || !MathSyntax.Identifier(args[1]) || !MathSyntax.Identifier(args[2]) || args[1] == args[2])
            throw new FormatException("二元函数曲面需要两个不同的变量。");
        var function = CompileBound(args[0], (args[1], "x"), (args[2], "y"));
        double Height(double x, double y) => function(x, y, 0, 0, 0, 0);
        return ParametricSurface((x, y) => new(x, y, Height(x, y)),
            view.XMin, view.XMax, view.YMin, view.YMax, 40, 40) with { SurfaceFunction = Height };
    }
    private GeometryValue ParametricSurface(Func<double, double, GeoVector> function, double umin, double umax, double vmin, double vmax, int rows, int columns)
    {
        if (!double.IsFinite(umin + umax + vmin + vmax) || umin >= umax || vmin >= vmax)
            throw new FormatException("曲面参数区间无效。");
        if (_curveSamples < 512)
        {
            rows = Math.Max(4, rows / 2);
            columns = Math.Max(4, columns / 2);
        }
        var points = new GeoVector[rows + 1, columns + 1];
        var faces = new List<GeoTriangle>();
        var paths = new List<GeoVector[]>();
        for (int i = 0; i <= rows; i++)
        for (int j = 0; j <= columns; j++)
        {
            Sample();
            points[i, j] = function(umin + (umax - umin) * i / rows, vmin + (vmax - vmin) * j / columns);
        }
        for (int i = 0; i < rows; i++)
        for (int j = 0; j < columns; j++)
        {
            var a = points[i, j]; var b = points[i + 1, j]; var c = points[i + 1, j + 1]; var d = points[i, j + 1];
            if (!a.Finite || !b.Finite || !c.Finite || !d.Finite || Math.Max(Math.Max(a.Length, b.Length), Math.Max(c.Length, d.Length)) > 1e5) continue;
            if ((b - a).Cross(c - a).Length > 1e-12) faces.Add(new(a, b, c));
            if ((c - a).Cross(d - a).Length > 1e-12) faces.Add(new(a, c, d));
            if (i % 4 == 0) paths.Add(new[] { a, d });
            if (j % 4 == 0) paths.Add(new[] { a, b });
        }
        return new() { Kind = GeometryKind.Surface, Faces = faces, Paths = paths, Display = Loc.T("modules.geometry.coreLabels.parametricSurface") };
    }
    private GeometryValue ImplicitSurface(string text)
    {
        var function = Compile(MathSyntax.EquationDifference(text));
        var faces = new List<GeoTriangle>();
        var paths = new List<GeoVector[]>();
        int divisions = _curveSamples < 512 ? 12 : 24;
        const double minimum = -6;
        double step = 12d / divisions;
        var samples = new double[divisions + 1, divisions + 1, divisions + 1];
        for (int x = 0; x <= divisions; x++)
        for (int y = 0; y <= divisions; y++)
        for (int z = 0; z <= divisions; z++)
        {
            Sample();
            samples[x, y, z] = function(minimum + x * step, minimum + y * step, minimum + z * step, 0, 0, 0);
        }
        (int X, int Y, int Z)[] corners = { (0, 0, 0), (1, 0, 0), (1, 1, 0), (0, 1, 0), (0, 0, 1), (1, 0, 1), (1, 1, 1), (0, 1, 1) };
        int[][] tetrahedra = { new[] { 0, 5, 1, 6 }, new[] { 0, 1, 2, 6 }, new[] { 0, 2, 3, 6 }, new[] { 0, 3, 7, 6 }, new[] { 0, 7, 4, 6 }, new[] { 0, 4, 5, 6 } };
        var positions = new GeoVector[8];
        var valuesAtCorners = new double[8];
        for (int x = 0; x < divisions; x++)
        for (int y = 0; y < divisions; y++)
        for (int z = 0; z < divisions; z++)
        {
            token.ThrowIfCancellationRequested();
            for (int c = 0; c < 8; c++)
            {
                var offset = corners[c];
                positions[c] = new(minimum + (x + offset.X) * step, minimum + (y + offset.Y) * step, minimum + (z + offset.Z) * step);
                valuesAtCorners[c] = samples[x + offset.X, y + offset.Y, z + offset.Z];
            }
            foreach (var tetra in tetrahedra)
            {
                var intersections = new List<GeoVector>();
                void Add(GeoVector point) { if (intersections.All(other => (point - other).Length > 1e-9)) intersections.Add(point); }
                for (int a = 0; a < 4; a++)
                for (int b = a + 1; b < 4; b++)
                {
                    int ia = tetra[a], ib = tetra[b]; double fa = valuesAtCorners[ia], fb = valuesAtCorners[ib];
                    if (!double.IsFinite(fa + fb)) continue;
                    if (Math.Abs(fa) < 1e-12) Add(positions[ia]);
                    if (Math.Abs(fb) < 1e-12) Add(positions[ib]);
                    if (fa * fb < 0) Add(positions[ia] + (positions[ib] - positions[ia]) * (fa / (fa - fb)));
                }
                if (intersections.Count < 3) continue;
                var normal = (intersections[1] - intersections[0]).Cross(intersections[2] - intersections[0]);
                if (normal.Length < 1e-12) continue;
                var center = intersections.Aggregate(new GeoVector(), (sum, point) => sum + point) / intersections.Count;
                var basis = CircleBasis(normal);
                var ordered = intersections.OrderBy(point => Math.Atan2((point - center).Dot(basis.V), (point - center).Dot(basis.U))).ToArray();
                for (int i = 1; i < ordered.Length - 1; i++) faces.Add(new(ordered[0], ordered[i], ordered[i + 1]));
                if (faces.Count % 16 == 0) paths.Add(ordered.Append(ordered[0]).ToArray());
            }
        }
        return new() { Kind = GeometryKind.Surface, Display = text, Faces = faces, Paths = paths };
    }
}
