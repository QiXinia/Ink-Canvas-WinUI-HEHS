using InkCanvas.AnalyticGeometry.Algebra;
using InkCanvas.Core.Localization;
using MathNet.Numerics;
using MathNet.Numerics.Statistics;

namespace InkCanvas.AnalyticGeometry.Construction;

internal sealed partial class GeometryEvaluator
{
    private GeometryValue StatisticsChart(string command, string[] args)
    {
        GeometryValue G(int index) => Evaluate(args[index]);
        double D(int index) => N(args[index]);
        double[] Numbers(int index) => RequireList(G(index)).Select(ScalarNumber).ToArray();
        return command switch
        {
            "histogram" or "histogramright" or "frequencypolygon" => Histogram(command, args),
            "barchart" when args.Length is 2 or 3 => BarChart(G(0), G(1), args.Length == 3 ? G(2) : null),
            "dotplot" when args.Length == 1 => DotPlot(G(0)),
            "boxplot" when args.Length is 3 or 4 or 5 or 7 => BoxPlot(args),
            "fitpoly" when args.Length == 2 => PolynomialFit(G(0), D(1)),
            "fitlinex" when args.Length == 1 => FitLine(G(0), regressX: true),
            "geometricmean" when args.Length == 1 => GeometryValue.Scalar(Numbers(0).GeometricMean()),
            "harmonicmean" when args.Length == 1 => GeometryValue.Scalar(Numbers(0).HarmonicMean()),
            "rootmeansquare" when args.Length == 1 => GeometryValue.Scalar(Numbers(0).RootMeanSquare()),
            "quartile1" when args.Length == 1 => GeometryValue.Scalar(Quartile(Numbers(0), upper: false)),
            "quartile3" when args.Length == 1 => GeometryValue.Scalar(Quartile(Numbers(0), upper: true)),
            _ => null,
        };
    }

    private GeometryValue Histogram(string command, string[] args)
    {
        if (args.Length is < 2 or > 5) throw new FormatException("需要分组边界和频数或原始数据。");
        var first = Evaluate(args[0]);
        bool leadingFlag = TryBoolean(first, args[0], out bool cumulative);
        int start = leadingFlag ? 1 : 0;
        if (args.Length - start is < 2 or > 4 || leadingFlag && args.Length < 4)
            throw new FormatException("直方图参数数量不正确。");
        var boundaries = RequireList(leadingFlag ? Evaluate(args[1]) : first).Select(ScalarNumber).ToArray();
        int count = boundaries.Length - 1;
        if (count < 1 || count > 4096 || boundaries.Zip(boundaries.Skip(1)).Any(pair => pair.First >= pair.Second))
            throw new FormatException("分组边界须严格递增，且最多支持 4096 组。");
        var data = RequireList(Evaluate(args[start + 1])).Select(ScalarNumber).ToArray();
        var heights = new double[count];
        if (args.Length - start == 2)
        {
            if (data.Length != count) throw new FormatException("组高数量须等于分组数。");
            heights = data;
        }
        else
        {
            string useDensity = args[start + 2];
            if (!TryBoolean(Evaluate(useDensity), useDensity, out bool density))
                throw new FormatException("密度选项需要布尔值。");
            double factor = args.Length - start == 4 ? N(args[start + 3]) : 1;
            bool rightInclusive = command == "histogramright";
            foreach (double item in data)
            {
                Sample();
                if (item < boundaries[0] || item > boundaries[^1]) throw new FormatException("数据超出分组边界。");
                int index = Array.BinarySearch(boundaries, item);
                int bucket = index < 0 ? ~index - 1 : index - (rightInclusive ? 1 : 0);
                heights[Math.Clamp(bucket, 0, count - 1)]++;
            }
            for (int index = 0; index < count; index++)
            {
                if (cumulative && index > 0) heights[index] += heights[index - 1];
            }
            if (density)
                for (int index = 0; index < count; index++)
                    heights[index] *= factor / (boundaries[index + 1] - boundaries[index]);
        }
        if (command == "frequencypolygon")
            return new() { Kind = GeometryKind.Curve, Display = Loc.T("modules.geometry.coreLabels.frequencyPolygon"), Paths =
                [Enumerable.Range(0, count).Select(i => new GeoVector(boundaries[i] / 2 + boundaries[i + 1] / 2, heights[i])).ToArray()] };
        return Bars(boundaries[..^1], boundaries[1..], heights, Loc.T("modules.geometry.coreLabels.histogram"));
    }

