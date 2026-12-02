using System.Globalization;
using System.Text.RegularExpressions;

namespace InkCanvas.AnalyticGeometry.Construction;

public enum SpreadsheetAlignment { Automatic, Left, Center, Right }

public readonly record struct SpreadsheetCellStyle(bool Bold = false, bool Italic = false,
    SpreadsheetAlignment Alignment = SpreadsheetAlignment.Automatic, uint? Background = null, bool Border = false)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsDefault => this == default;
}

public readonly partial record struct SpreadsheetCell(int Column, int Row)
{
    public const int MaximumColumn = 321272406;
    public const int MaximumRow = 999999999;
    public string Label => ColumnName(Column) + Row.ToString(CultureInfo.InvariantCulture);

    public static string ColumnName(int column)
    {
        if (column is <= 0 or > MaximumColumn) throw new ArgumentOutOfRangeException(nameof(column));
        Span<char> letters = stackalloc char[6];
        int start = letters.Length;
        while (column > 0)
        {
            column--;
            letters[--start] = (char)('A' + column % 26);
            column /= 26;
        }
        return new string(letters[start..]);
    }

    public static bool TryParse(string label, out SpreadsheetCell cell)
    {
        cell = default;
        return label is not null && Parse(CellPattern().Match(label), out cell);
    }

    private static bool Parse(Match match, out SpreadsheetCell cell)
    {
        cell = default;
        if (!match.Success || !match.Groups["column"].Success) return false;
        int column = 0;
        foreach (char letter in match.Groups["column"].ValueSpan) column = column * 26 + letter - 'A' + 1;
        cell = new(column, int.Parse(match.Groups["row"].ValueSpan, CultureInfo.InvariantCulture));
        return true;
    }

    public static string ShiftReferences(string definition, int columns, int rows)
    {
        if (columns == 0 && rows == 0) return definition;
        return References().Replace(definition, match =>
        {
            if (!Parse(match, out var cell)) return match.Value;
            long column = cell.Column + (match.Groups["absoluteColumn"].Length > 0 ? 0L : columns);
            long row = cell.Row + (match.Groups["absoluteRow"].Length > 0 ? 0L : rows);
            return column is < 1 or > MaximumColumn || row is < 1 or > MaximumRow
                ? "SpreadsheetReferenceError()"
                : match.Groups["absoluteColumn"].Value + ColumnName((int)column) + match.Groups["absoluteRow"].Value
                    + row.ToString(CultureInfo.InvariantCulture);
        });
    }

    private const string Address = @"(?<absoluteColumn>\$?)(?<column>[A-Z]{1,6})(?<absoluteRow>\$?)(?<row>[1-9][0-9]{0,8})";
    [GeneratedRegex("^" + Address + "$", RegexOptions.CultureInvariant)]
    private static partial Regex CellPattern();
    [GeneratedRegex(@"""(?:\\.|[^""\\])*""|(?<![\p{L}\d_$])" + Address + @"(?![\p{L}\d_$]|\s*[\(\[])", RegexOptions.CultureInvariant)]
    private static partial Regex References();
}
