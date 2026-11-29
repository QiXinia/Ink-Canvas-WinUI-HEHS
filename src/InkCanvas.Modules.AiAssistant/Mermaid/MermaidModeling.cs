using System.Numerics;
using Windows.Foundation;

namespace InkCanvas.Modules.AiAssistant.Mermaid;

internal static partial class MermaidParser
{
    private static MermaidScene UseCase(MermaidScene scene, List<Statement> rows)
    {
        var graph = new Graph { Direction = "LR" };
        var styles = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            string text = row.Text;
            if (Title(scene, text)) continue;
            if (Starts(text, "direction ")) { graph.Direction = Direction(text[10..]); continue; }
            if (text == "end") { graph.End(row); continue; }
            var boundary = Match(text, @"^systemBoundary\s+(.+)$");
            if (boundary.Success)
            {
                string label = boundary.Groups[1].Value;
                var match = Match(label, @"^(" + Id + @")\s*[\[(](.*?)[\])](?:\s*@\{.*\})?(?:::\w+)?$");
                if (match.Success) graph.Begin(match.Groups[1].Value, Label(match.Groups[2].Value));
                else graph.Begin(Label(label).Replace(' ', '_'), Label(label));
                continue;
            }
            var style = Match(text, @"^classDef\s+(\S+)\s+(.+)$");
            if (style.Success) { styles[style.Groups[1].Value] = style.Groups[2].Value; continue; }
            var relation = Match(text, @"^(" + Id + @")\s*(\.\.>|<\.\.|<\|--|--\|>)\s*(?::\s*(include|extend)\s+)?(" + Id + @")\s*$");
            if (relation.Success)
            {
                string symbol = relation.Groups[2].Value, label = relation.Groups[3].Value;
                graph.Link(Node(relation.Groups[1].Value), Node(relation.Groups[4].Value),
                    label.Length == 0 ? null : "«" + label + "»",
                    symbol.StartsWith('<') ? (symbol.StartsWith("<|") ? Tip.Hollow : Tip.Open) : Tip.None,
                    symbol.EndsWith('>') ? (symbol.EndsWith("|>") ? Tip.Hollow : Tip.Open) : Tip.None,
                    symbol.Contains("..", StringComparison.Ordinal) ? LineStyle.Dashed : LineStyle.Solid);
                continue;
            }
            bool actor = Starts(text, "actor ");
            if (actor) text = text[6..].TrimStart();
            var stereotype = Match(text, @"\s*<<(.*?)>>\s*$");
            if (stereotype.Success) text = text[..stereotype.Index].TrimEnd();
            if (text.StartsWith('"') && text.EndsWith('"'))
            {
                var quoted = Node("$usecase:" + row.Line);
                quoted.Name = Label(text);
                continue;
            }
            int attributes = Closing(text, 0, "@{");
            if (attributes >= 0)
            {
                int end = Closing(text, attributes + 2, "}");
                if (end < 0) throw row.Error("元素属性缺少结束符");
                text = text.Remove(attributes, end - attributes + 1).TrimEnd();
            }
            var left = FlowNodes(graph, ref text, row);
            if (left.Count != 1) throw row.Error();
            if (text.Length == 0)
            {
                left[0].Shape = actor ? Shape.Actor : left[0].Shape == Shape.Box ? Shape.Box : Shape.Ellipse;
                if (stereotype.Success) left[0].Detail = "«" + Label(stereotype.Groups[1].Value) + "»";
                continue;
            }
            var arrow = ReadArrow(ref text, row);
            GraphNode right = FlowNodes(graph, ref text, row).Single();
            if (text.Length > 0) throw row.Error("用例关系须独占一行");
            foreach (var node in new[] { left[0], right })
                if (node.Shape == Shape.Round) node.Shape = Shape.Ellipse;
            graph.Link(left[0], right, arrow.Label, arrow.Start, arrow.End, arrow.Style, arrow.Hidden ? -1 : arrow.Length);
        }
        if (graph.CurrentGroup >= 0) throw new FormatException("用例图边界缺少 end。");
        foreach (var node in graph.Nodes.Values)
            foreach (var name in node.Classes)
                if (styles.TryGetValue(name, out string style)) ApplyStyle(node, style);
        return GraphLayout(scene, graph);

