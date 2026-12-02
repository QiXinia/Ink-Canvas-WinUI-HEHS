using MathNet.Numerics;
using MathNet.Numerics.Distributions;
using MathNet.Numerics.Statistics;

namespace InkCanvas.AnalyticGeometry.Construction;

internal sealed partial class GeometryEvaluator
{
    private readonly record struct SampleSummary(double Mean, double Deviation, double Size)
    {
        public double ErrorVariance => Deviation * Deviation / Size;
    }

    private GeometryValue Inference(string command, string[] args)
    {
        if (command is not ("ttest" or "ttest2" or "ttestpaired" or "tmeanestimate" or "tmean2estimate"
            or "zmeantest" or "zmean2test" or "zmeanestimate" or "zmean2estimate" or "zproportiontest"
            or "zproportion2test" or "zproportionestimate" or "zproportion2estimate" or "chisquaredtest" or "anova")) return null;
        double Nth(int index) => N(args[index]);
        GeometryValue G(int index) => Evaluate(args[index]);
        double[] Data(int index) => RequireList(G(index)).Select(ScalarNumber).ToArray();
        static GeometryValue Pair(double a, double b)
        {
            if (!double.IsFinite(a) || !double.IsFinite(b)) throw new FormatException("统计量未定义。");
            return Collection([GeometryValue.Scalar(a), GeometryValue.Scalar(b)]);
        }
        if (command == "chisquaredtest")
        {
            if (args.Length is < 1 or > 3) throw new FormatException("请输入观测频数及可选的期望频数和自由度。");
            double[][] Matrix(int index)
            {
                var list = RequireList(G(index));
                return list.Count > 0 && list[0].Kind == GeometryKind.List
                    ? list.Select(row => RequireList(row).Select(ScalarNumber).ToArray()).ToArray()
                    : [list.Select(ScalarNumber).ToArray()];
            }
            var observed = Matrix(0);
            int rows = observed.Length, cols = observed[0].Length;
            if (cols < 2 || observed.Any(row => row.Length != cols || row.Any(value => value < 0)))
                throw new FormatException("观测频数须为非负的数值列表或矩阵。");
            double[][] expected;
            if (args.Length >= 2) expected = Matrix(1);
            else
            {
                if (rows < 2) throw new FormatException("独立性检验至少需要两行和两列。");
                var sums = observed.Select(row => row.Sum()).ToArray();
                var totals = Enumerable.Range(0, cols).Select(col => observed.Sum(row => row[col])).ToArray();
                double total = sums.Sum();
                expected = sums.Select(sum => totals.Select(column => sum / total * column).ToArray()).ToArray();
            }
            if (expected.Length != rows || expected.Any(row => row.Length != cols || row.Any(value => !(value > 0))))
                throw new FormatException("期望频数须为正数，且与观测频数的形状一致。");
            double statistic = observed.Zip(expected).Sum(pair => pair.First.Zip(pair.Second).Sum(values =>
                (values.First - values.Second) * (values.First - values.Second) / values.Second));
            double degrees = args.Length == 3 ? Count(Nth(2), 1) : Math.Max(1, rows - 1) * (cols - 1);
            return Pair(SpecialFunctions.GammaUpperRegularized(degrees / 2, statistic / 2), statistic);
        }
        if (command == "anova")
        {
            if (args.Length < 2) throw new FormatException("方差分析至少需要两组样本。");
            var groups = Enumerable.Range(0, args.Length).Select(index => Summarize(Data(index))).ToArray();
            double count = groups.Sum(group => group.Size);
            double mean = groups.Sum(group => group.Size * group.Mean) / count;
            double between = groups.Sum(group => group.Size * Math.Pow(group.Mean - mean, 2));
            double within = groups.Sum(group => (group.Size - 1) * group.Deviation * group.Deviation);
            double firstDf = groups.Length - 1, secondDf = count - groups.Length;
            double ratio = (between / firstDf) / (within / secondDf);
            return Pair(SpecialFunctions.BetaRegularized(secondDf / 2, firstDf / 2, secondDf / (secondDf + firstDf * ratio)), ratio);
        }

        bool estimate = command.EndsWith("estimate", StringComparison.Ordinal);
        bool student = command[0] == 't';
        bool doubleSample = command.Contains('2');
        bool proportion = command.Contains("proportion", StringComparison.Ordinal);
        double location, variance, nullValue = 0, degreesOfFreedom = double.PositiveInfinity;
        int optionIndex;
        if (proportion)
        {
            if (args.Length != (doubleSample ? 5 : estimate ? 3 : 4)) throw InvalidArguments();
            double first = Proportion(Nth(0)), size = Count(Nth(1), 1);
            if (!doubleSample)
            {
                location = first;
                nullValue = estimate ? 0 : Proportion(Nth(2));
                double parameter = estimate ? first : nullValue;
                variance = Variance(parameter, size);
            }
            else
            {
                double second = Proportion(Nth(2)), secondSize = Count(Nth(3), 1);
                location = first - second;
                double common = (first * size + second * secondSize) / (size + secondSize);
                variance = estimate ? Variance(first, size) + Variance(second, secondSize)
                    : Variance(common, size) + Variance(common, secondSize);
            }
            optionIndex = args.Length - 1;
        }
        else if (command == "ttestpaired")
        {
            if (args.Length != 3) throw InvalidArguments();
            var first = Data(0); var second = Data(1);
            if (first.Length != second.Length) throw new FormatException("配对样本须等长。");
            var paired = Summarize(first.Zip(second).Select(value => value.First - value.Second).ToArray());
            (location, variance, degreesOfFreedom, optionIndex) = (paired.Mean, paired.ErrorVariance, paired.Size - 1, 2);
        }
        else if (doubleSample)
        {
            optionIndex = args.Length - (student ? 2 : 1);
            SampleSummary first, second;
            if (optionIndex == 6)
            {
                first = SummaryAt(0);
                second = SummaryAt(3);
            }
            else if (student && optionIndex == 2)
            {
                first = Summarize(Data(0)); second = Summarize(Data(1));
            }
            else if (!student && optionIndex == 4)
            {
                first = WithPopulationDeviation(0, estimate ? 2 : 1);
                second = WithPopulationDeviation(estimate ? 1 : 2, 3);
            }
            else throw InvalidArguments();
            location = first.Mean - second.Mean;
            variance = first.ErrorVariance + second.ErrorVariance;
            if (student)
            {
                bool pooled;
                if (!bool.TryParse(args[^1], out pooled))
                {
                    var value = G(args.Length - 1);
                    if (value.Kind != GeometryKind.Boolean) throw new FormatException("合并方差选项需要布尔值。");
                    pooled = value.Number != 0;
                }
                if (pooled)
                {
                    degreesOfFreedom = first.Size + second.Size - 2;
                    double combined = ((first.Size - 1) * Math.Pow(first.Deviation, 2)
                        + (second.Size - 1) * Math.Pow(second.Deviation, 2)) / degreesOfFreedom;
                    variance = combined * (1 / first.Size + 1 / second.Size);
                }
                else degreesOfFreedom = variance * variance / (Math.Pow(first.ErrorVariance, 2) / (first.Size - 1)
                    + Math.Pow(second.ErrorVariance, 2) / (second.Size - 1));
            }
        }
        else
        {
            optionIndex = args.Length - 1;
            int inputCount = optionIndex - (estimate ? 0 : 1);
            var sample = inputCount switch
            {
                1 when student => Summarize(Data(0)),
                2 when !student => WithPopulationDeviation(0, 1),
                3 => SummaryAt(0),
                _ => throw InvalidArguments(),
            };
            (location, variance) = (sample.Mean, sample.ErrorVariance);
            if (student) degreesOfFreedom = sample.Size - 1;
            if (!estimate) nullValue = Nth(optionIndex - 1);
        }
        double error = Math.Sqrt(variance);
        if (!double.IsFinite(error) || !(degreesOfFreedom > 0)) throw new FormatException("样本的标准误未定义。");
        if (estimate)
        {
            double confidence = Nth(optionIndex);
            if (confidence is <= 0 or >= 1) throw new FormatException("置信水平须在 0 与 1 之间。");
            double alpha = (1 - confidence) / 2;
            double critical = student ? -StudentT.InvCDF(0, 1, degreesOfFreedom, alpha) : -Normal.InvCDF(0, 1, alpha);
            return Pair(location - critical * error, location + critical * error);
        }
        if (error == 0) throw new FormatException("标准误为零，无法计算检验统计量。");
        double testStatistic = (location - nullValue) / error;
        double Cdf(double x) => student ? StudentT.CDF(0, 1, degreesOfFreedom, x) : Normal.CDF(0, 1, x);
        var tail = G(optionIndex);
        if (tail.Kind != GeometryKind.Text) throw InvalidArguments();
        double probability = tail.Display switch
        {
            "<" => Cdf(testStatistic),
            ">" => Cdf(-testStatistic),
            "≠" or "!=" or "<>" => 2 * Cdf(-Math.Abs(testStatistic)),
            _ => throw new FormatException("备择假设须为 <、> 或 ≠。"),
        };
        return Pair(Math.Clamp(probability, 0, 1), testStatistic);

        SampleSummary SummaryAt(int index) => new(Nth(index), Deviation(Nth(index + 1)), Count(Nth(index + 2), student ? 2 : 1));
        SampleSummary WithPopulationDeviation(int dataIndex, int deviationIndex)
        {
            var data = Data(dataIndex);
            return new(data.Average(), Deviation(Nth(deviationIndex)), data.Length);
        }

        static FormatException InvalidArguments() => new("统计推断指令的参数类型或数量不正确。");
        static double Count(double size, int minimum) => size >= minimum && size == Math.Truncate(size)
            ? size : throw new FormatException("样本量或自由度须为符合范围的整数。");
        static double Deviation(double value) => value >= 0 ? value : throw new FormatException("标准差须为非负数。");
        static double Proportion(double value) => value is >= 0 and <= 1 ? value : throw new FormatException("比例须在 0 和 1 之间。");
        static double Variance(double p, double n) => p * (1 - p) / n;
        static SampleSummary Summarize(double[] values) => values.Length >= 2
            ? new(values.Average(), values.StandardDeviation(), values.Length)
            : throw new FormatException("每组样本至少需要两个数据。");
    }
}
