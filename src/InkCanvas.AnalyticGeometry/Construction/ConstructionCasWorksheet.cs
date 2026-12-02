using System.Text.RegularExpressions;
using InkCanvas.AnalyticGeometry.Algebra;

namespace InkCanvas.AnalyticGeometry.Construction;

public sealed partial class ConstructionDocument
{
    public void SetCasRows(List<CasWorksheetRow> rows) => Commit(WithCasRows(State, rows));

    internal static ConstructionSnapshot WithCasRows(ConstructionSnapshot state, IReadOnlyList<CasWorksheetRow> rows)
    {
        if (rows.Count > CasWorksheet.MaximumRows) throw new FormatException("CAS 工作表最多 100 行。");
        var worksheet = rows.ToList();
        var objects = state.Objects.ToList();
        var previousIds = state.CasRows.Select(row => row.SharedObjectId).OfType<Guid>().ToHashSet();
        var objectsById = objects.ToDictionary(item => item.Id);
        var claimed = new HashSet<Guid>();
        var usedLabels = objects.Where(item => !previousIds.Contains(item.Id)).Select(item => item.Label).ToHashSet(StringComparer.Ordinal);
        var retained = worksheet.Where(row => row.SharedObjectId.HasValue).Select(row => row.SharedObjectId.Value).ToHashSet();
        usedLabels.UnionWith(objects.Where(item => previousIds.Contains(item.Id) && retained.Contains(item.Id)).Select(item => item.Label));
        for (int index = 0; index < worksheet.Count; index++)
        {
            var row = worksheet[index];
            if (!CasWorksheet.TryReadAssignment(row, out string label, out string parameter, out string input)
                || label is "x" or "y" or "z" || label.Length > 40)
            {
                worksheet[index] = row with { SharedObjectId = null };
                continue;
            }

            var item = row.SharedObjectId is Guid id && previousIds.Contains(id) && !claimed.Contains(id)
                ? objectsById.GetValueOrDefault(id) : null;
            string unique = label;
            if (item?.Label == label)
                usedLabels.Add(label);
            else
                for (int suffix = 1; !usedLabels.Add(unique); suffix++)
                    unique = label[..Math.Min(label.Length, 35)] + "_" + suffix;
            item ??= new ConstructionObject { Visible = parameter.Length > 0, Color = Colors[objects.Count % Colors.Length] };
            claimed.Add(item.Id);
            objectsById[item.Id] = item with { Label = unique };
            if (unique != label) row = row with { Input = CasAssignment(unique, parameter, input) };
            worksheet[index] = row with { SharedObjectId = item.Id };
        }
        var renames = objects.Where(item => claimed.Contains(item.Id) && objectsById[item.Id].Label != item.Label)
            .ToDictionary(item => item.Label, item => objectsById[item.Id].Label, StringComparer.Ordinal);
        if (renames.Count > 0)
        {
            for (int index = 0; index < worksheet.Count; index++)
                worksheet[index] = RewriteCasReferences(worksheet[index], renames);
        }
        for (int index = 0; index < worksheet.Count; index++)
        {
            if (worksheet[index].SharedObjectId is not Guid id) continue;
            CasWorksheet.TryReadAssignment(worksheet[index], out _, out var parameter, out var input);
            string definition;
            try
            {
                string expanded = CasWorksheet.SharedDefinition(worksheet, index, input);
                definition = parameter.Length == 0 ? $"CasValue({expanded})" : $"CasValue({expanded},{parameter})";
                if (definition.Length > 4096) definition = "CasInvalidReference(0)";
            }
            catch (FormatException) { definition = "CasInvalidReference(0)"; }
            objectsById[id] = objectsById[id] with { Definition = definition };
        }
        objects.RemoveAll(item => previousIds.Contains(item.Id) && !claimed.Contains(item.Id));
        var existing = objects.Select(item => item.Id).ToHashSet();
        for (int index = 0; index < objects.Count; index++)
        {
            var item = objectsById[objects[index].Id];
            objects[index] = renames.Count == 0 || claimed.Contains(item.Id) ? item : item with
            {
                Definition = RenameTokens(item.Definition, renames),
                VisibilityCondition = RenameTokens(item.VisibilityCondition, renames),
            };
        }
        foreach (var row in worksheet)
            if (row.SharedObjectId is Guid id && !existing.Contains(id)) objects.Add(objectsById[id]);
        var listeners = state.AppletListeners.Where(listener => listener.ObjectId is not Guid id
            || !previousIds.Contains(id) || claimed.Contains(id)).ToList();
        return state with { CasRows = worksheet, Objects = objects, AppletListeners = listeners };
    }

