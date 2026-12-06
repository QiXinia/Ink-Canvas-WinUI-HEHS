using InkCanvas.Core.Localization;

namespace InkCanvas.AnalyticGeometry.Construction;

internal sealed partial class GeometryEvaluator
{
    private GeometryValue Measurements(string command, string[] args)
    {
        if (command is not ("affineratio" or "crossratio" or "barycenter" or "barycentre" or "closestpoint"
            or "closestpointregion" or "direction" or "incircle" or "interiorangles" or "dimension"
            or "ends" or "top" or "bottom" or "side")) return null;
        GeometryValue G(int index) => Evaluate(args[index]);
        GeoVector P(int index) => Point(G(index));
        return command switch
        {
            "affineratio" when args.Length == 3 => GeometryValue.Scalar(AffineRatio(P(0), P(1), P(2))),
            "crossratio" when args.Length == 4 => CrossRatio(P(0), P(1), P(2), P(3)),
            "barycenter" or "barycentre" when args.Length == 2 => Barycenter(G(0), G(1)),
            "closestpoint" when args.Length == 2 => GeometryValue.Point(ClosestPoint(G(0), G(1))),
            "closestpointregion" when args.Length == 2 => GeometryValue.Point(ClosestPointRegion(G(0), P(1))),
            "direction" when args.Length == 1 && G(0) is { Kind: GeometryKind.Line } line =>
                Vector(line.EquationDirection ?? line.Direction),
            "incircle" when args.Length == 3 => Incircle(P(0), P(1), P(2)),
            "interiorangles" when args.Length == 1 => InteriorAngles(G(0)),
            "ends" or "top" or "bottom" or "side" when args.Length == 1 => QuadricPart(G(0), command),
            "dimension" when args.Length == 1 => Dimension(G(0), args[0]),
            _ => throw new FormatException("此几何指令的参数类型或数量不正确。"),
        };
    }

    private GeometryValue QuadricPart(GeometryValue solid, string command)
    {
        if (solid.Kind != GeometryKind.Solid || solid.Expression is not ("cylinder" or "cone"))
            throw new FormatException("需要有限圆柱或圆锥。");
        var axis = solid.Direction.Unit();
        if (command == "side")
        {
            bool cone = solid.Expression == "cone";
            double height = solid.Direction.Length;
            return RoundSide(solid.Origin, solid.Direction, solid.Radius, cone) with
            {
                ExactSurfaceArea = Math.PI * solid.Radius * (cone ? Math.Sqrt(height * height + solid.Radius * solid.Radius) : 2 * height),
                Display = cone ? Loc.T("modules.geometry.coreLabels.coneLateral") : Loc.T("modules.geometry.coreLabels.cylinderLateral"),
            };
        }
        var center = solid.Origin + solid.Direction;
        var bottom = Circle(solid.Origin, solid.Radius, axis);
        var top = solid.Expression == "cone" ? GeometryValue.Point(center) : Circle(center, solid.Radius, axis);
        return command == "top" ? top : command == "bottom" ? bottom : Collection([bottom, top]);
    }

    private static GeometryValue CrossRatio(GeoVector a, GeoVector b, GeoVector c, GeoVector d)
    {
        _ = AffineRatio(a, c, b);
        double denominator = AffineRatio(a, c, d);
        if (denominator == 0) throw new FormatException("交比未定义。");
        return GeometryValue.Scalar(AffineRatio(b, c, d) / denominator);
    }

    private static double AffineRatio(GeoVector a, GeoVector b, GeoVector c)
    {
        var axis = b - a;
        var offset = c - a;
        double square = axis.Dot(axis);
        if (square < 1e-20) throw new FormatException("仿射比需要两个不同的基点。");
        double ratio = axis.Dot(offset) / square;
        if ((axis * ratio - offset).Length > 1e-8 * Math.Max(1, offset.Length))
            throw new FormatException("仿射比需要共线点。");
        return ratio;
    }

    private static GeometryValue Barycenter(GeometryValue points, GeometryValue weights)
    {
        var positions = RequireList(points);
        var coefficients = RequireList(weights);
        if (positions.Count != coefficients.Count || positions.Count == 0)
            throw new FormatException("点列表和权重列表须等长且非空。");
        double sum = coefficients.Sum(ScalarNumber);
        if (!double.IsFinite(sum) || sum == 0) throw new FormatException("权重总和须为有限非零值。");
        return GeometryValue.Point(positions.Zip(coefficients).Aggregate(new GeoVector(),
            (result, pair) => result + Point(pair.First) * (ScalarNumber(pair.Second) / sum)));
    }

