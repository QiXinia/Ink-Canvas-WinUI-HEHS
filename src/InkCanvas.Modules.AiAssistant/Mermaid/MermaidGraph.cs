using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using Windows.Foundation;

namespace InkCanvas.Modules.AiAssistant.Mermaid;

internal static partial class MermaidParser
{
    private sealed class GraphNode(string id, int group)
    {
        public string Id { get; } = id;
        public string Name = id;
        public string Detail;
        public readonly List<string> Members = [];
        public readonly List<string> Methods = [];
        public readonly List<string> Classes = [];
        public Shape Shape = Shape.Round;
        public Mark? Fill, Stroke, Ink;
        public int Group = group;
        public string Caption => string.Join('\n', new[] { Name, Detail }.Where(text => !string.IsNullOrEmpty(text)));
    }

    private sealed record Edge(GraphNode From, GraphNode To, string Label, Tip Start, Tip End,
        LineStyle Style = LineStyle.Solid, int Length = 1)
    {
        public readonly List<string> Classes = [];
        public Mark? Ink { get; set; }
        public Mark? LabelInk { get; set; }
        public float? Width { get; set; }
        public float[] Dashes { get; set; }
        public string Curve { get; set; }
        public float DashSpeed { get; set; }
        public int Step { get; set; }
    }

    private sealed record Group(string Id, string Name, int Parent)
    {
        public string Direction { get; set; }
        public bool Collapsed { get; set; }
        public Mark? Fill, Stroke, Ink;
    }
    private sealed class Graph
    {
        public readonly Dictionary<string, GraphNode> Nodes = new(StringComparer.Ordinal);
        public readonly List<Edge> Edges = [];
        public readonly List<Group> Groups = [];
        public string Direction = "TB";
        public bool Swimlane;
        public bool Compound;
        public int CurrentGroup = -1;
        public GraphNode Node(string id)
        {
            if (!Nodes.TryGetValue(id, out var node))
            {
                if (Nodes.Count >= 384) throw new FormatException("Mermaid 节点超过 384。");
                Nodes.Add(id, node = new(id, CurrentGroup));
            }
            else if (node.Group < 0 && CurrentGroup >= 0) node.Group = CurrentGroup;
            return node;
        }
        public Edge Link(GraphNode from, GraphNode to, string label = null, Tip start = Tip.None, Tip end = Tip.Arrow,
            LineStyle style = LineStyle.Solid, int length = 1)
        {
            if (Edges.Count >= 768) throw new FormatException("Mermaid 连线超过 768。");
            var edge = new Edge(from, to, label, start, end, style, Math.Clamp(length, -1, 7));
            Edges.Add(edge);
            return edge;
        }
        public void Begin(string id, string name) { Groups.Add(new(id, name, CurrentGroup)); CurrentGroup = Groups.Count - 1; }
        public void End(Statement row)
        {
            if (CurrentGroup < 0) throw row.Error("分组结束符缺少对应的声明");
            CurrentGroup = Groups[CurrentGroup].Parent;
        }
    }

    private static readonly Regex FlowId = new(@"^[\p{L}\p{N}_][\p{L}\p{N}_.-]*?(?=\s|[\[({<>&;:@]|\z|--|==|-\.|~~~)",
        RegexOptions.CultureInvariant);
    private static readonly Regex FlowArrow = new(@"^(?<start>[<ox])?(?<line>-\.+-+|={2,}|-{2,}|~{3,})(?<end>[>ox])?",
        RegexOptions.CultureInvariant);
    private static readonly Regex EdgeId = new("^(" + Id + @")@\s*(?=[<ox~=-])", RegexOptions.CultureInvariant);
    private static readonly (string Open, string Close, Shape Shape)[] FlowShapes = [
        ("(((", ")))", Shape.DoubleCircle), ("((", "))", Shape.Circle), ("([", "])", Shape.Pill),
        ("[(", ")]", Shape.Cylinder), ("{{", "}}", Shape.Hexagon), ("[[", "]]", Shape.Box),
        ("[/", "/]", Shape.Slant), ("[\\", "\\]", Shape.Slant), ("{", "}", Shape.Diamond),
        ("(", ")", Shape.Round), ("[", "]", Shape.Box), (" >", "]", Shape.Note),
    ];

