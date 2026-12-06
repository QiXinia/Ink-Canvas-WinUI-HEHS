using MathNet.Numerics.Distributions;
using InkCanvas.Core.Localization;

namespace InkCanvas.AnalyticGeometry.Construction;

public sealed record DistributionDefinition(string Command, string Label, string[] Parameters, double[] Defaults, bool Discrete = false);

public sealed class ProbabilityDistribution
{
    public static IReadOnlyList<DistributionDefinition> Definitions =>
    [
        new("Normal", Loc.T("modules.geometry.distribution.normal"), [Loc.T("modules.geometry.distribution.meanMu"), Loc.T("modules.geometry.distribution.sdSigma")], [0, 1]),
        new("StudentT", "Student t", [Loc.T("modules.geometry.distribution.degreesOfFreedom")], [10]),
        new("ChiSquared", Loc.T("modules.geometry.distribution.chiSquare"), [Loc.T("modules.geometry.distribution.degreesOfFreedom")], [5]),
        new("FDistribution", Loc.T("modules.geometry.distribution.fDistribution"), [Loc.T("modules.geometry.distribution.numeratorDf"), Loc.T("modules.geometry.distribution.denominatorDf")], [5, 10]),
        new("Exponential", Loc.T("modules.geometry.distribution.exponential"), [Loc.T("modules.geometry.distribution.rateLambda")], [1]),
        new("Gamma", Loc.T("modules.geometry.distribution.gamma"), [Loc.T("modules.geometry.distribution.shapeAlpha"), Loc.T("modules.geometry.distribution.scaleTheta")], [2, 1]),
        new("Erlang", Loc.T("modules.geometry.distribution.erlang"), [Loc.T("modules.geometry.distribution.shapeK"), Loc.T("modules.geometry.distribution.rateLambda")], [2, 1]),
        new("BetaDist", Loc.T("modules.geometry.distribution.beta"), ["α", "β"], [2, 3]),
        new("Weibull", Loc.T("modules.geometry.distribution.weibull"), [Loc.T("modules.geometry.distribution.shapeK"), "尺度 λ"], [2, 1]),
        new("Cauchy", Loc.T("modules.geometry.distribution.cauchy"), [Loc.T("modules.geometry.distribution.location"), Loc.T("modules.geometry.distribution.scale")], [0, 1]),
        new("LogNormal", Loc.T("modules.geometry.distribution.logNormal"), [Loc.T("modules.geometry.distribution.logMeanMu"), Loc.T("modules.geometry.distribution.logSdSigma")], [0, 1]),
        new("Logistic", Loc.T("modules.geometry.distribution.logistic"), [Loc.T("modules.geometry.distribution.location"), Loc.T("modules.geometry.distribution.scale")], [0, 1]),
        new("Laplace", Loc.T("modules.geometry.distribution.laplace"), [Loc.T("modules.geometry.distribution.location"), Loc.T("modules.geometry.distribution.scale")], [0, 1]),
        new("Uniform", Loc.T("modules.geometry.distribution.continuousUniform"), [Loc.T("modules.geometry.distribution.lowerBound"), Loc.T("modules.geometry.distribution.upperBound")], [0, 1]),
        new("Triangular", Loc.T("modules.geometry.distribution.triangular"), [Loc.T("modules.geometry.distribution.lowerBound"), Loc.T("modules.geometry.distribution.upperBound"), Loc.T("modules.geometry.distribution.mode")], [0, 1, .5]),
        new("BinomialDist", Loc.T("modules.geometry.distribution.binomial"), [Loc.T("modules.geometry.distribution.trials"), Loc.T("modules.geometry.distribution.successProbability")], [10, .5], true),
        new("Poisson", Loc.T("modules.geometry.distribution.poisson"), [Loc.T("modules.geometry.distribution.meanLambda")], [4], true),
        new("Pascal", Loc.T("modules.geometry.distribution.pascal"), [Loc.T("modules.geometry.distribution.successCount"), Loc.T("modules.geometry.distribution.successProbability")], [5, .5], true),
        new("HyperGeometric", Loc.T("modules.geometry.distribution.hypergeometric"), [Loc.T("modules.geometry.distribution.populationSize"), Loc.T("modules.geometry.distribution.totalSuccesses"), Loc.T("modules.geometry.distribution.draws")], [50, 20, 10], true),
        new("Zipf", Loc.T("modules.geometry.distribution.zipf"), [Loc.T("modules.geometry.distribution.elementCount"), Loc.T("modules.geometry.distribution.exponent")], [20, 1.5], true),
        new("Bernoulli", Loc.T("modules.geometry.distribution.bernoulli"), [Loc.T("modules.geometry.distribution.successProbability")], [.5], true),
    ];

    private static Dictionary<string, DistributionDefinition> _byName;
    private static Dictionary<string, DistributionDefinition> ByName => _byName ??= Definitions.ToDictionary(
        definition => definition.Command, StringComparer.OrdinalIgnoreCase);
    private readonly IUnivariateDistribution _model;
    private IDiscreteDistribution DiscreteModel => _model as IDiscreteDistribution;
    public bool IsDiscrete => DiscreteModel is not null;
    private double Minimum => _model switch { IDiscreteDistribution discrete => discrete.Minimum, IContinuousDistribution continuous => continuous.Minimum, _ => 0 };
    private double Maximum => _model switch { IDiscreteDistribution discrete => discrete.Maximum, IContinuousDistribution continuous => continuous.Maximum, _ => 0 };

