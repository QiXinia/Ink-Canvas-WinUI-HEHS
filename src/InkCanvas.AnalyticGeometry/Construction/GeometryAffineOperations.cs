using MathNet.Numerics.LinearAlgebra;

namespace InkCanvas.AnalyticGeometry.Construction;

internal sealed partial class GeometryEvaluator
{
    private GeometryValue ApplyMatrix(GeometryValue input, GeometryValue source)
    {
        var rows = RequireList(input);
        if (rows.Count is not (2 or 3) || rows.Any(row => row.Kind != GeometryKind.List || row.Items.Count != rows.Count))
            throw new FormatException("矩阵变换需要 2×2 或 3×3 实数方阵。");
        var matrix = Matrix<double>.Build.Dense(3, 3, (row, column) => row < rows.Count && column < rows.Count
            ? ScalarNumber(rows[row].Items[column]) : row == column ? 1 : 0);
        return ApplySpatialTransform(matrix, source);
    }

    private GeometryValue Shear(GeometryValue source, GeometryValue axis, double ratio)
    {
        if (!IsLinear(axis) || Math.Abs(axis.Direction.Z) > 1e-9 || Math.Abs(axis.Origin.Z) > 1e-9)
            throw new FormatException("剪切轴需要二维直线。");
        var direction = axis.Direction.Unit();
        var perpendicular = new GeoVector(-direction.Y, direction.X);
        var anchor = axis.Origin;
        double offset = anchor.Dot(perpendicular) * ratio;
        var matrix = Matrix<double>.Build.DenseOfArray(new[,]
        {
            { 1 + direction.X * perpendicular.X * ratio, direction.X * perpendicular.Y * ratio, -direction.X * offset },
            { direction.Y * perpendicular.X * ratio, 1 + direction.Y * perpendicular.Y * ratio, -direction.Y * offset },
            { 0, 0, 1 },
        });
        if (IsSpatial(source)) throw new FormatException("剪切支持二维图形。");
        return ApplySpatialTransform(matrix, source);
    }

    private GeometryValue Stretch(GeometryValue source, GeometryValue reference, double? ratio)
    {
        GeoVector anchor, direction;
        if (ratio is null && reference.Kind == GeometryKind.Vector)
        {
            anchor = reference.Paths.Count > 0 ? reference.Paths[0][0] : default;
            direction = reference.Direction;
            ratio = direction.Length;
        }
        else if (ratio.HasValue && IsLinear(reference))
        {
            anchor = reference.Origin;
            direction = new(-reference.Direction.Y, reference.Direction.X, reference.Direction.Z);
        }
        else throw new FormatException("拉伸需要方向向量，或基准直线与倍率。");
        if (IsSpatial(source) || IsSpatial(reference))
            throw new FormatException("拉伸需要二维图形和二维基准。");
        direction = direction.Unit();
        double scale = ratio.Value - 1;
        double offset = direction.Dot(anchor) * scale;
        var matrix = Matrix<double>.Build.DenseOfArray(new[,]
        {
            { 1 + scale * direction.X * direction.X, scale * direction.X * direction.Y, -offset * direction.X },
            { scale * direction.X * direction.Y, 1 + scale * direction.Y * direction.Y, -offset * direction.Y },
            { 0, 0, 1 },
        });
        return ApplySpatialTransform(matrix, source);
    }