    private static MermaidScene Flow(MermaidScene scene, List<Statement> lines, string options, bool swimlane = false)
    {
        var graph = new Graph { Direction = Direction(options), Swimlane = swimlane, Compound = !swimlane };
        var knownEdges = new Dictionary<string, List<Edge>>(StringComparer.Ordinal);
        var metadata = new List<(Statement Row, string Id, string Data, int Group)>();
        var styles = new Dictionary<string, string>(StringComparer.Ordinal);
        var assignments = new List<(string[] Ids, string Name)>();
        var direct = new List<(string Id, string Style)>();
        var edgeStyles = new List<(string Indices, string Style)>();
        foreach (var row in lines)
        {
            string text = row.Text;
            if (Title(scene, text)) continue;
            var command = Match(text, @"^(subgraph|classDef|class|style|linkStyle|direction|click)\s+(.+)$");
            if (text == "end") { graph.End(row); continue; }
            if (command.Success)
            {
                string value = command.Groups[2].Value;
                string key = command.Groups[1].Value.ToLowerInvariant();
                if (key == "direction")
                {
                    if (graph.CurrentGroup < 0) graph.Direction = Direction(value);
                    else graph.Groups[graph.CurrentGroup].Direction = Direction(value);
                    continue;
                }
                if (key == "click") continue;
                if (key == "subgraph")
                {
                    var group = Match(value, @"^(" + Id + @")\s*\[(.+?)\](?:\s*@\{(.*)\})?$");
                    var shortForm = group.Success ? null : Match(value, @"^(.+?)(?:\s*@\{(.*)\})?$");
                    string groupId = group.Success ? group.Groups[1].Value : Label(shortForm.Groups[1].Value);
                    if (graph.Groups.Any(existing => existing.Id == groupId)) throw row.Error("子图标识重复");
                    graph.Begin(groupId, group.Success ? Label(group.Groups[2].Value) : groupId);
                    string attributes = group.Success ? group.Groups[3].Value : shortForm.Groups[2].Value;
                    graph.Groups[^1].Collapsed = Attributes(attributes).Any(field => field.Key == "view" && field.Value == "collapsed");
                    continue;
                }
                var pair = Match(value, @"^([^\s,]+(?:\s*,\s*[^\s,]+)*)\s+(.+)$");
                if (!pair.Success) throw row.Error();
                string ids = pair.Groups[1].Value, data = pair.Groups[2].Value.TrimEnd(';');
                if (key == "classdef") foreach (string id in ids.Split(',', StringSplitOptions.TrimEntries)) styles[id] = data;
                else if (key == "class") assignments.Add((ids.Split(','), data));
                else if (key == "style") direct.Add((ids, data));
                else edgeStyles.Add((ids, data));
                continue;
            }

            var declaration = Match(text, @"^(" + Id + @")\s*@\{");
            if (declaration.Success && Closing(text, declaration.Length, "}") == text.Length - 1)
            {
                metadata.Add((row, declaration.Groups[1].Value, text[declaration.Length..^1], graph.CurrentGroup));
                continue;
            }
            var left = FlowNodes(graph, ref text, row);
            while (text.Length > 0)
            {
                var edgeId = EdgeId.Match(text);
                if (edgeId.Success) text = text[edgeId.Length..];
                var arrow = ReadArrow(ref text, row);
                var right = FlowNodes(graph, ref text, row);
                foreach (var a in left)
                    foreach (var b in right)
                    {
                        string id = edgeId.Success ? edgeId.Groups[1].Value : null;
                        var edge = graph.Link(a, b, arrow.Label, arrow.Start, arrow.End, arrow.Style, arrow.Hidden ? -1 : arrow.Length);
                        if (id is null) continue;
                        if (!knownEdges.TryGetValue(id, out var sameId)) knownEdges[id] = sameId = [];
                        sameId.Add(edge);
                    }
                left = right;
            }
        }
        var edgeAttributes = new List<(List<Edge> Edges, string Data)>();
        foreach (var (row, id, data, scope) in metadata)
        {
            if (knownEdges.TryGetValue(id, out var edges))
            {
                edgeAttributes.Add((edges, data));
                continue;
            }
            if (graph.Groups.FirstOrDefault(group => group.Id == id) is { } group)
            {
                foreach (var field in Attributes(data))
                    if (field.Key == "view") group.Collapsed = field.Value == "collapsed";
                continue;
            }
            graph.CurrentGroup = scope;
            var node = graph.Node(id);
            graph.CurrentGroup = -1;
            ApplyNodeAttributes(node, data, row);
        }
        foreach (var (ids, style) in assignments)
            foreach (var raw in ids)
            {
                string id = raw.Trim();
                if (knownEdges.TryGetValue(id, out var edges))
                    foreach (var edge in edges) edge.Classes.Add(style);
                else if (graph.Groups.FirstOrDefault(group => group.Id == id) is { } group && styles.TryGetValue(style, out var css)) ApplyGroupStyle(group, css);
                else graph.Node(id).Classes.Add(style);
            }
        foreach (var node in graph.Nodes.Values)
        {
            if (styles.TryGetValue("default", out var standard)) ApplyStyle(node, standard);
            foreach (var style in node.Classes)
                if (styles.TryGetValue(style, out var css)) ApplyStyle(node, css);
        }
        foreach (var (id, style) in direct)
        {
            if (graph.Groups.FirstOrDefault(group => group.Id == id) is { } group) ApplyGroupStyle(group, style);
            else if (graph.Nodes.TryGetValue(id, out var node)) ApplyStyle(node, style);
        }
        foreach (var edge in graph.Edges)
            foreach (var name in edge.Classes)
                if (styles.TryGetValue(name, out var css)) ApplyEdgeStyle(edge, css);
        foreach (var (id, style) in direct)
            if (knownEdges.TryGetValue(id, out var edges)) foreach (var edge in edges) ApplyEdgeStyle(edge, style);
        foreach (var (indices, style) in edgeStyles)
        {
            if (indices == "default") foreach (var edge in graph.Edges) ApplyEdgeStyle(edge, style);
            else foreach (var value in indices.Split(','))
                if (int.TryParse(value, out int index) && (uint)index < (uint)graph.Edges.Count) ApplyEdgeStyle(graph.Edges[index], style);
        }
        foreach (var (edges, data) in edgeAttributes)
        {
            var attributes = Attributes(data).ToLookup(field => field.Key, field => field.Value);
            string animation = attributes["animation"].LastOrDefault()?.ToLowerInvariant();
            string curve = attributes["curve"].LastOrDefault();
            bool? animate = bool.TryParse(attributes["animate"].LastOrDefault(), out bool enabled) ? enabled : null;
            bool hasStep = int.TryParse(attributes["step"].LastOrDefault(), CultureInfo.InvariantCulture, out int step);
            foreach (var edge in edges)
            {
                if (curve is not null) edge.Curve = curve;
                if (animation is "slow" or "fast" || animate == true) edge.DashSpeed = animation == "slow" ? 14 : 45;
                if (animate == false) edge.DashSpeed = 0;
                if (hasStep && step > 0) edge.Step = step;
            }
        }
        if (graph.CurrentGroup >= 0) throw new FormatException("流程图分组缺少 end。");
        return GraphLayout(scene, graph);
    }

