using InkCanvas.AnalyticGeometry.Algebra;

namespace InkCanvas.AnalyticGeometry.Construction;

internal sealed partial class GeometryEvaluator
{
    private GeometryValue DistributionCommand(string command, string[] args)
    {
        bool inverse = command.StartsWith("inverse", StringComparison.Ordinal);
        string name = inverse ? command[7..] : command;
        if (inverse && name is "binomial" or "beta") name += "dist";
        if (command == "gamma" && args.Length <= 2) return null;
        if (!ProbabilityDistribution.TryGetDefinition(name, out var definition)) return null;
        int parameters = definition.Parameters.Length;
        if (inverse && args.Length != parameters + 1) throw new FormatException("需要分布参数和概率。");
        if (args.Length < parameters || args.Length > parameters + 2) throw new FormatException("分布指令参数数量无效。");
        var distribution = ProbabilityDistribution.Create(definition, args.Take(parameters).Select(N).ToArray());
        if (inverse) return GeometryValue.Scalar(distribution.Quantile(N(args[^1])));
        var trailing = args[parameters..];
        if (trailing.Length == 0 || trailing[0] == "x" || trailing.Length == 1 && ReadBoolean(trailing[0], out _))
        {
            bool cumulative = ReadBoolean(trailing.LastOrDefault(), out bool flag) && flag;
            var (start, end) = distribution.PlotRange();
            if (distribution.IsDiscrete)
            {
                if (end - start > 4096) throw new FormatException("离散分布图覆盖的取值过多。");
                var bars = new List<GeoVector[]>();
                for (double x = start; x <= end; x++)
                {
                    Sample();
                    double y = cumulative ? distribution.Cumulative(x) : distribution.Density(x);
                    bars.Add(cumulative ? [new(x, y), new(x + 1, y)] :
                        [new(x - .45, 0), new(x - .45, y), new(x + .45, y), new(x + .45, 0)]);
                }
                return new() { Kind = GeometryKind.Curve, Paths = bars, Display = definition.Label };
            }
            var curve = new List<GeoVector>();
            for (int index = 0; index <= _curveSamples; index++)
            {
                Sample();
                double x = start + (end - start) * index / _curveSamples;
                double y = cumulative ? distribution.Cumulative(x) : distribution.Density(x);
                if (double.IsFinite(y)) curve.Add(new(x, y));
            }
            return new() { Kind = GeometryKind.Curve, Paths = [curve.ToArray()], Display = definition.Label };
        }
        if (distribution.IsDiscrete && trailing.Length == 1 && trailing[0].Split("..", StringSplitOptions.None) is [var first, var last])
        {
            double lower = N(first), upper = N(last);
            if (lower != Math.Truncate(lower) || upper != Math.Truncate(upper))
                throw new FormatException("离散区间端点须为整数。");
            return GeometryValue.Scalar(distribution.Interval(lower, upper));
        }
        var value = Evaluate(trailing[0]);
        if (distribution.IsDiscrete && trailing.Length == 1 && value.Kind == GeometryKind.List)
            return GeometryValue.Scalar(value.Items.Sum(item => distribution.Density(ScalarNumber(item))));
        double at = ScalarNumber(value);
        if (trailing.Length == 1) return GeometryValue.Scalar(distribution.Cumulative(at));
        if (ReadBoolean(trailing[1], out bool useCumulative))
            return GeometryValue.Scalar(useCumulative ? distribution.Cumulative(at) : distribution.Density(at));
        return GeometryValue.Scalar(distribution.Interval(at, N(trailing[1])));

        bool ReadBoolean(string text, out bool result)
        {
            if (bool.TryParse(text, out result)) return true;
            if (text is not null && values.TryGetValue(text, out var obj) && obj is { Defined: true, Kind: GeometryKind.Boolean })
            {
                result = obj.Number != 0;
                return true;
            }
            return false;
        }
    }

    private GeometryValue BinomialMinimumTrials(string[] args)
    {
        if (args.Length != 3) throw new FormatException("需要累计概率、成功概率和成功次数。");
        double cumulative = N(args[0]), probability = N(args[1]), successes = N(args[2]);
        if (cumulative is < 0 or > 1 || probability is < 0 or > 1
            || successes is < 0 or > 1_000_000 || successes != Math.Truncate(successes))
            throw new FormatException("概率须在 0 到 1 之间，成功次数须为 0 至 100 万的整数。");
        if (cumulative == 1) return GeometryValue.Scalar(0);
        if (probability == 1) return GeometryValue.Scalar(successes + 1);
        if (probability == 0 || cumulative == 0)
            throw new FormatException("需要无穷次试验才能满足该累计概率。");

        const int maximum = 1_000_000_000;
        int lower = (int)successes, upper = lower + 1;
        while (MathNet.Numerics.Distributions.Binomial.CDF(probability, upper, successes) > cumulative)
        {
            token.ThrowIfCancellationRequested();
            if (upper >= maximum) throw new FormatException("最少试验次数超过 10 亿。");
            lower = upper;
            upper = Math.Min(maximum, upper * 2);
        }
        while (upper - lower > 1)
        {
            int middle = lower + (upper - lower) / 2;
            if (MathNet.Numerics.Distributions.Binomial.CDF(probability, middle, successes) <= cumulative) upper = middle;
            else lower = middle;
        }
        return GeometryValue.Scalar(upper);
    }

    private static double ScalarNumber(GeometryValue value) =>
        value.Kind == GeometryKind.Scalar && double.IsFinite(value.Number) ? value.Number : throw new FormatException("需要有限数值。");
}
