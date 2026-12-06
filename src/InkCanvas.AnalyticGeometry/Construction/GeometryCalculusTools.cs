using InkCanvas.AnalyticGeometry.Algebra;
using InkCanvas.Core.Localization;
using AngouriMath;
using MathNet.Numerics.Interpolation;

namespace InkCanvas.AnalyticGeometry.Construction;

internal sealed partial class GeometryEvaluator
{
    private GeometryValue DifferentialAtPoint(GeometryValue curve, GeoVector point, string command)
    {
        GeoVector origin, tangent, curvature, plane;
        if (curve.Kind == GeometryKind.Function)
        {
            if (curve.FunctionDomain.Minimum is double lower && point.X < lower
                || curve.FunctionDomain.Maximum is double upper && point.X > upper)
                throw new FormatException("点在函数区间之外。");
            var expression = ComputerAlgebra.Parse(curve.Expression);
            var derivative = expression.Differentiate(curve.Variable);
            origin = new(point.X, ComputerAlgebra.Real(expression.Substitute(curve.Variable, point.X)));
            tangent = new(1, ComputerAlgebra.Real(derivative.Substitute(curve.Variable, point.X)));
            var second = new GeoVector(0, ComputerAlgebra.Real(derivative.Differentiate(curve.Variable).Substitute(curve.Variable, point.X)));
            curvature = CurvatureOf(tangent, second);
            plane = new(0, 0, 1);
        }
        else if (curve.ParametricCurve is { } parametric)
        {
            var expressions = parametric.Coordinates.Select(ComputerAlgebra.Parse).ToArray();
            var evaluators = expressions.Select(ComputerAlgebra.Compile).ToArray();
            GeoVector EvaluateAt(double t) => new(evaluators[0](0, 0, 0, t, 0, 0), evaluators[1](0, 0, 0, t, 0, 0),
                evaluators.Length == 3 ? evaluators[2](0, 0, 0, t, 0, 0) : 0);
            double step = (parametric.Maximum - parametric.Minimum) / _curveSamples;
            double best = parametric.Minimum, error = double.PositiveInfinity;
            for (int index = 0; index <= _curveSamples; index++)
            {
                Sample();
                double t = parametric.Minimum + index * step;
                double distance = (EvaluateAt(t) - point).Length;
                if (distance >= error || !double.IsFinite(distance)) continue;
                (best, error) = (t, distance);
            }
            double start = Math.Max(parametric.Minimum, best - step);
            double end = Math.Min(parametric.Maximum, best + step);
            for (int iteration = 0; iteration < 38; iteration++)
            {
                double a = start + (end - start) / 3;
                double b = end - (end - start) / 3;
                if ((EvaluateAt(a) - point).Length <= (EvaluateAt(b) - point).Length) end = b;
                else start = a;
            }
            double optimum = start + (end - start) / 2;
            double tBest = (EvaluateAt(optimum) - point).Length < error ? optimum : best;
            origin = EvaluateAt(tBest);
            var first = expressions.Select(expression => expression.Differentiate("t")).ToArray();
            tangent = AsVector(first);
            var second = AsVector(first.Select(expression => expression.Differentiate("t")).ToArray());
            curvature = CurvatureOf(tangent, second);
            plane = tangent.Cross(curvature);

            GeoVector AsVector(Entity[] items)
            {
                var xyz = items.Select(value => ComputerAlgebra.Real(value.Substitute("t", tBest))).ToArray();
                return new(xyz[0], xyz[1], xyz.Length > 2 ? xyz[2] : 0);
            }
        }
        else if (curve.Kind == GeometryKind.Circle)
        {
            var delta = point - curve.Origin;
            var radial = (delta - curve.Normal * delta.Dot(curve.Normal)).Unit();
            origin = curve.Origin + radial * curve.Radius;
            curvature = radial * (-1 / curve.Radius);
            tangent = curve.Normal.Cross(radial);
            plane = curve.Normal;
        }
        else if (PlanarConic.FromGeometry(curve) is { } conic)
        {
            origin = point;
            var polar = conic.Polar(origin);
            var gradient = new GeoVector(polar.X, polar.Y);
            double magnitude = gradient.Length;
            if (magnitude < 1e-12) throw new FormatException("此处的圆锥曲线曲率未定义。");
            var polarTangent = new GeoVector(-gradient.Y, gradient.X) / magnitude;
            double derivative = conic.A * polarTangent.X * polarTangent.X
                + 2 * conic.B * polarTangent.X * polarTangent.Y + conic.C * polarTangent.Y * polarTangent.Y;
            curvature = gradient * (-derivative / (magnitude * magnitude));
            tangent = polarTangent;
            plane = new(0, 0, 1);
        }
        else throw new FormatException("请选择函数、参数曲线或圆锥曲线。");

        if (command == "curvature") return GeometryValue.Scalar(curvature.Length);
        if (command == "curvaturevector") return Vector(curvature, origin);
        if (command == "normal")
            return Line(origin, plane.Length > 1e-10 ? plane.Cross(tangent) : new GeoVector(-tangent.Y, tangent.X));
        double radius = 1 / curvature.Length;
        if (!double.IsFinite(radius) || radius > 1e12 || plane.Length < 1e-12)
            throw new FormatException("曲率为零，密切圆半径无穷大。");
        return Circle(origin + curvature * (radius * radius), radius, plane.Unit());

        static GeoVector CurvatureOf(GeoVector velocity, GeoVector acceleration)
        {
            double speedSquared = velocity.Dot(velocity);
            if (speedSquared < 1e-16) throw new FormatException("曲线在此处没有有限曲率。");
            return (acceleration - velocity * (acceleration.Dot(velocity) / speedSquared)) / speedSquared;
        }
    }