    private static List<GraphNode> FlowNodes(Graph graph, ref string data, Statement row)
    {
        var nodes = new List<GraphNode>();
        while (true)
        {
            string text = data.TrimStart();
            var id = FlowId.Match(text);
            if (!id.Success) throw row.Error("缺少有效的流程图节点标识");
            var node = graph.Node(id.Value);
            text = text[id.Length..].TrimStart();
            ApplyAttributes(node, ref text, row);
            foreach (var (open, close, shape) in FlowShapes)
            {
                string prefix = open.TrimStart();
                if (!text.StartsWith(prefix, StringComparison.Ordinal) || prefix == ">" && text.StartsWith(">>", StringComparison.Ordinal)) continue;
                int end = Closing(text, prefix.Length, close);
                if (end < 0) throw row.Error("节点标签缺少结束符");
                node.Name = Label(text[prefix.Length..end]); node.Shape = shape;
                text = text[(end + close.Length)..].TrimStart();
                break;
            }
            ApplyAttributes(node, ref text, row);
            if (text.StartsWith(":::", StringComparison.Ordinal))
            {
                var style = FlowId.Match(text[3..]);
                if (!style.Success) throw row.Error("缺少样式名称");
                node.Classes.Add(style.Value);
                text = text[(style.Length + 3)..].TrimStart();
            }
            nodes.Add(node);
            data = text;
            if (!data.StartsWith('&')) return nodes;
            data = data[1..];
        }
    }

