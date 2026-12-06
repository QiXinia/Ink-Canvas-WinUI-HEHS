using InkCanvas.Core.Localization;

namespace InkCanvas.Modules.AiAssistant.Mermaid;

internal static partial class MermaidParser
{
    private static MermaidScene State(MermaidScene scene, List<Statement> rows)
    {
        var graph = new Graph();
        foreach (var row in rows)
        {
            string text = row.Text;
            if (Title(scene, text)) continue;
            if (Starts(text, "direction ")) { graph.Direction = Direction(text[10..]); continue; }
            if (text == "}") { graph.End(row); continue; }
            var transition = Match(text, @"^(\[\*\]|" + Id + @")\s*-->\s*(\[\*\]|" + Id + @")(?:\s*:\s*(.+))?$");
            if (transition.Success)
            {
                var source = StateNode(transition.Groups[1].Value, true);
                var target = StateNode(transition.Groups[2].Value, false);
                graph.Link(source, target, Label(transition.Groups[3].Value));
                continue;
            }
            var state = Match(text, "^state\\s+(?:\"([^\"]+)\"\\s+as\\s+)?(" + Id + @")\s*(\{|<<[\w-]+>>)?$");
            if (state.Success)
            {
                string id = state.Groups[2].Value;
                var node = graph.Node(id);
                if (state.Groups[1].Success) node.Name = Label(state.Groups[1].Value);
                if (state.Groups[3].Value == "{") graph.Begin(id, node.Name);
                else if (state.Groups[3].Value is "<<choice>>" or "<<fork>>" or "<<join>>") node.Shape = Shape.Diamond;
                continue;
            }
            var description = Match(text, @"^(" + Id + @")\s*:\s*(.+)$");
            if (description.Success) { graph.Node(description.Groups[1].Value).Detail = Label(description.Groups[2].Value); continue; }
            var note = Match(text, @"^note\s+(?:left|right)\s+of\s+(" + Id + @")\s*:\s*(.+)$");
            if (note.Success) { GraphNote(graph, row, note.Groups[2].Value, note.Groups[1].Value); continue; }
            if (text == "--") continue;
            throw row.Error();
        }
        if (graph.CurrentGroup >= 0) throw new FormatException("状态图分组缺少结束符。");
        return GraphLayout(scene, graph);

        GraphNode StateNode(string id, bool start)
        {
            if (id != "[*]") return graph.Node(id);
            var node = graph.Node((start ? "$start" : "$end") + graph.CurrentGroup);
            node.Name = start ? Loc.T("modules.ai.mermaid.start") : Loc.T("modules.ai.mermaid.end");
            node.Shape = start ? Shape.Point : Shape.DoubleCircle;
            return node;
        }
    }

    private static MermaidScene Classes(MermaidScene scene, List<Statement> rows)
    {
        var graph = new Graph();
        GraphNode active = null;
        foreach (var row in rows)
        {
            string text = row.Text;
            if (text == "}" && active is not null) { active = null; continue; }
            if (active is not null) { AddMember(active, text); continue; }
            if (text == "}") { graph.End(row); continue; }
            if (Title(scene, text)) continue;
            if (Starts(text, "direction ")) { graph.Direction = Direction(text[10..]); continue; }
            var group = Match(text, @"^namespace\s+(.+?)\s*\{$");
            if (group.Success) { graph.Begin(group.Groups[1].Value, Label(group.Groups[1].Value)); continue; }
            var declaration = Match(text, "^class\\s+(" + Id + ")(~[^~]+~)?(?:\\s*\\[\"(.*?)\"\\])?\\s*(\\{)?$");
            if (declaration.Success)
            {
                var node = graph.Node(declaration.Groups[1].Value);
                node.Name = declaration.Groups[3].Success ? Label(declaration.Groups[3].Value) : node.Id
                    + declaration.Groups[2].Value.Replace('~', ' ').TrimEnd().Insert(0, declaration.Groups[2].Success ? " " : "");
                node.Shape = Shape.Box;
                if (declaration.Groups[4].Success) active = node;
                continue;
            }
            var member = Match(text, @"^(" + Id + @")\s*:\s*(.+)$");
            if (member.Success) { AddMember(graph.Node(member.Groups[1].Value), member.Groups[2].Value); continue; }
            var annotation = Match(text, @"^<<(.*?)>>\s+(" + Id + ")$");
            if (annotation.Success) { graph.Node(annotation.Groups[2].Value).Detail = "«" + annotation.Groups[1].Value + "»"; continue; }
            var link = Match(text, "^(" + Id + ")\\s*(?:\"([^\"]*)\"\\s*)?(<\\||<|\\*|o|\\+)?(--|\\.\\.)(\\|>|>|\\*|o|\\+)?\\s*(?:\"([^\"]*)\"\\s*)?(" + Id + @")(?:\s*:\s*(.+))?$");
            if (link.Success)
            {
                string label = string.Join("  ", new[] { link.Groups[2].Value, link.Groups[8].Value, link.Groups[6].Value }.Where(value => value.Length > 0));
                graph.Link(graph.Node(link.Groups[1].Value), graph.Node(link.Groups[7].Value), label,
                    ClassTip(link.Groups[3].Value), ClassTip(link.Groups[5].Value), link.Groups[4].Value == ".." ? LineStyle.Dashed : LineStyle.Solid);
                continue;
            }
            var note = Match(text, "^note(?:\\s+for\\s+(" + Id + "))?\\s+\"(.*)\"$");
            if (note.Success) { GraphNote(graph, row, note.Groups[2].Value, note.Groups[1].Value); continue; }
            if (Starts(text, "click ") || Starts(text, "link ") || Starts(text, "callback ")) continue;
            throw row.Error();
        }
        if (active is not null || graph.CurrentGroup >= 0) throw new FormatException("类图声明缺少结束符。");
        return GraphLayout(scene, graph);
    }

