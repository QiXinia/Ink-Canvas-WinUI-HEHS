using MathNet.Numerics.Statistics;
using InkCanvas.AnalyticGeometry.Algebra;
using System.Text.RegularExpressions;

namespace InkCanvas.AnalyticGeometry.Construction;

internal sealed partial class GeometryEvaluator
{
    private GeometryValue DataStatistic(string command, string[] args) => command switch
    {
        "countif" or "keepif" when args.Length is 2 or 3 => FilterValues(command, args),
        "frequency" when args.Length is 1 or 2 => Frequencies(args),
        "covariance" or "correlationcoefficient" or "spearman" or "sxx" or "syy" or "sxy"
            or "sigmaxx" or "sigmayy" or "sigmaxy" or "meanx" or "meany" or "sdx" or "sdy" or "samplesdx" or "samplesdy"
            when args.Length is 1 or 2 => PairedStatistic(command, args),
        "mad" or "mode" or "percentile" => UnivariateStatistic(command, args),
        "fitexp" or "fitgrowth" or "fitlog" or "fitpow" when args.Length == 1 => TransformedRegression(command, args[0]),
        "residualplot" or "rsquare" or "sumsquarederrors" when args.Length == 2 => Residuals(command, args),
        _ => null,
    };

    private GeometryValue TransformedRegression(string command, string expression)
    {
        var data = RequireList(Evaluate(expression)).Select(Point).ToArray();
        bool logX = command is "fitlog" or "fitpow";
        bool logY = command is "fitexp" or "fitgrowth" or "fitpow";
        if (data.Length < 2 || data.Any(point => logX && point.X <= 0 || logY && point.Y <= 0))
            throw new FormatException("对数变换所用的坐标须为正数，且至少需要两个点。");
        var x = data.Select(point => logX ? Math.Log(point.X) : point.X).ToArray();
        var y = data.Select(point => logY ? Math.Log(point.Y) : point.Y).ToArray();
        if (x.Distinct().Count() < 2) throw new FormatException("拟合需要不同的横坐标。");
        var (intercept, slope) = MathNet.Numerics.Fit.Line(x, y);
        double amplitude = logY ? Math.Exp(intercept) : intercept;
        double parameter = command == "fitgrowth" ? Math.Exp(slope) : slope;
        if (!double.IsFinite(amplitude) || !double.IsFinite(parameter)) throw new FormatException("无法得到有限的拟合系数。");
        string a = ComputerAlgebra.Number(amplitude), b = ComputerAlgebra.Number(parameter);
        return Function(command switch
        {
            "fitlog" => $"({a})+({b})*ln(x)",
            "fitpow" => $"({a})*x^({b})",
            "fitgrowth" => $"({a})*({b})^x",
            _ => $"({a})*exp(({b})*x)",
        });
    }

    private GeometryValue Residuals(string command, string[] args)
    {
        var data = RequireList(Evaluate(args[0])).Select(Point).ToArray();
        var curve = Evaluate(args[1]);
        Func<double, double> function = curve.Kind == GeometryKind.Line && curve.Direction.X != 0
            ? x => curve.Origin.Y + (x - curve.Origin.X) * (curve.Direction.Y / curve.Direction.X)
            : CompileFunction(curve);
        var residuals = new GeoVector[data.Length];
        for (int index = 0; index < data.Length; index++)
        {
            Sample();
            var point = data[index];
            residuals[index] = new(point.X, point.Y - function(point.X));
            if (!residuals[index].Finite) throw new FormatException("函数在样本的横坐标处须有有限值。");
        }
        if (command == "residualplot") return Collection(residuals.Select(GeometryValue.Point));
        double squared = residuals.Sum(point => point.Y * point.Y);
        if (command == "sumsquarederrors") return GeometryValue.Scalar(squared);
        double mean = data.Average(point => point.Y);
        double variance = data.Sum(point => Math.Pow(point.Y - mean, 2));
        if (variance == 0) throw new FormatException("决定系数需要不同的观测值。");
        return GeometryValue.Scalar(1 - squared / variance);
    }

    private GeometryValue FilterValues(string command, string[] args)
    {
        var items = RequireList(Evaluate(args[^1]));
        string variable = args.Length == 3 ? args[1] : "x";
        if (!MathSyntax.Identifier(variable)) throw new FormatException("条件变量必须是有效名称。");
        var environment = new Dictionary<string, GeometryValue>(values, StringComparer.Ordinal);
        var evaluator = new GeometryEvaluator(view, environment, token, _curveSamples);
        var accepted = new List<GeometryValue>();
        var textEquals = new Regex("^" + Regex.Escape(variable) + @"\s*(==|!=|≠)\s*(.*)$", RegexOptions.CultureInvariant);
        foreach (var value in items)
        {
            Sample();
            environment[variable] = value;
            if (value.Kind == GeometryKind.Text)
            {
                var comparison = textEquals.Match(args[0]);
                if (!comparison.Success || evaluator.Evaluate(comparison.Groups[2].Value) is not { Kind: GeometryKind.Text } expected)
                    throw new FormatException("文本条件需要与文本比较是否相等。");
                if ((value.Display == expected.Display) == (comparison.Groups[1].Value == "==")) accepted.Add(value);
            }
            else if (evaluator.Condition(args[0])) accepted.Add(value);
        }
        return command == "countif" ? GeometryValue.Scalar(accepted.Count) : Collection(accepted);
    }