    private static GeometryValue BarChart(GeometryValue first, GeometryValue second, GeometryValue third)
    {
        if (first.Kind == GeometryKind.Scalar && second.Kind == GeometryKind.Scalar && third is { Kind: GeometryKind.List })
        {
            double start = ScalarNumber(first), end = ScalarNumber(second);
            var bars = RequireList(third).Select(ScalarNumber).ToArray();
            if (end <= start || bars.Length == 0) throw new FormatException("需要递增的区间和非空组高列表。");
            double step = (end - start) / bars.Length;
            return Bars(Enumerable.Range(0, bars.Length).Select(index => start + index * step).ToArray(),
                Enumerable.Range(1, bars.Length).Select(index => start + index * step).ToArray(), bars, Loc.T("modules.geometry.coreLabels.barChart"));
        }
        var values = RequireList(first);
        double[] positions, heights;
        double width;
        if (second.Kind == GeometryKind.List)
        {
            positions = values.Select(ScalarNumber).ToArray();
            heights = RequireList(second).Select(ScalarNumber).ToArray();
            if (positions.Length == 0 || positions.Length != heights.Length || positions.Zip(positions.Skip(1)).Any(pair => pair.First >= pair.Second))
                throw new FormatException("组位置须递增，且与频数等长。");
            width = third is not null ? ScalarNumber(third) : positions.Zip(positions.Skip(1)).Select(pair => pair.Second - pair.First).DefaultIfEmpty(1).Min();
        }
        else
        {
            var groups = values.Select(ScalarNumber).GroupBy(value => value).OrderBy(group => group.Key).ToArray();
            double scale = third is not null ? ScalarNumber(third) : 1;
            positions = groups.Select(group => group.Key).ToArray();
            heights = groups.Select(group => group.Count() * scale).ToArray();
            width = ScalarNumber(second);
        }
        if (width < 0) throw new FormatException("柱宽须为非负数。");
        return Bars(positions.Select(value => value - width / 2).ToArray(),
            positions.Select(value => value + width / 2).ToArray(), heights, Loc.T("modules.geometry.coreLabels.barChart"));
    }

    private static GeometryValue Bars(double[] left, double[] right, double[] heights, string label)
    {
        if (heights.Length is < 1 or > 4096) throw new FormatException("需要 1 到 4096 组数据。");
        var paths = new List<GeoVector[]>(heights.Length);
        var faces = new List<GeoTriangle>(heights.Length * 2);
        double area = 0;
        for (int index = 0; index < heights.Length; index++)
        {
            double height = heights[index];
            if (!double.IsFinite(height + left[index] + right[index])) throw new FormatException("图表数据须为有限数值。");
            var a = new GeoVector(left[index], 0);
            var b = new GeoVector(left[index], height);
            var c = new GeoVector(right[index], height);
            var d = new GeoVector(right[index], 0);
            paths.Add(a == d || height == 0 ? [a, height == 0 ? d : b] : [a, b, c, d, a]);
            if (a == d || height == 0) continue;
            faces.Add(new(a, d, c));
            faces.Add(new(a, c, b));
            area += (right[index] - left[index]) * height;
        }
        return new() { Kind = GeometryKind.Region, Display = $"{label} · {area:G8}", Number = area, Paths = paths, Faces = faces };
    }

    private static GeometryValue DotPlot(GeometryValue data)
    {
        var items = RequireList(data);
        if (items.Count == 0) return Collection([]);
        if (items.All(value => value.Kind == GeometryKind.Text))
            return Collection(items.GroupBy(value => value.Display, StringComparer.Ordinal).OrderBy(group => group.Key, StringComparer.Ordinal)
                .SelectMany((group, index) => group.Select((_, height) => GeometryValue.Point(new(index + 1, height + 1)))));
        return Collection(items.Select(ScalarNumber).GroupBy(value => value).OrderBy(group => group.Key)
            .SelectMany(group => group.Select((_, height) => GeometryValue.Point(new(group.Key, height + 1)))));
    }