    private static void ApplyAttributes(GraphNode node, ref string text, Statement row)
    {
        if (!text.StartsWith("@{", StringComparison.Ordinal)) return;
        int end = Closing(text, 2, "}");
        if (end < 0) throw row.Error("节点属性缺少结束符");
        ApplyNodeAttributes(node, text[2..end], row);
        text = text[(end + 1)..].TrimStart();
    }

    private static IEnumerable<(string Key, string Value)> Attributes(string text)
    {
        foreach (var field in Split(text, ','))
        {
            var setting = Match(field.Trim(), "^\"?([\\w-]+)\"?\\s*:\\s*(.+)$");
            if (setting.Success) yield return (setting.Groups[1].Value.ToLowerInvariant(), Label(setting.Groups[2].Value));
        }
    }

    private static void ApplyNodeAttributes(GraphNode node, string text, Statement row)
    {
        foreach (var (key, value) in Attributes(text))
            switch (key)
            {
                case "label": node.Name = value; break;
                case "shape": node.Shape = ShapeName(value, row); break;
            }
    }

    private static int Closing(string text, int offset, string delimiter)
    {
        bool quotes = false;
        for (int i = offset; i <= text.Length - delimiter.Length; i++)
        {
            if (quotes && text[i] == '\\') { i++; continue; }
            if (text[i] == '"') quotes = !quotes;
            if (!quotes && text.AsSpan(i).StartsWith(delimiter, StringComparison.Ordinal)) return i;
        }
        return -1;
    }

    private static Vector2[] EdgeCurve(Vector2[] route, string curve, bool horizontal)
    {
        switch (curve?.ToLowerInvariant())
        {
            case "linear": return route.Length == 4 && route[0] != route[^1] ? [route[0], route[^1]] : route;
            case "stepbefore" or "stepafter" when route.Length == 4:
                var (start, end) = (route[0], route[^1]);
                bool before = curve.Equals("stepBefore", StringComparison.OrdinalIgnoreCase);
                return [start, horizontal == before ? new(start.X, end.Y) : new(end.X, start.Y), end];
            case "bumpx" or "bumpy" when route.Length == 4:
                var first = route[0]; var last = route[^1];
                bool bumpX = curve.Equals("bumpX", StringComparison.OrdinalIgnoreCase);
                var mid = (first + last) / 2;
                var a = bumpX ? new Vector2(mid.X, first.Y) : new(first.X, mid.Y);
                var b = bumpX ? new Vector2(mid.X, last.Y) : new(last.X, mid.Y);
                return Enumerable.Range(0, 17).Select(i =>
                {
                    float t = i / 16f, u = 1 - t;
                    return u * u * u * first + 3 * u * u * t * a + 3 * u * t * t * b + t * t * t * last;
                }).ToArray();
            case "basis" or "cardinal" or "catmullrom" or "monotonex" or "monotoney" or "natural":
                var smoothed = new List<Vector2> { route[0] };
                for (int i = 1; i < route.Length - 1; i++)
                {
                    Vector2 point = route[i], previous = route[i - 1] - point, next = route[i + 1] - point;
                    float radius = MathF.Min(24, MathF.Min(previous.Length(), next.Length()) * .45f);
                    if (radius < 1) { smoothed.Add(point); continue; }
                    var startPoint = point + Vector2.Normalize(previous) * radius;
                    var endPoint = point + Vector2.Normalize(next) * radius;
                    for (int j = 0; j <= 6; j++)
                    {
                        float t = j / 6f, u = 1 - t;
                        smoothed.Add(u * u * startPoint + 2 * u * t * point + t * t * endPoint);
                    }
                }
                smoothed.Add(route[^1]);
                return smoothed.ToArray();
            default: return route;
        }
    }