    private ProbabilityDistribution(IUnivariateDistribution model) => _model = model;

    public static bool TryGetDefinition(string command, out DistributionDefinition definition)
        => ByName.TryGetValue(command.Equals("tdistribution", StringComparison.OrdinalIgnoreCase) ? "StudentT"
            : command.Equals("inversebinomial", StringComparison.OrdinalIgnoreCase) ? "BinomialDist"
            : command.Equals("inversebeta", StringComparison.OrdinalIgnoreCase) ? "BetaDist" : command, out definition);

    public static ProbabilityDistribution Create(DistributionDefinition definition, IReadOnlyList<double> parameters)
    {
        if (parameters.Count != definition.Parameters.Length || parameters.Any(value => !double.IsFinite(value)))
            throw new FormatException("请输入有效的分布参数。");
        double a = parameters[0], b = parameters.Count > 1 ? parameters[1] : 0;
        int Integer(double value, int maximum = 100_000) => value >= 0 && value <= maximum && value == Math.Truncate(value)
            ? (int)value : throw new FormatException("计数参数须为范围内的非负整数。");
        double Positive(double value) => value > 0 ? value : throw new FormatException("尺度、速率及自由度须为正数。");
        try
        {
            IUnivariateDistribution model = definition.Command switch
            {
                "Normal" => new Normal(a, Positive(b)),
                "StudentT" => new StudentT(0, 1, Positive(a)),
                "ChiSquared" => new ChiSquared(Positive(a)),
                "FDistribution" => new FisherSnedecor(Positive(a), Positive(b)),
                "Exponential" => new Exponential(Positive(a)),
                "Gamma" => new Gamma(Positive(a), 1 / Positive(b)),
                "Erlang" => new Gamma(Integer(Positive(a)), Positive(b)),
                "BetaDist" => new Beta(Positive(a), Positive(b)),
                "Weibull" => new Weibull(Positive(a), Positive(b)),
                "Cauchy" => new Cauchy(a, Positive(b)),
                "LogNormal" => new LogNormal(a, Positive(b)),
                "Logistic" => new Logistic(a, Positive(b)),
                "Laplace" => new Laplace(a, Positive(b)),
                "Uniform" when a < b => new ContinuousUniform(a, b),
                "Triangular" when a < b => new Triangular(a, b, parameters[2]),
                "BinomialDist" => new Binomial(b, Integer(a)),
                "Poisson" => new Poisson(Positive(a)),
                "Pascal" => new NegativeBinomial(Integer(Positive(a)), Positive(b)),
                "HyperGeometric" => new Hypergeometric(Integer(Positive(a), 1_000_000), Integer(b, 1_000_000), Integer(parameters[2])),
                "Zipf" => new Zipf(Positive(b), Integer(Positive(a), 10_000)),
                "Bernoulli" => new Bernoulli(a),
                _ => throw new FormatException("分布参数超出定义域。"),
            };
            return new ProbabilityDistribution(model);
        }
        catch (ArgumentException error) { throw new FormatException("分布参数超出定义域。", error); }
    }

    public double Cumulative(double value) => value < Minimum ? 0 : value >= Maximum ? 1 : _model.CumulativeDistribution(value);
    public double Density(double value)
    {
        if (value < Minimum || value > Maximum) return 0;
        return _model is IContinuousDistribution continuous ? continuous.Density(value)
            : value == Math.Truncate(value) && value is >= int.MinValue and <= int.MaxValue ? DiscreteModel.Probability((int)value) : 0;
    }

    public double Interval(double lower, double upper)
        => lower > upper ? 0 : Math.Clamp(Cumulative(upper) - Below(lower), 0, 1);

    public double Below(double lower) => Cumulative(IsDiscrete ? Math.Ceiling(lower) - 1 : lower);

    public double Quantile(double probability)
    {
        if (probability is < 0 or > 1 || !double.IsFinite(probability)) throw new FormatException("概率须在 0 到 1 之间。");
        if (probability == 0) return Minimum;
        if (probability == 1) return Maximum;
        double mean = double.IsFinite(_model.Mean) ? _model.Mean : 0;
        double spread = double.IsFinite(_model.StdDev) ? Math.Max(1e-8, _model.StdDev) : 1;
        double width = spread * 4;
        double left = Math.Max(Minimum, mean - width), right = Math.Min(Maximum, mean + width);
        for (int step = 0; step < 64 && (Cumulative(left) > probability || Cumulative(right) < probability); step++)
        {
            width *= 2;
            left = Math.Max(Minimum, mean - width);
            right = Math.Min(Maximum, mean + width);
        }
        for (int step = 0; step < 80; step++)
        {
            double middle = left / 2 + right / 2;
            if (IsDiscrete) middle = Math.Floor(middle);
            if (middle <= left || middle >= right) break;
            if (Cumulative(middle) >= probability) right = middle;
            else left = middle;
        }
        if (!IsDiscrete) return right;
        double first = Math.Max(Minimum, Math.Floor(left));
        return Cumulative(first) >= probability ? first : Math.Ceiling(right);
    }

    public (double Minimum, double Maximum) PlotRange()
    {
        double left = Quantile(.003), right = Quantile(.997);
        if (IsDiscrete) { left = Math.Max(Minimum, left - 1); right = Math.Min(Maximum, right + 1); }
        return left < right ? (left, right) : (left - 1, right + 1);
    }
}
