using AngouriMath;
using MathNet.Numerics.LinearAlgebra;

namespace InkCanvas.AnalyticGeometry.Algebra;

public static partial class ComputerAlgebra
{
    private static Entity ComplexSolutions(string[] arguments, bool equations, CancellationToken token)
    {
        var (functions, variables, _) = ReadEquations(arguments, allowSeeds: false);
        if (functions.Length == 1 && variables.Length == 1)
        {
            var result = functions[0].SolveEquation(variables[0]);
            return equations && result is Entity.Set.FiniteSet finite
                ? new Entity.Set.FiniteSet(finite.Elements.Select(root => MathS.Equality(variables[0], root)))
                : result;
        }
        var solutions = MathS.Equations(functions).Solve(variables)
            ?? throw new FormatException("方程组未求得显式复数解。");
        if (!equations) return solutions;
        return new Entity.Set.FiniteSet(Enumerable.Range(0, solutions.RowCount).Select(row =>
            (Entity)new Entity.Set.FiniteSet(variables.Select((variable, column) =>
            {
                token.ThrowIfCancellationRequested();
                return MathS.Equality(variable, solutions[row, column]);
            }))));
    }

    private static Entity NumericSolutions(string[] arguments, bool equations, CancellationToken token)
    {
        var (functions, variables, seeds) = ReadEquations(arguments, allowSeeds: true);
        if (functions.Length != variables.Length)
            throw new FormatException("数值求解需要相同数量的连续方程和未知量。");
        if (seeds.Length == 0 && functions.Length == 1
            && MathS.Utils.TryGetPolynomial(functions[0].Expand().Simplify(), variables[0], out var coefficients)
            && coefficients.Count > 0 && coefficients.Keys.Max() <= 64)
        {
            int length = (int)coefficients.Keys.Max() + 1;
            if (length == 1) return new Entity.Set.FiniteSet(Array.Empty<Entity>());
            var values = new double[length];
            foreach (var (degree, coefficient) in coefficients) values[(int)degree] = Real(coefficient);
            token.ThrowIfCancellationRequested();
            var roots = MathNet.Numerics.FindRoots.Polynomial(values).Where(root => Math.Abs(root.Imaginary) <= 1e-8 * (1 + Math.Abs(root.Real)));
            var unique = new List<double>();
            foreach (double root in roots.Select(item => item.Real).Where(double.IsFinite).Order())
                if (unique.Count == 0 || Math.Abs(root - unique[^1]) > 1e-8 * (1 + Math.Abs(root))) unique.Add(root);
            return new Entity.Set.FiniteSet(unique.Select(value => FormatRoot(variables[0], value, equations)));
        }

        var initial = seeds.Length == 0 ? new double[variables.Length] : seeds;
        var answer = FindNumericRoot(functions, variables, initial, token);
        if (answer is null) return new Entity.Set.FiniteSet(Array.Empty<Entity>());
        var solution = variables.Select((variable, index) => FormatRoot(variable, answer[index], equations)).ToArray();
        return new Entity.Set.FiniteSet(solution.Length == 1 ? solution : [new Entity.Set.FiniteSet(solution)]);
    }

    private static Entity FormatRoot(Entity.Variable variable, double root, bool equation)
        => equation ? MathS.Equality(variable, (Entity)root) : (Entity)root;

    private static (Entity[] Functions, Entity.Variable[] Variables, double[] Seeds) ReadEquations(string[] arguments, bool allowSeeds)
    {
        if (arguments.Length is not (1 or 2)) throw new FormatException("求解需要方程或方程列表以及可选的未知量。");
        var functions = Unpack(arguments[0]).Select(equation => Parse(MathSyntax.EquationDifference(equation))).ToArray();
        var names = arguments.Length == 1
            ? functions.SelectMany(function => function.Vars).Select(variable => variable.ToString()).Distinct(StringComparer.Ordinal).ToArray()
            : Unpack(arguments[1]);
        if (names.Length == 0 && functions.Length == 1) names = ["x"];
        if (names.Length is < 1 or > 6 || functions.Length is < 1 or > 6)
            throw new FormatException("求解支持 1 至 6 个方程与未知量。");
        var seeds = new double[names.Length];
        bool hasSeed = false;
        for (int index = 0; index < names.Length; index++)
        {
            var parts = MathSyntax.Split(names[index], '=');
            if (parts.Length == 2 && allowSeeds)
            {
                names[index] = parts[0];
                seeds[index] = Real(parts[1]);
                hasSeed = true;
            }
            if (!MathSyntax.Identifier(names[index])) throw new FormatException("未知量名称无效。");
        }
        if (names.Distinct(StringComparer.Ordinal).Count() != names.Length)
            throw new FormatException("未知量不能重复。");
        return (functions, names.Select(MathS.Var).ToArray(), hasSeed ? seeds : []);

        static string[] Unpack(string input)
        {
            input = input.Trim();
            return input.StartsWith('{') && input.EndsWith('}') ? MathSyntax.Split(input[1..^1]) : [input];
        }
    }

    private static Vector<double> FindNumericRoot(Entity[] equations, Entity.Variable[] variables, double[] seeds, CancellationToken token)
    {
        string[] arguments = ["x", "y", "z", "t", "u", "v"];
        var compiled = new Func<double, double, double, double, double, double, double>[equations.Length];
        var variableMap = variables.Select((variable, index) => (variable, Name: MathS.Var(arguments[index])))
            .ToDictionary(pair => pair.variable, pair => (Entity)pair.Name);
        for (int index = 0; index < equations.Length; index++)
        {
            if (equations[index].Vars.Any(variable => !variableMap.ContainsKey(variable)))
                throw new FormatException("数值求解前要为其余参数指定数值。");
            compiled[index] = Compile(equations[index].Substitute(variableMap));
        }

        var point = Vector<double>.Build.DenseOfArray(seeds);
        for (int iteration = 0; iteration < 120; iteration++)
        {
            token.ThrowIfCancellationRequested();
            var residual = EvaluateAt(point);
            double error = residual.L2Norm();
            if (!double.IsFinite(error)) return null;
            if (error < 1e-12) return point;
            var jacobian = Matrix<double>.Build.Dense(variables.Length, variables.Length);
            for (int column = 0; column < variables.Length; column++)
            {
                var nearby = point.Clone();
                double step = 1e-6 * Math.Max(1, Math.Abs(point[column]));
                nearby[column] += step;
                var above = EvaluateAt(nearby);
                nearby[column] -= 2 * step;
                var below = EvaluateAt(nearby);
                jacobian.SetColumn(column, (above - below) / (2 * step));
            }
            if (jacobian.Enumerate().Any(value => !double.IsFinite(value))) return null;
            var delta = jacobian.Svd().Solve(residual);
            bool moved = false;
            for (double damping = 1; damping >= 1d / 1024; damping /= 2)
            {
                var candidate = point - delta * damping;
                double candidateError = EvaluateAt(candidate).L2Norm();
                if (!(candidateError < error)) continue;
                point = candidate;
                moved = true;
                break;
            }
            if (!moved) break;
        }
        return null;

        Vector<double> EvaluateAt(Vector<double> position)
        {
            Span<double> coordinates = stackalloc double[6];
            for (int index = 0; index < position.Count; index++) coordinates[index] = position[index];
            var output = Vector<double>.Build.Dense(compiled.Length);
            for (int index = 0; index < compiled.Length; index++)
                output[index] = compiled[index](coordinates[0], coordinates[1], coordinates[2], coordinates[3], coordinates[4], coordinates[5]);
            return output;
        }
    }
}
