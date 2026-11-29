using System.Globalization;
using System.Numerics;
using Windows.Foundation;

namespace InkCanvas.Modules.AiAssistant.Mermaid;

internal static partial class MermaidParser
{
    private static MermaidScene Requirements(MermaidScene scene, List<Statement> rows)
    {
        var graph = new Graph();
        GraphNode active = null;
        foreach (var row in rows)
        {
            string text = row.Text;
            if (text == "}" && active is not null) { active = null; continue; }
            if (active is not null)
            {
                active.Members.Add(Label(text)); continue;
            }
            if (Title(scene, text)) continue;
            if (Starts(text, "direction ")) { graph.Direction = Direction(text[10..]); continue; }
            var declaration = Match(text, @"^(\w*requirement|element)\s+(.+?)\s*\{$");
            if (declaration.Success)
            {
                active = graph.Node(Label(declaration.Groups[2].Value));
                active.Shape = Shape.Box; active.Detail = "«" + declaration.Groups[1].Value.Replace('_', ' ') + "»"; continue;
            }
            var relation = Match(text, @"^(.+?)\s*(?<reverse><)?-\s*(contains|copies|derives|satisfies|verifies|refines|traces)\s*->?\s*(.+)$");
            if (!relation.Success) throw row.Error();
            var first = graph.Node(Label(relation.Groups[1].Value)); var last = graph.Node(Label(relation.Groups[3].Value));
            bool reverse = relation.Groups["reverse"].Success;
            graph.Link(reverse ? last : first, reverse ? first : last, relation.Groups[2].Value, end: Tip.Open, style: LineStyle.Dashed);
        }
        if (active is not null) throw new FormatException("需求声明缺少结束符。");
        return GraphLayout(scene, graph);
    }