    private static GeometryValue Incircle(GeoVector a, GeoVector b, GeoVector c)
    {
        var ab = b - a;
        var ac = c - a;
        var normal = ab.Cross(ac);
        double perimeter = ab.Length + ac.Length + (c - b).Length;
        if (perimeter <= 1e-10 || normal.Length < 1e-10) throw new FormatException("三个内切圆顶点须构成三角形。");
        var center = (a * (c - b).Length + b * ac.Length + c * ab.Length) / perimeter;
        return Circle(center, normal.Length / perimeter, normal.Unit());
    }

    private static GeometryValue InteriorAngles(GeometryValue polygon)
    {
        if (polygon.Kind != GeometryKind.Polygon) throw new FormatException("需要多边形。");
        return Collection(Enumerable.Range(0, polygon.Points.Count).Select(index => PolygonAngle(polygon, index)));
    }

    private GeometryValue Dimension(GeometryValue item, string expression)
    {
        if (item.Kind is not (GeometryKind.Point or GeometryKind.Vector)) throw new FormatException("需要点或向量。");
        if (MathSyntaxCoordinates(expression) is int size) return GeometryValue.Scalar(size);
        var source = view.Objects.FirstOrDefault(obj => obj.Label == expression);
        return GeometryValue.Scalar(MathSyntaxCoordinates(source?.Definition) ?? (item.Origin.Z == 0 && item.Direction.Z == 0 ? 2 : 3));

        static int? MathSyntaxCoordinates(string definition) => definition is { Length: > 2 } && definition[0] == '(' && definition[^1] == ')'
            ? Algebra.MathSyntax.Split(definition[1..^1]).Length : null;
    }

    private GeoVector ClosestPoint(GeometryValue path, GeometryValue target)
    {
        if (path.Kind == GeometryKind.Line && target.Kind == GeometryKind.Line)
        {
            var u = path.Direction.Unit();
            var v = target.Direction.Unit();
            var offset = target.Origin - path.Origin;
            double dot = u.Dot(v), determinant = 1 - dot * dot;
            return determinant < 1e-14 ? path.Origin : path.Origin + u * ((offset.Dot(u) - dot * offset.Dot(v)) / determinant);
        }
        var point = Point(target);
        if (path.Kind == GeometryKind.Plane) return point - path.Normal * (point - path.Origin).Dot(path.Normal);
        if (GeometryPath.TryGetParameter(path, point, out double parameter))
        {
            switch (path.Kind)
            {
                case GeometryKind.Line or GeometryKind.Ray or GeometryKind.Segment:
                    return path.Origin + path.Direction * parameter;
                case GeometryKind.Circle:
                    var (u, v) = CircleBasis(path.Normal);
                    return path.Origin + (u * Math.Cos(parameter) + v * Math.Sin(parameter)) * path.Radius;
                case GeometryKind.Function:
                    return ClosestFunctionPoint(path, point);
                default:
                    return PointAlongPaths(path.Paths, parameter);
            }
        }
        throw new FormatException("未找到路径上的最近点。");
    }

    private GeoVector ClosestFunctionPoint(GeometryValue path, GeoVector point)
    {
        var function = CompileBound(path.Expression, (path.Variable, "x"));
        var sampled = path with { Kind = GeometryKind.Curve };
        if (!GeometryPath.TryGetParameter(sampled, point, out double seed))
            throw new FormatException("函数在当前取样范围内未定义。");
        var nearest = PointAlongPaths(sampled.Paths, seed);
        var points = path.Paths.Where(part => part.Length > 1).ToArray();
        double lower = points.Min(part => part[0].X), upper = points.Max(part => part[^1].X);
        double radius = (upper - lower) / _curveSamples * 4;
        double left = Math.Max(lower, nearest.X - radius), right = Math.Min(upper, nearest.X + radius);
        double Separation(double x)
        {
            double y = function(x, 0, 0, 0, 0, 0);
            if (!double.IsFinite(y)) return double.PositiveInfinity;
            double dx = point.X - x, dy = point.Y - y;
            return dx * dx + dy * dy;
        }
        double first = left, last = right;
        for (int index = 0; index < 60; index++)
        {
            double a = left + (right - left) / 3, b = right - (right - left) / 3;
            if (Separation(a) <= Separation(b)) right = b; else left = a;
        }
        double x = new[] { first, last, nearest.X, (left + right) / 2 }.MinBy(Separation);
        return new(x, function(x, 0, 0, 0, 0, 0));
    }

    private static GeoVector ClosestPointRegion(GeometryValue region, GeoVector candidate)
    {
        if (GeometryPath.TryRegionCoordinates(region, candidate, out int face, out double u, out double v))
            return GeometryPath.RegionPoint(region, face, u, v);
        throw new FormatException("未找到区域内的最近点。");
    }
}
