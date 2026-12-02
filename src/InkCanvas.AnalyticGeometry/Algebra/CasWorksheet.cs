using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using InkCanvas.AnalyticGeometry.Construction;

namespace InkCanvas.AnalyticGeometry.Algebra;

public sealed record CasWorksheetRow(string Input, bool HideOutput = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? SharedObjectId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsText = false);

public sealed record CasWorksheetResult(AlgebraResult Result, string Error = null);

public static partial class CasWorksheet
{
    public const int MaximumRows = 100;

    [GeneratedRegex(@"""(?:\\.|[^""\\])*""|(?<![\p{L}\d_])(?<kind>[#$])(?<row>[0-9]{0,3})(?![\p{L}\d_])",
        RegexOptions.CultureInvariant)]
    private static partial Regex RowReferences();

    [GeneratedRegex(@"^(?<name>[\p{L}_][\p{L}\d_]*)(?:\s*\(\s*(?<parameter>[\p{L}_][\p{L}\d_]*)\s*\))?\s*:=\s*(?<value>.+)$",
        RegexOptions.CultureInvariant)]
    private static partial Regex Assignment();

    public static CasWorksheetRow Prepare(string input, int index, IReadOnlyList<CasWorksheetResult> previous, string command = "")
    {
        input = input.Trim();
        bool hide = input.EndsWith(';');
        if (hide) input = input[..^1].TrimEnd();
        string definition = ReplaceReferences(input, index, previous, "#");
        if (command.Length > 0)
        {
            if (!MathSyntax.Identifier(command)) throw new FormatException("CAS 运算名称无效。");
            var assignment = Assignment().Match(definition);
            definition = assignment.Success
                ? definition[..assignment.Groups["value"].Index] + $"{command}({assignment.Groups["value"].Value})"
                : $"{command}({definition})";
        }
        if (definition.Length is < 1 or > 4096) throw new FormatException("CAS 行输入须为 1–4096 个字符。");
        return new(definition, hide);
    }

    internal static bool TryReadAssignment(CasWorksheetRow row, out string name, out string parameter, out string value)
    {
        var assignment = row.IsText ? Match.Empty : Assignment().Match(row.Input);
        name = assignment.Groups["name"].Value;
        parameter = assignment.Groups["parameter"].Value;
        value = assignment.Groups["value"].Value;
        return assignment.Success;
    }

    internal static string SharedDefinition(IReadOnlyList<CasWorksheetRow> rows, int index, string source)
    {
        var expanded = new Dictionary<int, string>();
        return Expand(index, source);

        string Expand(int row, string input)
        {
            int length = input.Length;
            return RowReferences().Replace(input, match =>
            {
                if (match.Groups["kind"].Value != "$") return match.Value;
                int target = ReferenceIndex(match, row);
                if (target < 0 || target >= row || rows[target].IsText || string.IsNullOrWhiteSpace(rows[target].Input))
                    throw new FormatException("CAS 引用需要此前已有结果的行 · " + match.Value);
                if (!expanded.TryGetValue(target, out string output))
                {
                    if (TryReadAssignment(rows[target], out var name, out _, out var value))
                        output = rows[target].SharedObjectId.HasValue ? name : Expand(target, value);
                    else output = Expand(target, rows[target].Input);
                    expanded.Add(target, output);
                }
                length += output.Length + 2 - match.Length;
                if (length > 4040) throw new FormatException("展开后的 CAS 行超过长度上限。");
                return "(" + output + ")";
            });
        }
    }

    public static CasWorksheetResult[] Evaluate(ConstructionSnapshot state, ConstructionEvaluation context, CancellationToken token,
        bool useSharedValues = true)
    {
        var results = new CasWorksheetResult[state.CasRows.Count];
        var locals = new Dictionary<string, (string Parameter, string Value)>(StringComparer.Ordinal);
        var objects = useSharedValues && context is not null ? state.Objects.ToDictionary(item => item.Id) : null;
        for (int index = 0; index < results.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if (state.CasRows[index].IsText) { results[index] = new(null); continue; }
                var row = state.CasRows[index];
                if (row.SharedObjectId is Guid id && objects?.GetValueOrDefault(id) is { } item
                    && context.Values.GetValueOrDefault(item.Label) is { } shared)
                {
                    if (!shared.Defined) throw new FormatException(shared.Error);
                    string sharedExpression = shared.Expression.Length == 0 ? shared.Display : shared.Expression;
                    results[index] = new(ComputerAlgebra.Calculate(sharedExpression, token));
                    continue;
                }
                string input = ReplaceReferences(row.Input, index, results, "$");
                if (input.Length == 0) { results[index] = new(null); continue; }
                bool assignment = TryReadAssignment(state.CasRows[index] with { Input = input }, out var name, out var parameter, out var value);
                if (assignment) input = value;
                input = ExpandLocals(input, locals, parameter);
                string expression = context is null ? input : ConstructionKernel.ResolveExpression(state, context, input, token, parameter);
                results[index] = new(ComputerAlgebra.Calculate(expression, token));
                if (assignment)
                    locals[name] = (parameter, results[index].Result.Exact);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                results[index] = new(null, error.GetBaseException().Message);
            }
        }
        return results;
    }

    private static string ExpandLocals(string input, IReadOnlyDictionary<string, (string Parameter, string Value)> locals, string parameter)
    {
        if (locals.Count == 0) return input;
        var tokens = Regex.Matches(input, @"""(?:\\.|[^""\\])*""|[\p{L}_][\p{L}\d_]*");
        foreach (Match token in tokens.Reverse())
        {
            if (token.Value == parameter || !locals.TryGetValue(token.Value, out var definition)) continue;
            int end = token.Index + token.Length;
            string output = definition.Value;
            if (definition.Parameter.Length > 0)
            {
                int opening = end;
                while (opening < input.Length && char.IsWhiteSpace(input[opening])) opening++;
                if (opening >= input.Length || input[opening] != '(') continue;
                end = opening + 1;
                int depth = 1;
                while (end < input.Length && depth > 0)
                {
                    if (input[end] == '(') depth++;
                    if (input[end] == ')') depth--;
                    end++;
                }
                if (depth != 0) continue;
                string argument = input[(opening + 1)..(end - 1)];
                output = Regex.Replace(output, @"(?<![\p{L}\d_])" + Regex.Escape(definition.Parameter) + @"(?![\p{L}\d_])",
                    _ => "(" + argument + ")");
            }
            input = input[..token.Index] + "(" + output + ")" + input[end..];
            if (input.Length > 4096) throw new FormatException("展开后的 CAS 行超过 4096 个字符。");
        }
        return input;
    }

    public static List<CasWorksheetRow> Remove(IReadOnlyList<CasWorksheetRow> rows, int index)
    {
        var remaining = new List<CasWorksheetRow>(rows.Count - 1);
        for (int row = 0; row < rows.Count; row++)
        {
            if (row == index) continue;
            var item = rows[row];
            string input = item.IsText ? item.Input : RowReferences().Replace(item.Input, match =>
            {
                if (match.Groups["kind"].Value != "$") return match.Value;
                if (match.Groups["row"].Length == 0) return row == index + 1 ? "$0" : match.Value;
                int source = int.Parse(match.Groups["row"].ValueSpan, System.Globalization.CultureInfo.InvariantCulture);
                return source == index + 1 ? "$0" : source > index + 1 ? "$" + (source - 1) : match.Value;
            });
            remaining.Add(item with { Input = input });
        }
        return remaining;
    }

    public static List<CasWorksheetRow> Insert(IReadOnlyList<CasWorksheetRow> rows, int index)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(index, rows.Count);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        if (rows.Count >= MaximumRows) throw new FormatException("CAS 工作表最多 100 行。");
        var updated = rows.Select((item, row) => item.IsText ? item : item with
        {
            Input = RowReferences().Replace(item.Input, match =>
            {
                if (match.Groups["kind"].Value != "$") return match.Value;
                int target = ReferenceIndex(match, row);
                if (match.Groups["row"].Length == 0) return row == index ? "$" + (target + 1) : match.Value;
                return target >= index ? "$" + (target + 2) : match.Value;
            }),
        }).ToList();
        updated.Insert(index, new(""));
        return updated;
    }

    private static int ReferenceIndex(Match reference, int row)
        => reference.Groups["row"].Length == 0 ? row - 1 : int.Parse(reference.Groups["row"].ValueSpan,
            System.Globalization.CultureInfo.InvariantCulture) - 1;

    private static string ReplaceReferences(string input, int index, IReadOnlyList<CasWorksheetResult> results, string kind)
        => RowReferences().Replace(input, match =>
        {
            if (match.Groups["kind"].Value != kind) return match.Value;
            int source = ReferenceIndex(match, index);
            if (source < 0 || source >= index || source >= results.Count || results[source]?.Result is not { } output)
                throw new FormatException("CAS 引用需要此前已有结果的行 · " + match.Value);
            return "(" + output.Exact + ")";
        });
}