    private GeometryValue Frequencies(string[] args)
    {
        var first = Evaluate(args[0]);
        bool cumulative = args.Length == 2 && first.Kind == GeometryKind.Boolean && first.Number != 0;
        var list = RequireList(args.Length == 2 && first.Kind == GeometryKind.Boolean ? Evaluate(args[1]) : first);
        if (list.Count == 0) return Collection([]);
        if (args.Length == 2 && first.Kind != GeometryKind.Boolean)
        {
            var boundaries = list.Select(ScalarNumber).ToArray();
            var data = RequireList(Evaluate(args[1])).Select(ScalarNumber);
            if (boundaries.Length is < 2 or > 4097 || boundaries.Zip(boundaries.Skip(1)).Any(pair => pair.First >= pair.Second))
                throw new FormatException("分组边界须严格递增，且最多支持 4096 组。");
            var frequencies = new double[boundaries.Length - 1];
            foreach (double value in data)
            {
                Sample();
                if (value < boundaries[0] || value > boundaries[^1]) continue;
                int index = Array.BinarySearch(boundaries, value);
                frequencies[index < 0 ? ~index - 1 : Math.Min(index, frequencies.Length - 1)]++;
            }
            return Collection(frequencies.Select(GeometryValue.Scalar));
        }
        if (list.Any(value => value.Kind != list[0].Kind || value.Kind is not (GeometryKind.Scalar or GeometryKind.Text)))
            throw new FormatException("频数需要同类型的文本或数值。");
        var counts = list.Order(Comparer<GeometryValue>.Create(CompareListValues))
            .GroupBy(value => (value.Number, Text: value.Kind == GeometryKind.Text ? value.Display : "")).Select(group => (double)group.Count());
        double total = 0;
        return Collection(counts.Select(count => GeometryValue.Scalar(cumulative ? total += count : count)));
    }

    private GeometryValue PairedStatistic(string command, string[] args)
    {
        var input = RequireList(Evaluate(args[0]));
        double[] x, y;
        if (args.Length == 1)
        {
            var points = input.Select(Point).ToArray();
            x = points.Select(point => point.X).ToArray();
            y = points.Select(point => point.Y).ToArray();
        }
        else
        {
            x = input.Select(ScalarNumber).ToArray();
            y = RequireList(Evaluate(args[1])).Select(ScalarNumber).ToArray();
        }
        if (x.Length == 0 || x.Length != y.Length) throw new FormatException("需要非空的等长成对数据。");
        double meanX = x.Average(), meanY = y.Average();
        double value = command switch
        {
            "covariance" => x.PopulationCovariance(y),
            "correlationcoefficient" => Correlation.Pearson(x, y),
            "spearman" => Correlation.Spearman(x, y),
            "sxx" => x.Sum(item => Math.Pow(item - meanX, 2)),
            "syy" => y.Sum(item => Math.Pow(item - meanY, 2)),
            "sxy" => x.Zip(y).Sum(pair => (pair.First - meanX) * (pair.Second - meanY)),
            "sigmaxx" => x.Sum(item => item * item),
            "sigmayy" => y.Sum(item => item * item),
            "sigmaxy" => x.Zip(y).Sum(pair => pair.First * pair.Second),
            "meanx" => meanX,
            "meany" => meanY,
            "sdx" => x.PopulationStandardDeviation(),
            "sdy" => y.PopulationStandardDeviation(),
            "samplesdx" => x.StandardDeviation(),
            _ => y.StandardDeviation(),
        };
        if (!double.IsFinite(value)) throw new FormatException("当前样本无法计算此统计量。");
        return GeometryValue.Scalar(value);
    }

    private GeometryValue UnivariateStatistic(string command, string[] args)
    {
        if (command == "percentile" ? args.Length is not (2 or 3) : args.Length != 1)
            throw new FormatException("统计指令参数数量无效。");
        var data = RequireList(Evaluate(args[0])).Select(ScalarNumber).ToArray();
        if (data.Length == 0) throw new FormatException("统计指令需要非空数据。");
        if (command == "mad")
        {
            double mean = data.Average();
            return GeometryValue.Scalar(data.Average(value => Math.Abs(value - mean)));
        }
        if (command == "mode")
        {
            var counts = data.GroupBy(value => value).Select(group => (Value: group.Key, Count: group.Count())).ToArray();
            int maxCount = counts.Max(item => item.Count);
            return Collection(counts.Where(item => item.Count > 1 && item.Count == maxCount)
                .OrderBy(item => item.Value).Select(item => GeometryValue.Scalar(item.Value)));
        }
        double fraction = N(args[^1]);
        if (fraction is <= 0 or > 1) throw new FormatException("分位须大于 0 且不超过 1。");
        var frequencies = args.Length == 3 ? RequireList(Evaluate(args[1])).Select(ScalarNumber).ToArray()
            : Enumerable.Repeat(1d, data.Length).ToArray();
        double size = frequencies.Sum();
        if (frequencies.Length != data.Length || frequencies.Any(value => value < 0 || value != Math.Truncate(value))
            || !double.IsFinite(size) || size == 0 || size > 9e15)
            throw new FormatException("需要等长的非负整数频数列表及正的总频数。");
        double position = Math.Clamp((size + 1) * fraction, 1, size);
        double leftRank = Math.Floor(position), rightRank = Math.Ceiling(position);
        double? left = null;
        double cumulative = 0;
        foreach (var (value, frequency) in data.Zip(frequencies).OrderBy(pair => pair.First))
        {
            cumulative += frequency;
            if (cumulative >= leftRank) left ??= value;
            if (cumulative >= rightRank) return GeometryValue.Scalar(left.Value + (value - left.Value) * (position - leftRank));
        }
        throw new FormatException("分位数未定义。");
    }
}