    private GeometryValue RiemannSum(string command, GeometryValue function, double start, double end, double count, double offset)
    {
        if (function.Kind != GeometryKind.Function || start >= end || !double.IsFinite(end - start)
            || count != Math.Truncate(count) || count is < 1 or > 2048 || offset is < 0 or > 1)
            throw new FormatException("积分分割需要函数、递增区间、1 至 2048 段和有效的采样位置。");
        int intervals = (int)count;
        double step = (end - start) / intervals;
        var evaluate = CompileFunction(function);
        var paths = new List<GeoVector[]>(intervals);
        var faces = new List<GeoTriangle>(intervals * 2);
        double sum = 0;
        bool extremum = command is "lowersum" or "uppersum";
        bool trapezoid = command == "trapezoidalsum";
        var extrema = extremum ? SpecialPoints(function, "extremum", start, end).Points : [];
        int cursor = 0;
        for (int index = 0; index < intervals; index++)
        {
            Sample();
            double left = start + index * step;
            double right = index == intervals - 1 ? end : start + (index + 1) * step;
            if (left >= right) throw new FormatException("积分分段宽度超出数值精度。");
            double first = evaluate(left + (right - left) * offset);
            double last = trapezoid ? evaluate(right) : first;
            if (extremum)
            {
                bool upper = command == "uppersum";
                last = Extreme(first, evaluate(right), upper);
                for (int sample = 1; sample <= 7; sample++)
                    last = Extreme(last, evaluate(left + (right - left) * sample / 8), upper);
                while (cursor < extrema.Count && extrema[cursor].X <= right)
                    last = Extreme(last, extrema[cursor++].Y, upper);
                first = last;
            }
            if (!double.IsFinite(first + last)) throw new FormatException("函数在分割区间含有无效值。");
            sum += (first / 2 + last / 2) * (right - left);
            var a = new GeoVector(left, 0);
            var b = new GeoVector(left, first);
            var c = new GeoVector(right, last);
            var d = new GeoVector(right, 0);
            paths.Add([a, b, c, d, a]);
            if (Math.Sign(first) * Math.Sign(last) < 0)
            {
                var crossing = new GeoVector(left + (right - left) * (first / (first - last)), 0);
                faces.Add(new(a, b, crossing));
                faces.Add(new(crossing, c, d));
            }
            else
            {
                if (first != 0) faces.Add(new(a, b, c));
                if (last != 0) faces.Add(new(a, c, d));
            }
        }
        if (!double.IsFinite(sum)) throw new FormatException("积分分割结果超出数值范围。");
        return GeometryValue.Scalar(sum) with { Display = $"{sum:G8}", Expression = ComputerAlgebra.Number(sum), Paths = paths, Faces = faces };

        static double Extreme(double a, double b, bool upper) => upper ? Math.Max(a, b) : Math.Min(a, b);
    }

    private GeometryValue Spline(string[] args)
    {
        if (args.Length is < 1 or > 3 || args.Length >= 2 && N(args[1]) != 3)
            throw new FormatException("样条目前支持三次插值和可选步长权重。");
        var points = RequireList(Evaluate(args[0])).Select(Point).ToArray();
        if (points.Length is < 2 or > 512) throw new FormatException("样条需要 2 至 512 个点。");
        var weight = args.Length == 3 ? CompileBound(args[2], ("x", "x"), ("y", "y")) : null;
        var times = new double[points.Length];
        for (int index = 1; index < points.Length; index++)
        {
            var delta = points[index] - points[index - 1];
            double step = weight?.Invoke(delta.X, delta.Y, 0, 0, 0, 0) ?? delta.Length;
            times[index] = times[index - 1] + step;
            if (!double.IsFinite(times[index]) || times[index] <= times[index - 1])
                throw new FormatException("相邻样条点的参数间隔须为有限正数。");
        }
        var x = CubicSpline.InterpolateNaturalSorted(times, points.Select(point => point.X).ToArray());
        var y = CubicSpline.InterpolateNaturalSorted(times, points.Select(point => point.Y).ToArray());
        var z = points.Any(point => point.Z != 0) ? CubicSpline.InterpolateNaturalSorted(times, points.Select(point => point.Z).ToArray()) : null;
        int subdivisions = Math.Clamp(_curveSamples / Math.Max(1, points.Length - 1), 2, 24);
        var path = new List<GeoVector>((points.Length - 1) * subdivisions + 1) { points[0] };
        for (int index = 1; index < points.Length; index++)
        {
            for (int node = 1; node < subdivisions; node++)
            {
                Sample();
                double t = times[index - 1] + (times[index] - times[index - 1]) * node / subdivisions;
                path.Add(new(x.Interpolate(t), y.Interpolate(t), z?.Interpolate(t) ?? 0));
            }
            path.Add(points[index]);
        }
        return new() { Kind = GeometryKind.Curve, Display = Loc.T("modules.geometry.coreLabels.cubicSpline"), Paths = [path.ToArray()] };
    }
}