    private static (Tip Start, Tip End, LineStyle Style, string Label, int Length, bool Hidden) ReadArrow(ref string text, Statement row)
    {
        string label = null;
        var inline = Match(text, @"^(--|-\.\s*|==)\s+(.+?)\s+(-{2,}>?|\.->?|={2,}>?)\s*(?=[\p{L}\p{N}_])");
        string line, start, end;
        if (inline.Success)
        {
            line = inline.Groups[3].Value.TrimEnd('>'); start = ""; end = inline.Groups[3].Value.EndsWith('>') ? ">" : "";
            label = Label(inline.Groups[2].Value);
            text = text[inline.Length..].TrimStart();
        }
        else
        {
            var match = FlowArrow.Match(text);
            if (!match.Success) throw row.Error("无法识别流程图连线");
            line = match.Groups["line"].Value; start = match.Groups["start"].Value; end = match.Groups["end"].Value;
            if (end is "o" or "x" && text.Length > match.Length && char.IsLetterOrDigit(text[match.Length]))
            { text = text[(match.Length - 1)..].TrimStart(); end = ""; }
            else text = text[match.Length..].TrimStart();
            if (text.StartsWith('|'))
            {
                int close = Closing(text, 1, "|");
                if (close < 0) throw row.Error("连线标签缺少结束符");
                label = Label(text[1..close]); text = text[(close + 1)..].TrimStart();
            }
        }
        return (ArrowTip(start), ArrowTip(end), line.Contains('.') ? LineStyle.Dashed : line[0] == '=' ? LineStyle.Thick : LineStyle.Solid,
            label, Math.Max(1, line.Length - (line.Contains('.') ? 2 : end.Length > 0 ? 1 : 2)), line[0] == '~');
    }

    private static Tip ArrowTip(string value) => value switch { "<" or ">" => Tip.Arrow, "o" => Tip.Circle, "x" => Tip.Cross, _ => Tip.None };
    private static string Direction(string value) => value.Trim().ToUpperInvariant() switch
    {
        "LR" => "LR", "RL" => "RL", "BT" => "BT", _ => "TB",
    };

    private static Shape ShapeName(string value, Statement row) => value.ToLowerInvariant() switch
    {
        "rect" or "rectangle" or "process" or "subproc" or "subprocess" or "fr-rect" => Shape.Box,
        "rounded" or "round" or "event" => Shape.Round,
        "stadium" or "terminal" or "pill" => Shape.Pill,
        "circ" or "circle" or "start" => Shape.Circle,
        "dbl-circ" or "double-circle" or "stop" => Shape.DoubleCircle,
        "diam" or "decision" or "diamond" or "question" => Shape.Diamond,
        "hex" or "hexagon" or "prepare" => Shape.Hexagon,
        "lean-r" or "lean-l" or "parallelogram" or "input" or "output" => Shape.Slant,
        "cyl" or "cylinder" or "database" or "disk" => Shape.Cylinder,
        "doc" or "document" or "note" or "flag" => Shape.Note,
        _ => throw row.Error($"节点形状 {value} 暂无原生预览"),
    };

    private static Mark? ParseStyleColor(string css, string key)
    {
        var match = Match(css, @"(?:^|,)\s*" + key + @"\s*:\s*(rgba?\([^)]+\)|[^,]+)");
        return StyleColor(match.Groups[1].Value);
    }

