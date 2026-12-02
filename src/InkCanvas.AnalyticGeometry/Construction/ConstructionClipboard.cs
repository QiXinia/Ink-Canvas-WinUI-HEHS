using System.Text.RegularExpressions;
using InkCanvas.AnalyticGeometry.Algebra;

namespace InkCanvas.AnalyticGeometry.Construction;

public sealed record ConstructionClipboard(string SelectedLabel, List<ConstructionObject> Objects, List<ConstructionTool> Tools);

public sealed partial class ConstructionDocument
{
    private static readonly Regex ClipboardTokens = new(@"""(?:\\.|[^""\\])*""|[\p{L}_][\p{L}\d_]*",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public ConstructionClipboard CopyConstruction(string label)
    {
        var source = State.Objects.ToDictionary(item => item.Label, StringComparer.Ordinal);
        if (!source.ContainsKey(label)) throw new FormatException("请选择要复制的构造对象。");
        var names = source.Keys.ToHashSet(StringComparer.Ordinal);
        var referenced = new HashSet<string>(StringComparer.Ordinal);
        var tools = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>();
        pending.Push(label);
        while (pending.TryPop(out string name))
        {
            if (!referenced.Add(name)) continue;
            var item = source[name];
            FindTools(item.Definition);
            FindTools(item.VisibilityCondition);
            foreach (string reference in ConstructionKernel.GetReferences(State, item, names)) pending.Push(reference);
            foreach (string reference in ConstructionKernel.GetReferences(State, item with { Definition = item.VisibilityCondition }, names))
                pending.Push(reference);
        }
        return new(label, State.Objects.Where(item => referenced.Contains(item.Label)).ToList(),
            State.Tools.Where(tool => tools.Contains(tool.Name)).ToList());

        void FindTools(string expression)
        {
            foreach (var tool in State.Tools)
            {
                if (tools.Contains(tool.Name) || !Regex.IsMatch(expression, @"(?<![\p{L}\d_])" + Regex.Escape(tool.Name) + @"\s*[\(\[]"))
                    continue;
                tools.Add(tool.Name);
                FindTools(tool.Definition);
            }
        }
    }

    public string PasteConstruction(ConstructionClipboard clipboard, bool secondary = false)
    {
        if (clipboard is null || clipboard.SelectedLabel is null) throw new FormatException("剪贴板中没有有效的构造。");
        var copied = new ConstructionSnapshot { Objects = clipboard.Objects, Tools = clipboard.Tools };
        Validate(copied);
        var source = copied.Objects.ToDictionary(item => item.Label, StringComparer.Ordinal);
        if (!source.ContainsKey(clipboard.SelectedLabel)) throw new FormatException("剪贴板缺少选中的构造。");
        var objects = State.Objects.ToList();
        var tools = State.Tools.ToList();
        var byId = objects.GroupBy(item => item.Id).ToDictionary(group => group.Key, group => group.First());
        var names = objects.Select(item => item.Label).ToHashSet(StringComparer.Ordinal);
        var copiedNames = source.Keys.ToHashSet(StringComparer.Ordinal);
        var toolNames = tools.Select(item => item.Name).Concat(names).Concat(copiedNames).ToHashSet(StringComparer.Ordinal);
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        var macroMap = new Dictionary<string, string>(StringComparer.Ordinal);
        var newTools = new List<ConstructionTool>();
        foreach (var tool in copied.Tools)
        {
            var previous = tools.FirstOrDefault(item => item.Name == tool.Name);
            if (previous is not null && previous.Definition == tool.Definition && previous.Inputs.SequenceEqual(tool.Inputs)) continue;
            string name = Unique(tool.Name, toolNames);
            macroMap.Add(tool.Name, name);
            newTools.Add(tool with { Name = name });
        }
        foreach (var item in copied.Objects)
        {
            if (item.Label != clipboard.SelectedLabel && byId.TryGetValue(item.Id, out var ancestor))
            {
                map.Add(item.Label, ancestor.Label);
                continue;
            }
            map.Add(item.Label, Unique(item.Label, names));
        }
        foreach (var tool in newTools)
            tools.Add(tool with { Definition = Rewrite(tool.Definition, tool.Inputs.ToHashSet(StringComparer.Ordinal)) });
        foreach (var item in copied.Objects)
        {
            bool selected = item.Label == clipboard.SelectedLabel;
            if (!selected && byId.ContainsKey(item.Id)) continue;
            objects.Add(item with
            {
                Id = Guid.NewGuid(), Label = map[item.Label],
                Definition = Rewrite(SpreadsheetReferences.Expand(item.Definition, copiedNames)),
                VisibilityCondition = Rewrite(SpreadsheetReferences.Expand(item.VisibilityCondition, copiedNames)),
                Visible = item.Visible && selected,
                ShowInSecondaryGraphics = secondary,
                HideInPrimaryGraphics = secondary,
                OnClick = "", OnUpdate = "", OnChange = "", OnSelect = "", OnDeselect = "",
                OnMouseOver = "", OnMouseOut = "", OnDragStart = "", OnDragEnd = "",
            });
        }
        Commit(State with { Objects = objects, Tools = tools });
        return map[clipboard.SelectedLabel];

        string Rewrite(string definition, IReadOnlySet<string> bound = null)
        {
            var locals = bound is null ? new HashSet<string>(StringComparer.Ordinal) : new HashSet<string>(bound, StringComparer.Ordinal);
            if (MathSyntax.Call(definition, out string command, out var args))
            {
                int variable = command.ToLowerInvariant() switch
                {
                    "function" or "sequence" or "zip" => 1,
                    "curve" => args.Length - 3,
                    _ => -1,
                };
                if (variable >= 0 && variable < args.Length && MathSyntax.Identifier(args[variable])) locals.Add(args[variable]);
            }
            return ClipboardTokens.Replace(definition, match =>
            {
                string name = match.Value;
                if (locals.Contains(name) || name[0] == '"') return name;
                var tail = definition.AsSpan(match.Index + match.Length).TrimStart();
                if (tail.StartsWith("(") || tail.StartsWith("["))
                {
                    if (macroMap.TryGetValue(name, out string macro)) return macro;
                    if (!source.TryGetValue(name, out var obj) || !MathSyntax.Call(obj.Definition, out string function, out _)
                        || !function.Equals("Function", StringComparison.OrdinalIgnoreCase)) return name;
                }
                return map.GetValueOrDefault(name, name);
            });
        }

        static string Unique(string requested, HashSet<string> used)
        {
            if (requested is not ("x" or "y" or "z") && used.Add(requested)) return requested;
            string prefix = requested[..Math.Min(28, requested.Length)] + "_";
            for (int index = 1; ; index++)
            {
                string name = prefix + index;
                if (used.Add(name)) return name;
            }
        }
    }
}