    private static void AddMember(GraphNode node, string text)
    {
        node.Shape = Shape.Box;
        text = Label(text).Replace("~", " ", StringComparison.Ordinal);
        if (text.StartsWith("<<", StringComparison.Ordinal) && text.EndsWith(">>", StringComparison.Ordinal)) node.Detail = "«" + text[2..^2] + "»";
        else if (text.Contains('(')) node.Methods.Add(text);
        else node.Members.Add(text);
    }

    private static Tip ClassTip(string symbol) => symbol switch
    {
        "<|" or "|>" => Tip.Hollow, "<" or ">" => Tip.Open,
        "*" => Tip.Diamond, "o" => Tip.HollowDiamond, _ => Tip.None,
    };

    private static void GraphNote(Graph graph, Statement row, string text, string target)
    {
        var note = graph.Node("$note" + row.Line);
        note.Name = Label(text); note.Shape = Shape.Note; note.Fill = Mark.Tint(3);
        if (!string.IsNullOrEmpty(target)) graph.Link(graph.Node(target), note, end: Tip.None, style: LineStyle.Dashed);
    }

    private static MermaidScene Entities(MermaidScene scene, List<Statement> rows)
    {
        var graph = new Graph();
        GraphNode active = null;
        const string entity = "(?:\"([^\"]+)\"|(" + Id + "))";
        foreach (var row in rows)
        {
            string text = row.Text;
            if (text == "}" && active is not null) { active = null; continue; }
            if (active is not null)
            {
                if (!Match(text, @"^\S+\s+\S+").Success) throw row.Error("实体属性需要类型和名称");
                active.Members.Add(Label(text)); continue;
            }
            if (Title(scene, text)) continue;
            if (Starts(text, "direction ")) { graph.Direction = Direction(text[10..]); continue; }
            var relation = Match(text, "^" + entity + @"\s*([|o}{]{2})(--|\.\.)([|o}{]{2})\s*" + entity + @"\s*:\s*(.+)$");
            if (relation.Success)
            {
                graph.Link(Entity(relation.Groups[1].Value + relation.Groups[2].Value),
                    Entity(relation.Groups[6].Value + relation.Groups[7].Value), Label(relation.Groups[8].Value),
                    Cardinal(relation.Groups[3].Value), Cardinal(relation.Groups[5].Value),
                    relation.Groups[4].Value == ".." ? LineStyle.Dashed : LineStyle.Solid);
                continue;
            }
            var node = Match(text, "^" + entity + @"(?:\s*\[([^\]]+)\])?\s*(\{)?$");
            if (!node.Success) throw row.Error();
            var item = Entity(node.Groups[1].Value + node.Groups[2].Value);
            if (node.Groups[3].Success) item.Name = Label(node.Groups[3].Value);
            if (node.Groups[4].Success) active = item;
        }
        if (active is not null) throw new FormatException("实体属性缺少结束符。");
        return GraphLayout(scene, graph);

        GraphNode Entity(string id) { var node = graph.Node(id); node.Shape = Shape.Box; return node; }
        static Tip Cardinal(string symbol) => (symbol.Contains('o'), symbol.Contains('{') || symbol.Contains('}')) switch
        {
            (false, false) => Tip.One, (true, false) => Tip.OptionalOne, (false, true) => Tip.Many, _ => Tip.OptionalMany,
        };
    }

    private static MermaidScene MindMap(MermaidScene scene, List<Statement> rows)
    {
        var graph = new Graph { Direction = "LR" };
        var ancestors = new Stack<(int Indent, GraphNode Node)>();
        int index = 0;
        foreach (var row in rows)
        {
            if (Title(scene, row.Text)) continue;
            if (Starts(row.Text, "::icon(") || Starts(row.Text, ":::")) continue;
            string text = row.Text;
            var match = FlowId.Match(text);
            var node = graph.Node("n" + index++);
            node.Name = Label(text);
            string suffix = match.Success ? text[match.Length..].TrimStart() : "";
            foreach (var (open, close, shape) in FlowShapes)
            {
                if (!suffix.StartsWith(open, StringComparison.Ordinal) || !suffix.EndsWith(close, StringComparison.Ordinal)) continue;
                node.Name = Label(suffix[open.Length..^close.Length]); node.Shape = shape; break;
            }
            while (ancestors.TryPeek(out var parent) && parent.Indent >= row.Indent) ancestors.Pop();
            if (ancestors.TryPeek(out var previous))
            {
                graph.Link(previous.Node, node, end: Tip.None);
                node.Fill = ancestors.Count == 1 ? Mark.Tint(index % 8) : previous.Node.Fill;
            }
            else node.Fill = Mark.Tint(0);
            ancestors.Push((row.Indent, node));
        }
        return GraphLayout(scene, graph);
    }
}
