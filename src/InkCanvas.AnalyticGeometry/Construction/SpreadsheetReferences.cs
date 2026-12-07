using System.Text.RegularExpressions;

namespace InkCanvas.AnalyticGeometry.Construction;

internal static partial class SpreadsheetReferences
{
    private const string Cell = @"\$?[A-Z]{1,6}\$?[1-9][0-9]{0,8}";
    private const string CellBoundary = @"[\p{L}\d_$]";
    private const string Quoted = @"""(?:\\.|[^""\\])*""";

    [GeneratedRegex(Quoted + @"|(?<![\p{L}\d_])(?<cell>(?i:Cell)\s*[([]\s*(?:(?<column>[1-9]\d{0,8})\s*,\s*(?<row>[1-9]\d{0,8})\s*[)\]])?)",
        RegexOptions.CultureInvariant)]
    private static partial Regex CellCalls();

    public static bool UsesCellLookup(string expression) => expression.Contains("cell", StringComparison.OrdinalIgnoreCase)
        && CellCalls().Matches(expression).Any(match => match.Groups["cell"].Success);

    public static IEnumerable<string> LookupDependencies(string expression, ConstructionSnapshot snapshot, string label)
    {
        if (!expression.Contains("cell", StringComparison.OrdinalIgnoreCase)) yield break;
        foreach (Match match in CellCalls().Matches(expression))
        {
            if (!match.Groups["cell"].Success) continue;
            if (match.Groups["column"].Success)
            {
                int column = int.Parse(match.Groups["column"].ValueSpan, System.Globalization.CultureInfo.InvariantCulture);
                int row = int.Parse(match.Groups["row"].ValueSpan, System.Globalization.CultureInfo.InvariantCulture);
                if (column <= SpreadsheetCell.MaximumColumn)
                    yield return new SpreadsheetCell(column, row).Label;
                continue;
            }
            foreach (var preceding in snapshot.Objects.TakeWhile(item => item.Label != label))
                if (SpreadsheetCell.TryParse(preceding.Label, out _)) yield return preceding.Label;
            yield break;
        }
    }

    [GeneratedRegex(Quoted
        + @"|(?<!" + CellBoundary + @")(?i:CellRange)\s*[([]\s*(?<first>" + Cell + @")\s*,\s*(?<last>" + Cell
            + @")\s*(?:,\s*" + Quoted + @"\s*)?[)\]]"
        + @"|(?<!" + CellBoundary + @")(?<first>" + Cell + @")\s*:\s*(?<last>" + Cell + @")(?!" + CellBoundary + ")"
        + @"|(?<!" + CellBoundary + @")(?<absolute>\$[A-Z]{1,6}\$?[1-9][0-9]{0,8}|[A-Z]{1,6}\$[1-9][0-9]{0,8})(?!" + CellBoundary + ")",
        RegexOptions.CultureInvariant)]
    private static partial Regex ReferencePattern();

    public static string Expand(string expression, IEnumerable<string> labels)
    {
        if (!expression.Contains(':') && !expression.Contains('$') && !expression.Contains("CellRange", StringComparison.OrdinalIgnoreCase))
            return expression;
        (string Label, int Column, int Row)[] cells = null;
        return ReferencePattern().Replace(expression, match =>
        {
            if (match.Groups["absolute"] is { Success: true } absolute)
                return absolute.Value.Replace("$", "", StringComparison.Ordinal);
            if (!match.Groups["first"].Success) return match.Value;

            SpreadsheetCell.TryParse(match.Groups["first"].Value, out var first);
            SpreadsheetCell.TryParse(match.Groups["last"].Value, out var last);
            cells ??= labels.Select(label => (Label: label, IsCell: SpreadsheetCell.TryParse(label, out var location), Location: location))
                .Where(item => item.IsCell).OrderBy(item => item.Location.Column).ThenBy(item => item.Location.Row)
                .Select(item => (item.Label, item.Location.Column, item.Location.Row)).ToArray();

            int minColumn = Math.Min(first.Column, last.Column), maxColumn = Math.Max(first.Column, last.Column);
            int minRow = Math.Min(first.Row, last.Row), maxRow = Math.Max(first.Row, last.Row);
            var included = cells.Where(cell => cell.Column >= minColumn && cell.Column <= maxColumn
                && cell.Row >= minRow && cell.Row <= maxRow);
            return "{" + string.Join(',', included.Select(cell => cell.Label)) + "}";
        });
    }

}
