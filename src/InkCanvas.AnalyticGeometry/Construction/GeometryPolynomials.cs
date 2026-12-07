using AngouriMath;
using InkCanvas.AnalyticGeometry.Algebra;
using PeterO.Numbers;

namespace InkCanvas.AnalyticGeometry.Construction;

internal sealed partial class GeometryEvaluator
{
    private GeometryValue PolynomialCommand(string command, string[] args)
    {
        if (args.Length is not (1 or 2)) throw new FormatException("多项式指令需要表达式和可选变量。");
        var source = Evaluate(args[0]);
        if (command == "polynomial" && source.Kind == GeometryKind.List && args.Length == 1)
        {
            var points = source.Items.Select(Point).ToArray();
            if (points.Length is < 1 or > 32 || points.Select(point => point.X).Distinct().Count() != points.Length)
                throw new FormatException("插值需要 1 至 32 个横坐标互不相同的点。");
            var coefficients = points.Select(point => point.Y).ToArray();
            for (int order = 1; order < points.Length; order++)
                for (int index = points.Length - 1; index >= order; index--)
                    coefficients[index] = (coefficients[index] - coefficients[index - 1]) / (points[index].X - points[index - order].X);
            if (coefficients.Any(coefficient => !double.IsFinite(coefficient)))
                throw new FormatException("插值系数超出数值范围。");
            string expression = ComputerAlgebra.Number(coefficients[^1]);
            for (int index = points.Length - 2; index >= 0; index--)
                expression = $"{ComputerAlgebra.Number(coefficients[index])}+(x-({ComputerAlgebra.Number(points[index].X)}))*({expression})";
            return Function(expression);
        }
        if (command == "coefficients" && args.Length == 1 && PlanarConic.FromGeometry(source) is { } conic)
            return Collection(new[] { conic.A, conic.C, conic.F, 2 * conic.B, 2 * conic.D, 2 * conic.E }.Select(GeometryValue.Scalar));

        string variableName = args.Length == 2 ? args[1] : source.Kind == GeometryKind.Function ? source.Variable : "x";
        if (!MathSyntax.Identifier(variableName)) throw new FormatException("多项式变量无效。");
        var variable = MathS.Var(variableName);
        var polynomial = ComputerAlgebra.Parse(source.Kind == GeometryKind.Function ? source.Expression : ExpandBound(args[0], variableName));
        if (!MathS.Utils.TryGetPolynomial(polynomial.Expand().Simplify(), variable, out var terms))
            throw new FormatException("需要多项式表达式。");
        int degree = terms.Count == 0 ? 0 : terms.Keys.Max().ToInt32Checked();
        if (degree > 512) throw new FormatException("多项式次数超过 512。");
        Entity Coefficient(int power) => terms.GetValueOrDefault(EInteger.FromInt32(power), (Entity)0);
        if (command == "degree") return GeometryValue.Scalar(degree);
        if (command == "coefficients")
            return Collection(Enumerable.Range(0, degree + 1).Reverse().Select(power => AlgebraValue(Coefficient(power).ToString())));
        if (command == "completesquare")
        {
            if (degree != 2) throw new FormatException("配方需要二次多项式。");
            var leading = Coefficient(2);
            var shift = (Coefficient(1) / (2 * leading)).Simplify();
            var offset = (Coefficient(0) - leading * shift.Pow(2)).Simplify();
            return Function($"({leading})*({variableName}+({shift}))^2+({offset})", variableName);
        }
        return Function(polynomial.Expand().Simplify().ToString(), variableName);
    }
}