    private GeometryValue BoxPlot(string[] args)
    {
        double offset = N(args[0]), scale = N(args[1]);
        if (scale <= 0) throw new FormatException("箱线图高度须为正数。");
        double[] statistics, outliers = [];
        if (args.Length == 7) statistics = args.Skip(2).Select(N).ToArray();
        else
        {
            var data = RequireList(Evaluate(args[2])).Select(ScalarNumber).ToArray();
            if (args.Length == 5)
            {
                var counts = RequireList(Evaluate(args[3])).Select(ScalarNumber).ToArray();
                if (data.Length != counts.Length || counts.Any(count => count < 0 || count != Math.Truncate(count)) || counts.Sum() > 50_000)
                    throw new FormatException("频数须为非负整数，且总数不能超过 50000。");
                data = data.Zip(counts).SelectMany(pair => Enumerable.Repeat(pair.First, (int)pair.Second)).ToArray();
            }
            if (data.Length < 2) throw new FormatException("箱线图需要至少两个数据。");
            double lower = Quartile(data, false), upper = Quartile(data, true);
            double median = data.Median();
            if (args.Length > 3)
            {
                if (!TryBoolean(Evaluate(args[^1]), args[^1], out bool mark)) throw new FormatException("离群值选项需要布尔值。");
                if (mark)
                {
                    double fence = 1.5 * (upper - lower);
                    outliers = data.Where(value => value < lower - fence || value > upper + fence).ToArray();
                    data = data.Where(value => value >= lower - fence && value <= upper + fence).ToArray();
                }
            }
            statistics = [data.Min(), lower, median, upper, data.Max()];
        }
        var (min, q1, mid, q3, max) = (statistics[0], statistics[1], statistics[2], statistics[3], statistics[4]);
        if (min > q1 || q1 > mid || mid > q3 || q3 > max) throw new FormatException("五数概括须按升序排列。");
        double bottom = offset - scale, top = offset + scale;
        return new() { Kind = GeometryKind.Curve, Number = mid, Display = Loc.T("modules.geometry.coreLabels.boxPlotMedian", mid.ToString("G8", System.Globalization.CultureInfo.CurrentCulture)),
            Paths = [[new(min, offset), new(q1, offset)], [new(q3, offset), new(max, offset)],
                [new(min, bottom), new(min, top)], [new(max, bottom), new(max, top)], [new(mid, bottom), new(mid, top)],
                [new(q1, bottom), new(q1, top), new(q3, top), new(q3, bottom), new(q1, bottom)]],
            Points = outliers.Select(x => new GeoVector(x, offset)).ToArray(),
        };
    }

    private GeometryValue PolynomialFit(GeometryValue data, double degree)
    {
        var points = RequireList(data).Select(Point).ToArray();
        if (degree < 0 || degree > 20 || degree != Math.Truncate(degree) || points.Select(point => point.X).Distinct().Count() <= degree)
            throw new FormatException("多项式阶数须为 0 到 20 的整数，且不同横坐标的数量须大于阶数。");
        double center = points.Average(point => point.X);
        double scale = points.Max(point => Math.Abs(point.X - center));
        if (scale == 0) return Function(ComputerAlgebra.Number(points.Average(point => point.Y)));
        var coefficients = Fit.Polynomial(points.Select(point => (point.X - center) / scale).ToArray(), points.Select(point => point.Y).ToArray(), (int)degree);
        if (coefficients.Any(value => !double.IsFinite(value))) throw new FormatException("多项式拟合无法求解。");
        string variable = $"((x-({ComputerAlgebra.Number(center)}))/{ComputerAlgebra.Number(scale)})";
        string expression = string.Join("+", coefficients.Select((coefficient, index) => $"({ComputerAlgebra.Number(coefficient)})*{variable}^{index}"));
        return Function(expression);
    }

    private static double Quartile(double[] source, bool upper)
    {
        if (source.Length < 2) throw new FormatException("四分位数需要至少两个数据。");
        Array.Sort(source);
        int count = source.Length / 2;
        int first = upper ? source.Length - count : 0;
        return source[first + (count - 1) / 2] / 2 + source[first + count / 2] / 2;
    }

    private static bool TryBoolean(GeometryValue value, string expression, out bool flag)
    {
        if (bool.TryParse(expression, out flag)) return true;
        flag = value.Number != 0;
        return value.Kind == GeometryKind.Boolean;
    }
}
