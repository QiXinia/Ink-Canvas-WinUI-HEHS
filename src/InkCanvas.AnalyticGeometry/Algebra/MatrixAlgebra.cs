using AngouriMath;
using MathNet.Numerics.LinearAlgebra;
using System.Numerics;

namespace InkCanvas.AnalyticGeometry.Algebra;

internal static class MatrixAlgebra
{
    public static Entity Calculate(string command, Entity.Matrix matrix, CancellationToken token)
    {
        int rows = matrix.RowCount, columns = matrix.ColumnCount;
        if (rows is < 1 or > 64 || columns is < 1 or > 64) throw new FormatException("矩阵最多 64 行、64 列。");
        if (command is not ("qrdecomposition" or "svd") && rows != columns)
            throw new FormatException("此指令需要方阵。");

        if (command is "characteristicpolynomial" or "minimalpolynomial" or "eigenvalues")
        {
            if (rows > 12) throw new FormatException("精确矩阵指令最多支持 12 阶。");
            if (command == "eigenvalues") return matrix.Eigenvalues ?? throw new FormatException("特征值未定义。");
            var usedNames = matrix.Vars.Select(variable => variable.ToString()).ToHashSet(StringComparer.Ordinal);
            string name = "x";
            while (usedNames.Contains(name)) name += "_1";
            var x = MathS.Var(name);
            return command == "minimalpolynomial" ? MinimalPolynomial(matrix, x, token)
                : matrix.CharacteristicPolynomial(x) ?? throw new FormatException("特征多项式未定义。");
        }

        if (command == "eigenvectors")
        {
            var complex = Matrix<Complex>.Build.Dense(rows, columns, (row, column) =>
            {
                var value = matrix[row, column].EvalNumerical().ToNumerics();
                if (!double.IsFinite(value.Real) || !double.IsFinite(value.Imaginary))
                    throw new FormatException("特征向量需要有限的数值元素。");
                return value;
            });
            var vectors = complex.Evd().EigenVectors;
            return MathS.Matrix(rows, columns, (row, column) => MathS.Numbers.Create(vectors[row, column]));
        }

        var source = Matrix<double>.Build.Dense(rows, columns, (row, column) => ComputerAlgebra.Real(matrix[row, column]));
        switch (command)
        {
            case "ludecomposition":
                var lu = source.LU();
                var permutation = Matrix<double>.Build.DenseIdentity(rows);
                permutation.PermuteRows(lu.P);
                return MathS.Vector(Read(permutation), Read(lu.L), Read(lu.U));
            case "qrdecomposition":
                if (rows < columns) throw new FormatException("QR 分解需要至少与列数一样多的行。");
                var qr = source.QR();
                return MathS.Vector(Read(qr.Q), Read(qr.R));
            case "svd":
                var svd = source.Svd();
                int count = Math.Min(rows, columns);
                var u = svd.U.SubMatrix(0, rows, 0, count);
                var w = Matrix<double>.Build.DenseDiagonal(count, count, index => svd.S[index]);
                var v = svd.VT.SubMatrix(0, count, 0, columns).Transpose();
                return MathS.Vector(Read(u), Read(w), Read(v));
            default:
                throw new ArgumentOutOfRangeException(nameof(command));
        }
    }

    private static Entity.Matrix Read(Matrix<double> matrix)
        => MathS.Matrix(matrix.RowCount, matrix.ColumnCount, (row, column) => MathS.Numbers.Create(matrix[row, column]));

    private static Entity MinimalPolynomial(Entity.Matrix matrix, Entity.Variable variable, CancellationToken token)
    {
        int size = matrix.RowCount;
        for (int row = 0; row < size; row++)
        for (int column = 0; column < size; column++)
            if (matrix[row, column].Simplify() is not Entity.Number.Rational)
                throw new FormatException("最小多项式需要有理数矩阵。");

        // Find the first power expressible as a combination of lower powers.
        var powers = new List<Entity.Matrix> { MathS.Matrix(size, size, (row, column) => row == column ? (Entity)1 : 0) };
        for (int degree = 1; degree <= size; degree++)
        {
            token.ThrowIfCancellationRequested();
            var nextPower = powers[^1] * matrix;
            powers.Add(MathS.Matrix(size, size, (row, column) => nextPower[row, column].Simplify()));
            var system = MathS.Matrix(size * size, degree + 1, (index, column) => powers[column][index / size, index % size]);
            var reduced = system.ReducedRowEchelonForm;
            if (degree < reduced.RowCount && !reduced[degree, degree].Equals((Entity)0)) continue;
            Entity result = variable.Pow(degree);
            for (int power = 0; power < degree; power++) result -= reduced[power, degree] * variable.Pow(power);
            return result.Simplify();
        }
        throw new InvalidOperationException("未找到最小多项式。");
    }
}
