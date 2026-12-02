using InkCanvas.AnalyticGeometry.Algebra;

namespace InkCanvas.AnalyticGeometry.Construction;

public readonly record struct FunctionSample(double X, double Y, double Slope, double SecondDerivative)
{
    public double Curvature => SecondDerivative / Math.Pow(1 + Slope * Slope, 1.5);
}

public sealed record FunctionInterval(GeoVector Minimum, GeoVector Maximum, IReadOnlyList<double> Roots,
    double Integral, double Area, double Mean, double Length);

internal sealed partial class GeometryEvaluator
{
    internal FunctionSample[] InspectFunction(GeometryValue function, IReadOnlyList<double> arguments)
    {
        var evaluate = CompileFunction(function);
        var expression = ComputerAlgebra.Parse(function.Expression);
        var first = expression.Differentiate(function.Variable);
        var second = first.Differentiate(function.Variable);
        var slope = CompileBound(first.ToString(), (function.Variable, "x"));
        var acceleration = CompileBound(second.ToString(), (function.Variable, "x"));
        var samples = new FunctionSample[arguments.Count];
        for (int index = 0; index < samples.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            double x = arguments[index];
            try
            {
                double y = evaluate(x);
                samples[index] = !double.IsFinite(y) ? new(x, double.NaN, double.NaN, double.NaN)
                    : new(x, y, slope(x, 0, 0, 0, 0, 0), acceleration(x, 0, 0, 0, 0, 0));
            }
            catch (ArithmeticException) { samples[index] = new(x, double.NaN, double.NaN, double.NaN); }
        }
        return samples;
    }

    internal FunctionInterval InspectInterval(GeometryValue function, double minimum, double maximum)
    {
        double span = maximum - minimum;
        if (!(span > 0) || !double.IsFinite(span)) throw new FormatException("请输入有效的函数检测区间。");
        const int intervals = 1024;
        var samples = InspectFunction(function, Enumerable.Range(0, intervals + 1)
            .Select(index => index == intervals ? maximum : minimum + span * (index / (double)intervals)).ToArray());
        if (samples.Any(sample => !double.IsFinite(sample.Y)))
            throw new FormatException("区间内有未定义的函数值。");
        double integral = 0, area = 0, length = 0;
        for (int index = 0; index < samples.Length; index++)
        {
            var sample = samples[index];
            int weight = index == 0 || index == intervals ? 1 : index % 2 == 0 ? 2 : 4;
            integral += weight * sample.Y;
            area += weight * Math.Abs(sample.Y);
            length += weight * Math.Sqrt(1 + sample.Slope * sample.Slope);
        }
        double factor = span / (3 * intervals);
        var lowest = samples.MinBy(point => point.Y);
        var highest = samples.MaxBy(point => point.Y);
        var extrema = SpecialPoints(function, "extremum", minimum, maximum).Points.Concat([
            new GeoVector(lowest.X, lowest.Y), new GeoVector(highest.X, highest.Y),
        ]).ToArray();
        var roots = SpecialPoints(function, "root", minimum, maximum).Points.Select(point => point.X).ToArray();
        return new(extrema.MinBy(point => point.Y), extrema.MaxBy(point => point.Y), roots,
            integral * factor, area * factor, integral / (3 * intervals), length * factor);
    }
}