    internal static Mark? StyleColor(string input)
    {
        string text = input?.Trim() ?? "";
        if (text.Length == 0) return null;
        if (text.StartsWith('#'))
        {
            string hex = text[1..];
            if (hex.Length is 3 or 4) hex = string.Concat(hex.Select(ch => new string(ch, 2)));
            if (hex.Length is 6 or 8 && uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint value))
                return hex.Length == 8 ? new Mark(Custom: value >> 8, Opacity: (byte)value) : new Mark(Custom: value);
        }
        var rgb = Match(text, @"^rgba?\(\s*(\d{1,3})\s*,\s*(\d{1,3})\s*,\s*(\d{1,3})\s*(?:,\s*(\d*\.?\d+)\s*)?\)$");
        if (rgb.Success && byte.TryParse(rgb.Groups[1].Value, out byte red)
            && byte.TryParse(rgb.Groups[2].Value, out byte green) && byte.TryParse(rgb.Groups[3].Value, out byte blue))
        {
            float alpha = float.TryParse(rgb.Groups[4].Value, CultureInfo.InvariantCulture, out float fraction) ? Math.Clamp(fraction, 0, 1) : 1;
            return new Mark(Custom: (uint)((red << 16) | (green << 8) | blue), Opacity: (byte)MathF.Round(alpha * 255));
        }
        var standard = System.Drawing.Color.FromName(text.Replace("grey", "gray", StringComparison.OrdinalIgnoreCase));
        return standard.IsKnownColor && !standard.IsSystemColor
            ? new Mark(Custom: (uint)standard.ToArgb() & 0xffffff, Opacity: standard.A)
            : null;
    }

    private static void ApplyGroupStyle(Group group, string style)
    {
        group.Fill = ParseStyleColor(style, "fill") ?? group.Fill;
        group.Stroke = ParseStyleColor(style, "stroke") ?? group.Stroke;
        group.Ink = ParseStyleColor(style, "color") ?? group.Ink;
    }

    private static void ApplyEdgeStyle(Edge edge, string style)
    {
        edge.Ink = ParseStyleColor(style, "stroke") ?? edge.Ink;
        edge.LabelInk = ParseStyleColor(style, "color") ?? edge.LabelInk;
        var width = Match(style, @"(?:^|,)\s*stroke-width\s*:\s*(\d+(?:\.\d+)?)");
        if (width.Success && float.TryParse(width.Groups[1].Value, CultureInfo.InvariantCulture, out float amount)) edge.Width = Math.Clamp(amount, .5f, 16);
        var dash = Match(style, @"(?:^|,)\s*stroke-dasharray\s*:\s*(\d+(?:\.\d+)?(?:(?:\s+|\s*\\?,\s*)(?=\d)\d+(?:\.\d+)?)*)");
        if (dash.Success)
        {
            var entries = dash.Groups[1].Value.Replace("\\", "", StringComparison.Ordinal).Split([' ', ',', '\t'], StringSplitOptions.RemoveEmptyEntries);
            edge.Dashes = entries.Take(12).Select(item => float.TryParse(item, CultureInfo.InvariantCulture, out float value) ? Math.Clamp(value, .5f, 60) : 2f).ToArray();
        }
        var animation = Match(style, @"(?:^|,)\s*animation\s*:\s*dash\s+(\d+(?:\.\d+)?)(ms|s)\s+linear\s+infinite\s*(?:,|$)");
        if (animation.Success && float.TryParse(animation.Groups[1].Value, CultureInfo.InvariantCulture, out float duration) && duration > 0)
        {
            var offset = Match(style, @"(?:^|,)\s*stroke-dashoffset\s*:\s*(-?\d+(?:\.\d+)?)");
            float distance = float.TryParse(offset.Groups[1].Value, CultureInfo.InvariantCulture, out float value) ? Math.Abs(value) : edge.Dashes?.Sum() ?? 13;
            float seconds = animation.Groups[2].Value == "ms" ? duration / 1000 : duration;
            edge.DashSpeed = Math.Clamp(distance / Math.Max(.02f, seconds), 0, 240);
        }
    }

    private static void ApplyStyle(GraphNode node, string style)
    {
        node.Fill = ParseStyleColor(style, "fill") ?? node.Fill;
        node.Stroke = ParseStyleColor(style, "stroke") ?? node.Stroke;
        node.Ink = ParseStyleColor(style, "color") ?? node.Ink;
    }

    private static List<Statement> AgentFlowStatements(List<Statement> rows)
    {
        var result = new List<Statement>();
        foreach (var row in rows)
        {
            string text = row.Text;
            var flow = Match(text, @"^flow\s+(" + Id + @")\s*\[(.*?)\](?:\s*@\{.*\})?$");
            if (flow.Success)
            {
                string id = flow.Groups[1].Value, name = flow.Groups[2].Value;
                result.Add(row with { Text = $"subgraph {id}_group[{name}]" });
                result.Add(row with { Text = $"{id}([{name}])" });
                continue;
            }
            var connector = Match(text, @"^connector\s+(" + Id + @")\s*\[(.*?)\](?:\s*@\{.*\})?$");
            if (connector.Success)
            {
                result.Add(row with { Text = connector.Groups[1].Value + "{{" + connector.Groups[2].Value + "}}" });
                continue;
            }
            text = text.Replace(" -.- ", " -.-> ", StringComparison.Ordinal);
            // Agentflow metadata is descriptive input in a diagram and does not create runtime actions.
            result.Add(row with { Text = text });
        }
        return result;
    }
}