    private ConstructionSnapshot SynchronizeCasRows(ConstructionSnapshot proposed)
    {
        if (State.CasRows.All(row => row.SharedObjectId is null)) return proposed;
        if (State.Objects.Count == proposed.Objects.Count)
        {
            bool definitionsChanged = false;
            for (int index = 0; index < State.Objects.Count && !definitionsChanged; index++)
            {
                var first = State.Objects[index];
                var second = proposed.Objects[index];
                definitionsChanged = first.Id != second.Id || first.Label != second.Label || first.Definition != second.Definition;
            }
            if (!definitionsChanged) return proposed;
        }
        var before = State.Objects.ToDictionary(item => item.Id);
        var after = proposed.Objects.ToDictionary(item => item.Id);
        var renamed = proposed.Objects.Where(item => before.TryGetValue(item.Id, out var prior) && prior.Label != item.Label)
            .ToDictionary(item => before[item.Id].Label, item => item.Label, StringComparer.Ordinal);
        var rows = proposed.CasRows.ToList();
        bool changed = false;
        for (int index = rows.Count - 1; index >= 0; index--)
        {
            var row = rows[index];
            if (row.SharedObjectId is Guid id && before.TryGetValue(id, out var prior))
            {
                if (!after.TryGetValue(id, out var updated))
                {
                    rows = CasWorksheet.Remove(rows, index);
                    changed = true;
                    continue;
                }
                if (updated.Definition != prior.Definition && !IsCasDefinition(updated.Definition))
                {
                    string value = updated.Definition, parameter = "";
                    if (MathSyntax.Call(value, out var command, out var arguments) && arguments.Length >= 2
                        && command.Equals("Function", StringComparison.OrdinalIgnoreCase))
                    {
                        value = arguments[0];
                        parameter = arguments[1];
                    }
                    string assignment = CasAssignment(updated.Label, parameter, value);
                    if (assignment.Length <= 4096)
                    {
                        rows[index] = row with { Input = assignment };
                        changed = true;
                    }
                    continue;
                }
            }
            if (renamed.Count == 0) continue;
            if (row.SharedObjectId is Guid sharedId && after.TryGetValue(sharedId, out var shared)
                && CasWorksheet.TryReadAssignment(row, out _, out var variable, out var source))
                row = row with { Input = CasAssignment(shared.Label, variable, source) };
            var rewritten = RewriteCasReferences(row, renamed);
            if (rewritten != rows[index] && rewritten.Input.Length <= 4096)
            {
                rows[index] = rewritten;
                changed = true;
            }
        }
        return changed ? proposed with { CasRows = rows } : proposed;
    }

    private static bool IsCasDefinition(string definition)
        => MathSyntax.Call(definition, out var command, out _) && command is "CasValue" or "CasInvalidReference";

    private static CasWorksheetRow RewriteCasReferences(CasWorksheetRow row, IReadOnlyDictionary<string, string> renames)
    {
        if (row.IsText) return row;
        string input = CasWorksheet.TryReadAssignment(row, out var label, out var parameter, out var source)
            ? CasAssignment(label, parameter, RenameTokens(source, renames, parameter)) : RenameTokens(row.Input, renames);
        return row with { Input = input };
    }

    private static string RenameTokens(string input, IReadOnlyDictionary<string, string> renames, string bound = "")
        => Regex.Replace(input, @"""(?:\\.|[^""\\])*""|[\p{L}_][\p{L}\d_]*", match =>
            match.Value == bound ? match.Value : renames.GetValueOrDefault(match.Value, match.Value));

    private static string CasAssignment(string label, string parameter, string value)
        => parameter.Length == 0 ? $"{label}:={value}" : $"{label}({parameter}):={value}";
}
