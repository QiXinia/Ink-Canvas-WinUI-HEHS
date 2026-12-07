using AngouriMath;
using InkCanvas.AnalyticGeometry.Algebra;

namespace InkCanvas.AnalyticGeometry.Construction;

internal sealed partial class GeometryProof
{
    private string _locusMover;
    private Entity.Variable _locusParameter;
    private IReadOnlyDictionary<string, GeometryValue> _locusValues;

    internal static Entity LocusPolynomial(ConstructionSnapshot state, IReadOnlyDictionary<string, GeometryValue> values,
        string expression, string mover, CancellationToken token)
    {
        var proof = new GeometryProof(state, token) { _locusValues = values, _locusMover = mover, _predicate = expression };
        if (!values.TryGetValue(mover, out var driver) || driver is not { Kind: GeometryKind.Point, Defined: true } || driver.Origin.Z != 0)
            throw new FormatException("轨迹方程需要已有平面点作为驱动对象。");
        var input = proof.Definition(expression);
        Entity.Variable x = MathS.Var("x"), y = MathS.Var("y");
        if (driver.AttachmentTarget is null)
        {
            if (!proof._objects.TryGetValue(mover, out var item) || !ConstructionDocument.IsFreePoint(item) || item.Fixed)
                throw new FormatException("条件轨迹需要自由点。");
            if (!MathSyntax.Call(input, out string predicate, out var args))
                throw new FormatException("自由点轨迹需要几何关系。");
            Entity residual = predicate.ToLowerInvariant() switch
            {
                "arecollinear" when args.Length == 3 => proof.CollinearityResidual(args),
                "areequal" when args.Length == 2 => proof.EqualityResidual(args[0], args[1]),
                "arecongruent" when args.Length == 2 => proof.LengthSquared(args[0]) - proof.LengthSquared(args[1]),
                "areparallel" when args.Length == 2 => proof.LineDirection(args[0]).Cross(proof.LineDirection(args[1])).Z,
                "areperpendicular" when args.Length == 2 => proof.LineDirection(args[0]).Dot(proof.LineDirection(args[1])),
                _ => throw new FormatException("此条件尚无轨迹方程模型。"),
            };
            return ValidatePolynomial(Numerator(residual));
        }
        if (driver.PathParameter is null) throw new FormatException("驱动点须附着在一维路径上。");
        var parameter = proof._locusParameter = proof.IntersectionVariable("t");
        var traced = proof.Point(expression);
        if (proof._conditions.Any(condition => condition.Simplify().ToString() == "0"))
            throw new FormatException("不能对退化构造求轨迹方程。");
        var eqX = Numerator(traced.X - x);
        var eqY = Numerator(traced.Y - y);
        if (proof._equations.Count > 0)
        {
            var constraints = proof._equations.Select(item => Numerator(item.Equation)).Concat([eqX, eqY]).ToArray();
            var unknowns = constraints.SelectMany(value => value.Vars).Where(variable => variable != x && variable != y)
                .Distinct().Concat([x, y]).ToArray();
            var basis = new GroebnerBasis(constraints, unknowns, MonomialOrder.Lexicographic, token);
            var implicitPolynomials = basis.ReducedBasis().Where(value => value.Vars.All(variable => variable == x || variable == y)).ToArray();
            return ValidatePolynomial(implicitPolynomials.Length switch
            {
                0 => 0,
                1 => implicitPolynomials[0],
                _ => implicitPolynomials.Aggregate((Entity)0, (sum, value) => sum + Square(value)),
            });
        }
        bool xDepends = eqX.Vars.Contains(parameter), yDepends = eqY.Vars.Contains(parameter);
        if (!xDepends && !yDepends) return ValidatePolynomial(Square(eqX) + Square(eqY));
        if (!xDepends) return ValidatePolynomial(eqX);
        if (!yDepends) return ValidatePolynomial(eqY);
        var resultant = MathS.Polynomials.Resultant(eqX, eqY, parameter);
        return ValidatePolynomial(resultant ?? throw new FormatException("此轨迹超出有理多项式消元范围。"));

        Entity ValidatePolynomial(Entity value)
        {
            token.ThrowIfCancellationRequested();
            value = value.Expand().Simplify();
            if (value.Vars.Any(variable => variable != x && variable != y)
                || !MathS.Utils.TryGetPolynomial(value, x, out var terms)
                || terms.Values.Any(coefficient => !MathS.Utils.TryGetPolynomial(coefficient, y, out _)))
                throw new FormatException("轨迹方程须为坐标的二元多项式。");
            return value;
        }
    }

    private Entity CollinearityResidual(string[] args)
    {
        var a = Point(args[0]); var b = Point(args[1]); var c = Point(args[2]);
        return (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
    }

    private static Entity Numerator(Entity expression)
    {
        var fraction = expression.Simplify().AsSingleFraction();
        return (fraction is Entity.Divf division ? division.NodeFirstChild : fraction).Expand().Simplify();
    }
}

internal sealed partial class GeometryEvaluator
{
    private GeometryValue LocusEquation(string[] args)
    {
        if (args.Length == 1 && values.ContainsKey(args[0])
            && view.Objects.FirstOrDefault(item => item.Label == args[0]) is { } locus
            && MathSyntax.Call(locus.Definition, out string command, out var arguments)
            && command.Equals("Locus", StringComparison.OrdinalIgnoreCase)) args = arguments;
        if (args.Length != 2) throw new FormatException("轨迹方程需要依赖点或几何条件，以及驱动点。");
        var polynomial = GeometryProof.LocusPolynomial(view, values, args[0], args[1], token);
        string equation = $"{polynomial} = 0";
        if (polynomial.Vars.Count == 0) return new() { Kind = GeometryKind.Curve, Display = equation, Expression = equation };
        return Implicit(equation);
    }
}