    private GeometryValue ApplySpatialTransform(Matrix<double> matrix, GeometryValue source)
    {
        if (source.Kind == GeometryKind.List) return Collection(source.Items.Select(item => ApplySpatialTransform(matrix, item)));
        bool spatial = IsSpatial(source);
        bool projective = !spatial && (matrix[2, 0] != 0 || matrix[2, 1] != 0);
        double determinant = matrix.Determinant();
        if (!double.IsFinite(determinant)) throw new FormatException("变换矩阵超出数值范围。");
        bool invertible = Math.Abs(determinant) > 1e-14;
        GeoVector Map(GeoVector point)
        {
            double depth = spatial ? point.Z : 1;
            double first = matrix[0, 0] * point.X + matrix[0, 1] * point.Y + matrix[0, 2] * depth;
            double second = matrix[1, 0] * point.X + matrix[1, 1] * point.Y + matrix[1, 2] * depth;
            double third = matrix[2, 0] * point.X + matrix[2, 1] * point.Y + matrix[2, 2] * depth;
            var result = spatial ? new GeoVector(first, second, third) : new(first / third, second / third);
            if (!result.Finite || !spatial && Math.Abs(third) < 1e-14)
                throw new FormatException("变换结果在无穷远处或超出数值范围。");
            return result;
        }
        if (source.Kind == GeometryKind.Point) return GeometryValue.Point(Map(source.Origin), spatial);
        if (source.Kind == GeometryKind.Vector)
        {
            var origin = source.Paths.Count > 0 ? source.Paths[0][0] : default;
            var anchor = Map(origin);
            return Vector(Map(origin + source.Direction) - anchor, anchor);
        }
        if (!spatial && PlanarConic.FromGeometry(source) is { } conic)
        {
            if (!invertible) throw new FormatException("圆锥曲线变换需要可逆矩阵。");
            var original = Matrix<double>.Build.DenseOfArray(new[,]
            {
                { conic.A, conic.B, conic.D }, { conic.B, conic.C, conic.E }, { conic.D, conic.E, conic.F },
            });
            var inverse = matrix.Inverse();
            var mapped = inverse.Transpose() * original * inverse;
            return ConicFromCoefficients(new(mapped[0, 0], mapped[0, 1], mapped[1, 1], mapped[0, 2], mapped[1, 2], mapped[2, 2]));
        }
        if (projective && source.Kind is not GeometryKind.Line)
            throw new FormatException("跨越无穷远的投影目前支持点、向量、直线和圆锥曲线。");
        if (projective)
        {
            if (!invertible) throw new FormatException("直线投影需要可逆矩阵。");
            var unit = source.Direction.Unit();
            var normal = new GeoVector(-unit.Y, unit.X);
            var coefficients = matrix.Inverse().Transpose() * Vector<double>.Build.DenseOfArray(
                [normal.X, normal.Y, -normal.Dot(source.Origin)]);
            double a = coefficients[0], b = coefficients[1], c = coefficients[2];
            double length = a * a + b * b;
            if (length < 1e-20) throw new FormatException("直线投影到无穷远处。");
            return Line(new(-c * a / length, -c * b / length), new(b, -a));
        }
        if (IsLinear(source))
        {
            var origin = Map(source.Origin);
            var end = Map(source.Origin + source.Direction);
            if ((end - origin).Length < 1e-10 && source.Kind == GeometryKind.Segment) return GeometryValue.Point(origin);
            return Line(origin, end - origin, source.Kind);
        }
        if (source.Kind == GeometryKind.Polygon) return Polygon(source.Points.Select(Map).ToArray());
        if (source.Kind == GeometryKind.Plane)
        {
            var (u, v) = CircleBasis(source.Normal);
            var origin = Map(source.Origin);
            return PlaneAt(origin, (Map(source.Origin + u) - origin).Cross(Map(source.Origin + v) - origin).Unit());
        }
        if (source.Kind is not (GeometryKind.Function or GeometryKind.Curve or GeometryKind.Surface or GeometryKind.Solid))
            throw new FormatException("此对象类型尚不支持矩阵变换。");
        if (!invertible && source.Kind is GeometryKind.Surface or GeometryKind.Solid)
            throw new FormatException("空间曲面和立体需要可逆矩阵。");
        var transformed = Transform(source, Map);
        return transformed with
        {
            Number = source.Kind == GeometryKind.Solid ? source.Number * Math.Abs(determinant) : transformed.Number,
            ExactSurfaceArea = null,
            SurfaceFunction = null,
        };
    }

    private static bool IsSpatial(GeometryValue value)
        => value.SpatialCoordinates || value.Kind is GeometryKind.Plane or GeometryKind.Surface or GeometryKind.Solid
            || value.Origin.Z != 0 || value.Direction.Z != 0
            || value.Kind == GeometryKind.Circle && Math.Abs(value.Normal.Z) < 1 - 1e-9
            || value.Points.Any(point => point.Z != 0) || value.Paths.Any(path => Array.Exists(path, point => point.Z != 0));

    private static GeometryValue TrianglePoint(GeoVector a, GeoVector b, GeoVector c, double selector, GeoVector? trilinear)
    {
        var normal = (b - a).Cross(c - a);
        if (normal.Length < 1e-10) throw new FormatException("三点共线，三角形中心未定义。");
        var sides = new GeoVector((b - c).Length, (c - a).Length, (a - b).Length);
        if (trilinear is { } coordinates)
            return Weighted(new(coordinates.X * sides.X, coordinates.Y * sides.Y, coordinates.Z * sides.Z));
        var half = (sides.X + sides.Y + sides.Z) / 2;
        if (selector != Math.Truncate(selector)) throw new FormatException("三角形中心编号须为整数。");
        return selector switch
        {
            1 => Weighted(sides),
            2 => Weighted(new(1, 1, 1)),
            3 => GeometryValue.Point(Circumcircle(a, b, c).Origin),
            4 => GeometryValue.Point(a + ((b - a) + (c - a)) - (Circumcircle(a, b, c).Origin - a) * 2),
            5 => GeometryValue.Point(a + ((b - a) + (c - a) - (Circumcircle(a, b, c).Origin - a)) / 2),
            6 => Weighted(new(sides.X * sides.X, sides.Y * sides.Y, sides.Z * sides.Z)),
            7 => Weighted(new(1 / (half - sides.X), 1 / (half - sides.Y), 1 / (half - sides.Z))),
            8 => Weighted(new(half - sides.X, half - sides.Y, half - sides.Z)),
            _ => throw new FormatException("三角形中心目前支持 X(1) 至 X(8)。"),
        };

        GeometryValue Weighted(GeoVector weights)
        {
            double total = weights.X + weights.Y + weights.Z;
            if (!double.IsFinite(total) || total == 0) throw new FormatException("此三线坐标对应无穷远点。");
            return GeometryValue.Point(a + (b - a) * (weights.Y / total) + (c - a) * (weights.Z / total));
        }
    }
}
