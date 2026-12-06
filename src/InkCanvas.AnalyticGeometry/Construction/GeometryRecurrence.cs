using AngouriMath;
using InkCanvas.Core.Localization;
using InkCanvas.AnalyticGeometry.Algebra;

namespace InkCanvas.AnalyticGeometry.Construction;

internal sealed partial class GeometryEvaluator
{
    private GeometryValue DataFunction(GeometryValue xValues, GeometryValue yValues)
    {
        var x = RequireList(xValues).Select(ScalarNumber).ToArray();
        var y = RequireList(yValues).Select(ScalarNumber).ToArray();
        if (x.Length is < 2 or > 4096 || x.Length != y.Length)
            throw new FormatException("DataFunction 需要长度相同的 2 至 4096 个数值。");
        if (x.Any(value => !double.IsFinite(value)) || y.Any(value => !double.IsFinite(value))
            || x.Zip(x.Skip(1)).Any(pair => pair.Second <= pair.First))
            throw new FormatException("DataFunction 的横坐标必须严格递增且为有限值。");
        double Interpolate(double value)
        {
            if (value < x[0] || value > x[^1]) return double.NaN;
            int index = Array.BinarySearch(x, value);
            if (index >= 0) return y[index];
            index = ~index - 1;
            double span = x[index + 1] - x[index];
            return y[index] + (y[index + 1] - y[index]) * (value - x[index]) / span;
        }
        var path = x.Select((value, index) => new GeoVector(value, y[index])).ToArray();
        return new GeometryValue
        {
            Kind = GeometryKind.Function, Variable = "x", Display = "DataFunction", Expression = "",
            FunctionDomain = (x[0], x[^1]), Paths = [path], FunctionEvaluator = Interpolate,
        };
    }

    private GeometryValue Iterate(string[] arguments, bool showList)
    {
        if (arguments.Length < 3) throw new FormatException("迭代需要表达式、初始值和迭代次数。");
        double requested = N(arguments[^1]);
        if (requested != Math.Truncate(requested) || requested is < 0 or > 4095)
            throw new FormatException("迭代次数须为 0 至 4095 的整数。");
        int count = (int)requested;
        var result = new List<GeometryValue>(count + 1);
        if (arguments.Length == 3)
        {
            var function = Evaluate(arguments[0]);
            var seed = Evaluate(arguments[1]);
            if (function.SurfaceFunction is { } nextPair)
            {
                var pair = RequireList(seed);
                if (pair.Count != 2) throw new FormatException("双变量迭代需要初始序号与初始值。");
                double start = ScalarNumber(pair[0]), value = ScalarNumber(pair[1]);
                for (int index = 0; index <= count; index++)
                {
                    Sample();
                    if (index > 0) value = nextPair(start + index - 1, value);
                    result.Add(IterationScalar(value));
                }
            }
            else
            {
                var next = CompileFunction(function);
                double value = ScalarNumber(seed);
                for (int index = 0; index <= count; index++)
                {
                    Sample();
                    if (index > 0) value = next(value);
                    result.Add(IterationScalar(value));
                }
            }
        }
        else
        {
            var parameters = arguments[1..^2];
            var seeds = RequireList(Evaluate(arguments[^2]));
            if (parameters.Length > 16 || !parameters.All(MathSyntax.Identifier)
                || parameters.Distinct(StringComparer.Ordinal).Count() != parameters.Length || seeds.Count < parameters.Length
                || seeds.Count > count + 1)
                throw new FormatException("迭代需要不同的变量以及足够且不超出序列长度的初始值。");
            var bindings = new Dictionary<string, GeometryValue>(values, StringComparer.Ordinal);
            var evaluator = new GeometryEvaluator(view, bindings, token, _curveSamples);
            result.AddRange(seeds);
            while (result.Count <= count)
            {
                Sample();
                for (int parameter = 0; parameter < parameters.Length; parameter++)
                    bindings[parameters[parameter]] = result[result.Count - parameters.Length + parameter];
                result.Add(evaluator.Evaluate(arguments[0]));
            }
        }
        return showList ? Collection(result) : result[^1];
    }

    private static GeometryValue IterationScalar(double value)
        => double.IsFinite(value) ? GeometryValue.Scalar(value) : new() { Error = "迭代值未定义。", Display = "?" };

