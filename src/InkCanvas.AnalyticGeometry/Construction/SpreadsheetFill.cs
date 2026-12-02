using System.Text.Json;
using InkCanvas.AnalyticGeometry.Algebra;

namespace InkCanvas.AnalyticGeometry.Construction;

internal static class SpreadsheetFill
{
    private const int MaximumCells = 10_000;

    public static IReadOnlyDictionary<SpreadsheetCell, string> Create(ConstructionSnapshot state, string command, string[] args)
    {
        if (args.Length != 2) throw new FormatException("填充指令需要目标与填充值。");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var evaluation = new ConstructionKernel().Evaluate(state, deadline.Token);
        GeometryValue Evaluate(string definition) => ConstructionKernel.EvaluateExpression(state, evaluation, definition, deadline.Token);
        var source = Evaluate(args[1]);
        var updates = new Dictionary<SpreadsheetCell, string>();
        var range = args[0].Split(':', StringSplitOptions.TrimEntries);
        if (command == "fillcells" && range.Length == 2)
        {
            var first = Address(range[0]);
            var last = Address(range[1]);
            int width = Math.Abs(first.Column - last.Column) + 1, height = Math.Abs(first.Row - last.Row) + 1;
            if ((long)width * height > MaximumCells) throw new FormatException("一次最多填充 10000 个单元格。");
            string definition = Literal(source);
            for (int row = Math.Min(first.Row, last.Row); row <= Math.Max(first.Row, last.Row); row++)
            for (int column = Math.Min(first.Column, last.Column); column <= Math.Max(first.Column, last.Column); column++)
                updates.Add(new(column, row), definition);
            return updates;
        }
        if (source.Kind != GeometryKind.List) throw new FormatException("填充整行、整列或从单元格起始的区域需要列表或矩阵。");
        var start = command switch
        {
            "fillcolumn" => new SpreadsheetCell(Index(Evaluate(args[0]).Number, SpreadsheetCell.MaximumColumn), 1),
            "fillrow" => new SpreadsheetCell(1, Index(Evaluate(args[0]).Number, SpreadsheetCell.MaximumRow)),
            _ => Address(args[0]),
        };
        if (command == "fillcells" && source.Items.Count > 0 && source.Items.All(item => item.Kind == GeometryKind.List))
        {
            int width = source.Items[0].Items.Count;
            if (source.Items.Any(item => item.Items.Count != width)) throw new FormatException("矩阵的每一行须具有相同的列数。");
            for (int row = 0; row < source.Items.Count; row++)
            for (int column = 0; column < width; column++)
                Add(column, row, source.Items[row].Items[column]);
        }
        else
        {
            for (int index = 0; index < source.Items.Count; index++)
                Add(command == "fillcolumn" ? 0 : index, command == "fillcolumn" ? index : 0, source.Items[index]);
        }
        return updates;

        void Add(int column, int row, GeometryValue item)
        {
            deadline.Token.ThrowIfCancellationRequested();
            if (updates.Count >= MaximumCells || column > SpreadsheetCell.MaximumColumn - start.Column
                || row > SpreadsheetCell.MaximumRow - start.Row)
                throw new FormatException("填充区域超出单元格范围。");
            updates.Add(new(start.Column + column, start.Row + row), Literal(item));
        }
    }

    public static int Index(double value, int maximum)
    {
        if (!double.IsFinite(value) || value != Math.Truncate(value) || value < 1 || value > maximum)
            throw new FormatException("单元格行号或列号超出范围。");
        return (int)value;
    }

    private static SpreadsheetCell Address(string text) => SpreadsheetCell.TryParse(text, out var cell)
        ? cell : throw new FormatException("请输入有效的单元格地址。");

    private static string Literal(GeometryValue value)
    {
        if (!value.Defined) throw new FormatException("无法填充未定义的值。");
        return value.Kind switch
        {
            GeometryKind.Scalar when double.IsFinite(value.Number) => value.Expression.Length > 0 ? value.Expression : N(value.Number),
            GeometryKind.Boolean => value.Number != 0 ? "true" : "false",
            GeometryKind.Complex => value.Expression,
            GeometryKind.Text => value.TextAnchor is { } anchor
                ? $"Text({JsonSerializer.Serialize(value.Display)},{Point(anchor)})" : JsonSerializer.Serialize(value.Display),
            GeometryKind.Point => Point(value.Origin),
            GeometryKind.Vector => value.Paths.Count > 0 && value.Paths[0][0] != default
                ? $"Vector({Point(value.Paths[0][0])},{Point(value.Paths[0][1])})" : $"Vector({Point(value.Origin)})",
            GeometryKind.Line => $"Line({Point(value.Origin)},Vector({Point(value.Direction)}))",
            GeometryKind.Ray => $"Ray({Point(value.Origin)},{Point(value.Origin + value.Direction)})",
            GeometryKind.Segment => $"Segment({Point(value.Origin)},{Point(value.Origin + value.Direction)})",
            GeometryKind.Polygon => "Polygon(" + string.Join(',', value.Points.Select(Point)) + ")",
            GeometryKind.Circle => $"Circle({Point(value.Origin)},{N(value.Radius)},Vector({Point(value.Normal)}))",
            GeometryKind.Plane => $"Plane({Point(value.Origin)},Vector({Point(value.Normal)}))",
            GeometryKind.Function => $"Function({value.Expression},{value.Variable}"
                + (value.FunctionDomain is (double first, double last) ? $",{N(first)},{N(last)})" : ")"),
            GeometryKind.List => "{" + string.Join(',', value.Items.Select(Literal)) + "}",
            _ => throw new FormatException("此对象类型暂无法复制到单元格 · " + value.Kind),
        };
    }

    private static string N(double value) => ComputerAlgebra.Number(value);
    private static string Point(GeoVector value) => $"({N(value.X)},{N(value.Y)},{N(value.Z)})";
}