    private static MermaidScene Architecture(MermaidScene scene, List<Statement> rows)
    {
        var graph = new Graph { Direction = "LR" };
        var groups = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (Title(scene, row.Text) || Starts(row.Text, "align ")) continue;
            var data = Match(row.Text, @"^(group|service|junction)\s+(" + Id + @")(?:\(([^)]+)\))?(?:\[(.+?)\])?(?:\s+in\s+(" + Id + "))?$");
            if (data.Success)
            {
                string kind = data.Groups[1].Value.ToLowerInvariant(), id = data.Groups[2].Value, icon = data.Groups[3].Value;
                string name = data.Groups[4].Success ? Label(data.Groups[4].Value) : id;
                graph.CurrentGroup = data.Groups[5].Success && groups.TryGetValue(data.Groups[5].Value, out int parent) ? parent : -1;
                if (kind == "group") { groups[id] = graph.Groups.Count; graph.Begin(id, name); }
                else
                {
                    var node = graph.Node(id); node.Name = name;
                    node.Shape = kind == "junction" ? Shape.Point : icon is "database" or "disk" ? Shape.Cylinder : Shape.Round;
                    if (kind == "service" && icon.Length > 0) node.Detail = icon;
                }
                graph.CurrentGroup = -1;
                continue;
            }
            var edge = Match(row.Text, @"^(" + Id + @")(?:\{group\})?:([TBLR])\s*(<)?--(>)?\s*([TBLR]):(" + Id + @")(?:\{group\})?$");
            if (!edge.Success) throw row.Error();
            bool vertical = edge.Groups[2].Value is "T" or "B";
            if (graph.Edges.Count == 0 && vertical) graph.Direction = "TB";
            graph.Link(graph.Node(edge.Groups[1].Value), graph.Node(edge.Groups[6].Value), start: edge.Groups[3].Success ? Tip.Arrow : Tip.None,
                end: edge.Groups[4].Success ? Tip.Arrow : Tip.None);
        }
        return GraphLayout(scene, graph);
    }

    private static MermaidScene C4(MermaidScene scene, List<Statement> rows)
    {
        var graph = new Graph { Direction = "TB" };
        foreach (var row in rows)
        {
            if (Title(scene, row.Text)) continue;
            if (row.Text == "}") { graph.End(row); continue; }
            var call = Match(row.Text, @"^(\w+)\s*\((.*)\)\s*(\{)?$");
            if (!call.Success) throw row.Error();
            string command = call.Groups[1].Value.ToLowerInvariant();
            var args = Split(call.Groups[2].Value, ',').Select(Label).ToArray();
            if (command.StartsWith("update", StringComparison.Ordinal) || command is "layout" or "layoutr") continue;
            if (args.Length < 2) throw row.Error();
            if (call.Groups[3].Success) { graph.Begin(args[0], args[1]); continue; }
            if (command.StartsWith("rel", StringComparison.Ordinal) || command == "birel")
            {
                graph.Link(graph.Node(args[0]), graph.Node(args[1]), string.Join("\n", args.Skip(2).Take(2)),
                    start: command == "birel" ? Tip.Open : Tip.None, end: Tip.Open, style: LineStyle.Dashed);
                continue;
            }
            if (!Starts(command, "person") && !Starts(command, "system") && !Starts(command, "container")
                && !Starts(command, "component") && !Starts(command, "deployment") && command != "enterprise_boundary")
                throw row.Error("不支持此 C4 元素");
            var node = graph.Node(args[0]); node.Name = args[1];
            node.Shape = command.Contains("_db", StringComparison.Ordinal) ? Shape.Cylinder : Starts(command, "person") ? Shape.Round : Shape.Box;
            node.Detail = string.Join("\n", args.Skip(2).Take(2));
            if (command.EndsWith("_ext", StringComparison.Ordinal)) node.Fill = Mark.Tint(5);
        }
        if (graph.CurrentGroup >= 0) throw new FormatException("C4 边界缺少结束符。");
        return GraphLayout(scene, graph);
    }

    private static MermaidScene Blocks(MermaidScene scene, List<Statement> rows)
    {
        int columns = 0;
        var graph = new Graph { Direction = "LR" };
        var cells = new List<(GraphNode Node, int Span, int Group)>();
        foreach (var row in rows)
        {
            string text = row.Text;
            if (Title(scene, text)) continue;
            if (text == "end") { graph.End(row); continue; }
            if (Starts(text, "columns "))
            {
                if (!int.TryParse(text[8..], out int count) || count is < 1 or > 32) throw row.Error("列数须介于 1 和 32");
                if (graph.CurrentGroup < 0) columns = count;
                continue;
            }
            if (Starts(text, "block:"))
            {
                string name = text[6..].Split(':')[0].Trim();
                graph.Begin(name, Label(name)); continue;
            }
            var style = Match(text, @"^style\s+(\S+)\s+(.+)$");
            if (style.Success) { ApplyStyle(graph.Node(style.Groups[1].Value), style.Groups[2].Value); continue; }
            while (text.Length > 0)
            {
                var nodes = FlowNodes(graph, ref text, row);
                if (nodes.Count != 1) throw row.Error();
                var node = nodes[0];
                if (FlowArrow.IsMatch(text) || text.StartsWith('<'))
                {
                    while (text.Length > 0)
                    {
                        var arrow = ReadArrow(ref text, row);
                        var to = FlowNodes(graph, ref text, row)[0];
                        graph.Link(node, to, arrow.Label, arrow.Start, arrow.End, arrow.Style);
                        node = to;
                    }
                    continue;
                }
                int span = 1;
                if (text.StartsWith(':'))
                {
                    var count = Match(text, @"^:(\d+)");
                    if (!count.Success || !int.TryParse(count.Groups[1].Value, out span) || span is < 1 or > 32) throw row.Error("块跨度无效");
                    text = text[count.Length..].TrimStart();
                }
                cells.Add((node.Id == "space" ? null : node, span, graph.CurrentGroup));
            }
        }
        if (graph.CurrentGroup >= 0) throw new FormatException("块图分组缺少 end。");
        if (cells.Count == 0) return GraphLayout(scene, graph);
        columns = columns == 0 ? Math.Clamp(cells.Sum(cell => cell.Span), 1, 32) : columns;
        float width = Math.Min(270, cells.Where(cell => cell.Node is not null).Select(cell => DiagramText.Width(cell.Node.Caption) + 26).DefaultIfEmpty(104).Max());
        width = Math.Max(104, width);
        float height = 66, gap = 24;
        int col = 0, line = 0;
        var positions = new Dictionary<GraphNode, Rect>();
        var groups = new Rect?[graph.Groups.Count];
        foreach (var cell in cells)
        {
            int span = Math.Min(columns, cell.Span);
            if (col + span > columns) { col = 0; line++; }
            var rect = new Rect(20 + col * (width + gap), scene.Header + 24 + line * (height + gap), span * (width + gap) - gap, height);
            if (cell.Node is { } node)
            {
                positions[node] = rect;
                if (cell.Group >= 0) groups[cell.Group] = Union(groups[cell.Group], rect);
            }
            col += span;
        }
        foreach (var edge in graph.Edges)
        {
            if (!positions.ContainsKey(edge.From) || !positions.ContainsKey(edge.To))
                throw new FormatException("块图连线引用了未摆放的节点。");
        }
        for (int i = 0; i < groups.Length; i++)
            if (groups[i] is { } rect)
            {
                scene.Box(new(rect.X - 8, rect.Y - 21, rect.Width + 16, rect.Height + 28), Shape.Round, Mark.Surface, Mark.Outline);
                scene.Text(new(rect.X, rect.Y - 19, rect.Width, 18), graph.Groups[i].Name, 12, left: true, bold: true);
            }
        foreach (var edge in graph.Edges)
        {
            var from = positions[edge.From]; var to = positions[edge.To];
            var points = Route(from, to, from.Y == to.Y, edge.From == edge.To, 0, 0);
            scene.Path(points, start: edge.Start, end: edge.End, style: edge.Style);
            var center = (points[0] + points[^1]) / 2;
            scene.Text(new(center.X - 38, center.Y - 24, 76, 22), edge.Label, 11);
        }
        foreach (var (node, rect) in positions)
        {
            scene.Box(rect, node.Shape, node.Fill, node.Stroke);
            scene.Text(new(rect.X + 8, rect.Y + 4, rect.Width - 16, rect.Height - 8), node.Caption, 14, node.Ink, bold: true);
        }
        return scene.Finish(columns * (width + gap) + 16, scene.Header + 20 + (line + 1) * (height + gap));
    }

    private static MermaidScene Packet(MermaidScene scene, List<Statement> rows)
    {
        var fields = new List<(int First, int Last, string Name)>();
        int last = -1;
        foreach (var row in rows)
        {
            if (Title(scene, row.Text)) continue;
            var matches = Match(row.Text, @"^\s*(\+?)(\d+)(?:\s*-\s*(\d+))?\s*:\s*(.+)$");
            if (!matches.Success || !int.TryParse(matches.Groups[2].Value, out int start)) throw row.Error("数据包字段缺少有效位编号");
            int end = matches.Groups[3].Success && int.TryParse(matches.Groups[3].Value, out int explicitEnd) ? explicitEnd : start;
            if (matches.Groups[1].Success && matches.Groups[1].Length > 0)
            { end = start + last; start = last + 1; }
            if (start <= last || start > end || end >= 4096) throw row.Error("数据包位编号重叠或超限");
            fields.Add((start, end, Label(matches.Groups[4].Value))); last = end;
        }
        if (fields.Count == 0) throw new FormatException("数据包图没有字段。");
        const int bits = 32;
        const float bitWidth = 24, height = 49, left = 36;
        float top = scene.Header + 24;
        for (int i = 0; i < bits; i++)
            scene.Text(new(left + i * bitWidth, top - 22, bitWidth, 20), i.ToString(CultureInfo.InvariantCulture), 11, Mark.Muted);
        for (int line = 0; line <= last / bits; line++)
        {
            scene.Box(new(left, top + line * height, bits * bitWidth, height - 3), Shape.Box, Mark.Surface, Mark.Grid);
            scene.Text(new(1, top + line * height, left - 4, height - 3), (line * bits).ToString(CultureInfo.InvariantCulture), 10, Mark.Muted);
        }
        for (int i = 0; i < fields.Count; i++)
        {
            var (start, end, name) = fields[i];
            while (start <= end)
            {
                int count = Math.Min(bits - start % bits, end - start + 1);
                var rect = new Rect(left + start % bits * bitWidth, top + start / bits * height, count * bitWidth, height - 3);
                scene.Box(rect, Shape.Box, Mark.Tint(i), Mark.Outline);
                scene.Text(new(rect.X + 2, rect.Y + 1, rect.Width - 4, rect.Height - 2), name, count < 3 ? 10 : 13);
                start += count;
            }
        }
        return scene.Finish(left + bits * bitWidth + 16, top + (last / bits + 1) * height + 15);
    }

    private static MermaidScene Kanban(MermaidScene scene, List<Statement> rows)
    {
        var columns = new List<(string Name, int Indent, List<(string Title, string Details)> Cards)>();
        foreach (var row in rows)
        {
            if (Title(scene, row.Text)) continue;
            var match = Match(row.Text, @"^(" + Id + @")\s*\[(.*?)\]\s*(?:@\{(.*)\})?$");
            if (!match.Success) throw row.Error("看板需要列表或任务标签");
            string name = Label(match.Groups[2].Value);
            if (columns.Count == 0 || row.Indent <= columns[^1].Indent) { columns.Add((name, row.Indent, [])); continue; }
            var fields = Split(match.Groups[3].Value, ',').Select(Label).Where(field => field.Length > 0);
            columns[^1].Cards.Add((name, string.Join("  ·  ", fields)));
        }
        if (columns.Count is 0 or > 50) throw new FormatException("看板需要 1 至 50 栏。");
        const float width = 211, gap = 15;
        float bottom = scene.Header + 68;
        for (int i = 0; i < columns.Count; i++)
        {
            var column = columns[i];
            float x = 14 + i * (width + gap), top = scene.Header, y = top + 43;
            var cards = column.Cards.Select(item =>
            {
                string title = DiagramText.Wrap(item.Title, width - 36), detail = DiagramText.Wrap(item.Details, width - 36, 11);
                return (title, detail, h1: DiagramText.Height(title), h2: detail.Length == 0 ? 0 : DiagramText.Height(detail, 11));
            }).ToArray();
            float height = cards.Sum(card => card.h1 + card.h2 + 20) + 52;
            scene.Box(new(x, top, width, height), Shape.Round, Mark.Tint(i), Mark.Grid);
            scene.Text(new(x + 12, top + 3, width - 24, 33), column.Name, 15, bold: true, left: true);
            foreach (var (title, detail, h1, h2) in cards)
            {
                scene.Box(new(x + 8, y, width - 16, h1 + h2 + 13), Shape.Round, Mark.Surface, Mark.Outline);
                scene.Text(new(x + 15, y + 5, width - 30, h1), title, 14, bold: true, left: true);
                scene.Text(new(x + 15, y + 5 + h1, width - 30, h2), detail, 11, Mark.Muted, left: true);
                y += h1 + h2 + 20;
            }
            bottom = Math.Max(bottom, top + height);
        }
        return scene.Finish(22 + columns.Count * (width + gap), bottom + 14);
    }
}