    private GeometryValue TriangleCurve(GeoVector first, GeoVector second, GeoVector third, string equation)
    {
        if (first.Z != 0 || second.Z != 0 || third.Z != 0) throw new FormatException("三角形曲线需要二维顶点。");
        var across = second - first;
        var up = third - first;
        double determinant = across.X * up.Y - across.Y * up.X;
        if (Math.Abs(determinant) < 1e-14) throw new FormatException("三角形的三个顶点不能共线。");
        string[] halves = MathSyntax.Split(equation, '=');
        if (halves.Length != 2) throw new FormatException("请在 A、B、C 的重心坐标中输入一个等式。");
        var normalizedX = (Entity)"x" - (Entity)first.X;
        var normalizedY = (Entity)"y" - (Entity)first.Y;
        var b = (normalizedX * (Entity)up.Y - normalizedY * (Entity)up.X) / (Entity)determinant;
        var c = (normalizedY * (Entity)across.X - normalizedX * (Entity)across.Y) / (Entity)determinant;
        var polynomial = ComputerAlgebra.Parse(ExpandBound(halves[0], "A", "B", "C", "x", "y"))
            - ComputerAlgebra.Parse(ExpandBound(halves[1], "A", "B", "C", "x", "y"));
        polynomial = polynomial.Substitute("A", 1 - b - c).Substitute("B", b).Substitute("C", c);
        return Implicit(polynomial.ToString() + "=0");
    }

    private GeometryValue RemoveUndefined(string source)
    {
        if (!source.StartsWith('{') || !source.EndsWith('}'))
            return Collection(RequireList(Evaluate(source)).Where(item => item.Defined));
        var items = new List<GeometryValue>();
        foreach (string entry in MathSyntax.Split(source[1..^1]))
        {
            Sample();
            try
            {
                var item = Evaluate(entry);
                if (item.Defined && item.Expression is not "NaN" && item.Display is not "?") items.Add(item);
            }
            catch (FormatException) { }
        }
        return Collection(items);
    }

    private static GeometryValue SplitText(GeometryValue source, GeometryValue separators)
    {
        string[] patterns = RequireList(separators).Select(TextContents).Where(text => text.Length > 0).ToArray();
        string input = TextContents(source);
        return Collection((patterns.Length == 0 ? new[] { input } : input.Split(patterns, StringSplitOptions.None))
            .Select(text => new GeometryValue { Kind = GeometryKind.Text, Display = text }));
    }

    private static GeometryValue ReplaceText(GeometryValue source, GeometryValue pattern, GeometryValue replacement)
    {
        string input = TextContents(source), target = TextContents(pattern), substitute = TextContents(replacement);
        if (target.Length == 0) throw new FormatException("替换的匹配文本不能为空。");
        if ((long)input.Length * Math.Max(1, substitute.Length / target.Length) > 100_000)
            throw new FormatException("替换后的文本超过长度上限。");
        return new() { Kind = GeometryKind.Text, Display = input.Replace(target, substitute, StringComparison.Ordinal) };
    }

    private static string TextContents(GeometryValue value)
        => value.Kind == GeometryKind.Text && value.Defined ? value.Display : throw new FormatException("此参数需要文本。");

    private GeometryValue CoordinateGraph(string command, string[] args)
    {
        bool line = command == "linegraph";
        bool step = command == "stepgraph";
        if (args.Length is < 1 or > 4 || line && args.Length != 2)
            throw new FormatException("图表需要点列，或长度相同的横纵坐标列表。");
        var list = RequireList(Evaluate(args[0]));
        bool pointList = list.All(value => value.Kind == GeometryKind.Point);
        GeoVector[] points;
        if (pointList && !line)
            points = list.Select(Point).ToArray();
        else
        {
            if (args.Length < 2) throw new FormatException("请选择两个坐标列表。");
            var heights = RequireList(Evaluate(args[1]));
            if (list.Count != heights.Count) throw new FormatException("横纵坐标列表长度必须相同。");
            points = list.Zip(heights, (x, y) => new GeoVector(ScalarNumber(x), ScalarNumber(y))).ToArray();
        }
        if (points.Length == 0 || points.Any(point => point.Z != 0))
            throw new FormatException("图表需要非空的二维点列。");
        int orientation = pointList ? 1 : 2;
        bool join = step && args.Length > orientation && Condition(args[orientation]);
        int style = step && args.Length > orientation + 1 ? (int)N(args[orientation + 1]) : 1;
        if (args.Length > orientation + (step ? 2 : 1)) throw new FormatException("图表参数过多。");
        GeoVector[] Step(GeoVector first, GeoVector second)
            => join ? [first, new(second.X, first.Y), second] : [first, new(second.X, first.Y)];
        var paths = line ? new[] { points } : step
            ? points.Zip(points.Skip(1)).SelectMany(pair => Step(pair.First, pair.Second)).Append(points[^1]).Chunk(2)
                .Select(path => path.ToArray()).ToArray()
            : points.Select(point => new[]
                { pointList && style < 0 ? new GeoVector(point.X, 0) : new GeoVector(point.X, 0), point }).ToArray();
        return new() { Kind = GeometryKind.Curve, Paths = paths, Display = line ? "折线图" : Loc.T("modules.geometry.coreLabels.stickChart") };
    }
}