        GraphNode Node(string id)
        {
            var node = graph.Node(id);
            if (node.Shape == Shape.Round) node.Shape = Shape.Ellipse;
            return node;
        }
    }

    private sealed record EventFrame(string Id, string Role, string Name, bool Reset, string Reference, string Data, string[] Links);

    private static MermaidScene EventModeling(MermaidScene scene, List<Statement> rows)
    {
        var frames = new List<EventFrame>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var blocks = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        List<string> active = null;
        foreach (var row in rows)
        {
            if (row.Text == "}" && active is not null) { active = null; continue; }
            if (active is not null) { active.Add(Label(row.Text)); continue; }
            if (Title(scene, row.Text)) continue;
            var data = Match(row.Text, @"^data\s+(" + Id + @")\s*\{$");
            if (data.Success)
            {
                active = [];
                if (!blocks.TryAdd(data.Groups[1].Value, active)) throw row.Error("数据块标识重复");
                continue;
            }
            var match = Match(row.Text, @"^(tf|timeframe|rf|resetframe)\s+(\d+)\s+([a-z]+)\s+(" + Id + @")\s*(?:\[\[([^\]]+)\]\]|\{(.*)\})?\s*((?:->>\s*\d+\s*)*)$");
            if (!match.Success) throw row.Error("无法识别事件建模时间帧");
            string id = match.Groups[2].Value;
            if (!ids.Add(id)) throw row.Error("时间帧标识重复");
            string role = match.Groups[3].Value.ToLowerInvariant() switch
            {
                "ui" => "UI", "cmd" or "command" => "Command", "evt" or "event" => "Event",
                "rmo" or "readmodel" => "Read model", "pcr" or "processor" => "Processor",
                _ => throw row.Error("时间帧类型无效"),
            };
            var links = match.Groups[7].Value.Split("->>", StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            frames.Add(new(id, role, match.Groups[4].Value, Starts(match.Groups[1].Value, "r"),
                match.Groups[5].Value, Label(match.Groups[6].Value), links));
        }
        if (active is not null) throw new FormatException("事件建模数据块缺少结束符。");
        if (frames.Count is 0 or > 130) throw new FormatException("事件建模需要 1 至 130 个时间帧。");
        var roles = frames.Select(frame => frame.Role).Distinct().ToArray();
        var positions = new Dictionary<string, Rect>();
        var captions = new List<(Rect Position, string Name, string Data, int Color)>();
        const float pitch = 207, rowHeight = 128, start = 116;
        float top = scene.Header + 20, width = start + frames.Count * pitch + 12;
        for (int i = 0; i < roles.Length; i++)
        {
            float y = top + i * rowHeight;
            scene.Box(new(10, y, width - 20, rowHeight), Shape.Box, Mark.Tint(i), Mark.Grid);
            scene.Text(new(15, y + 5, start - 20, rowHeight - 10), roles[i], 13, bold: true);
        }
        for (int i = 0; i < frames.Count; i++)
        {
            var frame = frames[i];
            int lane = Array.IndexOf(roles, frame.Role);
            float x = start + i * pitch, y = top + lane * rowHeight + 13;
            var rect = new Rect(x, y, 181, rowHeight - 26);
            positions[frame.Id] = rect;
            scene.Text(new(x, top - 20, 181, 18), frame.Id, 11, Mark.Muted);
            var details = frame.Reference.Length == 0 ? frame.Data : blocks.TryGetValue(frame.Reference, out var fields)
                ? string.Join('\n', fields) : throw new FormatException("找不到事件数据块 " + frame.Reference + "。");
            captions.Add((rect, frame.Name, details, lane));
        }
        for (int i = 0; i < frames.Count; i++)
        {
            var frame = frames[i];
            if (i > 0 && !frame.Reset) Draw(frames[i - 1].Id, frame.Id, LineStyle.Solid);
            foreach (var link in frame.Links) Draw(frame.Id, link, LineStyle.Dashed);
        }
        foreach (var (rect, name, fields, color) in captions)
        {
            scene.Box(rect, Shape.Round, Mark.Surface, Mark.Accent(color));
            scene.Text(new(rect.X + 5, rect.Y + 2, rect.Width - 10, fields.Length > 0 ? 35 : rect.Height - 4), name, 13, bold: true);
            scene.Text(new(rect.X + 8, rect.Y + 39, rect.Width - 16, rect.Height - 43), fields, 11, Mark.Muted, left: true);
        }
        return scene.Finish(width, top + roles.Length * rowHeight + 12);

        void Draw(string from, string to, LineStyle style)
        {
            if (!positions.TryGetValue(to, out var target)) throw new FormatException("时间帧引用不存在 " + to + "。");
            scene.Path(Route(positions[from], target, horizontal: true, from == to, 0, 0), end: Tip.Arrow, style: style);
        }
    }
}
