using System.Numerics;
using Windows.Foundation;

namespace InkCanvas.Modules.AiAssistant.Mermaid;

internal static partial class MermaidParser
{
    private sealed record NodeLayout(GraphNode Node, string Caption, string Members, string Methods, float Width, float Height, float LabelHeight);

    private static MermaidScene GraphLayout(MermaidScene scene, Graph graph)
    {
        var compound = graph.Compound && graph.Groups.Count > 0 ? PrepareCompound(graph) : null;
        if (graph.Nodes.Count == 0) throw new FormatException("图表没有可显示的节点。");
        var forward = graph.Edges.ToLookup(edge => edge.From);
        var incoming = graph.Edges.ToLookup(edge => edge.To);
        var sorted = new List<GraphNode>();
        var visited = new HashSet<GraphNode>();
        void Visit(GraphNode node)
        {
            if (!visited.Add(node)) return;
            foreach (var edge in forward[node]) Visit(edge.To);
            sorted.Add(node);
        }
        foreach (var node in graph.Nodes.Values) Visit(node);
        sorted.Reverse();
        var order = sorted.Select((node, i) => (node, i)).ToDictionary(item => item.node, item => item.i);
        var ranks = sorted.ToDictionary(node => node, _ => 0);
        foreach (var node in sorted)
            foreach (var edge in forward[node])
                if (order[edge.To] > order[node]) ranks[edge.To] = Math.Max(ranks[edge.To], ranks[node] + Math.Max(1, edge.Length));

        bool horizontal = graph.Direction is "LR" or "RL";
        bool reverseRanks = graph.Direction is "BT" or "RL";
        bool wrapMarkdown = scene.Settings.Flag("markdownAutoWrap", true);
        var layout = graph.Nodes.Values.ToDictionary(node => node, node => MeasureNode(node, wrapMarkdown));
        float crossGap = scene.Settings.Spacing("flowchart.nodeSpacing", 36, 8);
        float rankGap = scene.Settings.Spacing("flowchart.rankSpacing", 54, 12);
        float padding = scene.Settings.Spacing("flowchart.diagramPadding", 28, 8) + GroupsDepth(graph) * 15;
        float right, bottom;
        Dictionary<GraphNode, Rect> bounds;
        var groupBounds = new Rect?[graph.Groups.Count];
        if (compound is not null)
        {
            var arrangement = ArrangeGroups(graph, compound, layout, crossGap, rankGap, scene.Settings.Spacing("flowchart.subGraphTitleMargin.bottom", 15, 8));
            bounds = arrangement.Nodes.ToDictionary(pair => pair.Key, pair => Translate(pair.Value, padding, scene.Header + padding));
            foreach (var (group, rect) in arrangement.Boundaries) groupBounds[group] = Translate(rect, padding, scene.Header + padding);
            right = arrangement.Width + 2 * padding;
            bottom = arrangement.Height + scene.Header + 2 * padding;
        }
        else
        {
            var layers = graph.Nodes.Values.GroupBy(node => ranks[node]).OrderBy(layer => layer.Key)
                .Select(layer => (Rank: layer.Key, Nodes: layer.OrderBy(node => node.Group).ToArray())).ToArray();
            var position = new Dictionary<GraphNode, int>();
            foreach (var layer in layers)
                for (int i = 0; i < layer.Nodes.Length; i++) position[layer.Nodes[i]] = i;
            for (int pass = 0; pass < 4; pass++)
            {
                bool reverse = pass % 2 == 1;
                foreach (var layer in reverse ? layers.Reverse() : layers)
                {
                    var ordered = layer.Nodes.OrderBy(node => node.Group).ThenBy(node =>
                        (reverse ? forward[node].Select(edge => edge.To).Where(other => ranks[other] > layer.Rank)
                            : incoming[node].Select(edge => edge.From).Where(other => ranks[other] < layer.Rank))
                        .Select(other => (double)position[other]).DefaultIfEmpty(position[node]).Average()).ToArray();
                    for (int i = 0; i < ordered.Length; i++) { layer.Nodes[i] = ordered[i]; position[ordered[i]] = i; }
                }
            }

            float crossSize = 0;
            float Across(NodeLayout node) => horizontal ? node.Height : node.Width;
            float Along(NodeLayout node) => horizontal ? node.Width : node.Height;
            float Space(GraphNode[] nodes) => nodes.Sum(node => Across(layout[node])) + crossGap * (nodes.Length - 1)
                + 20 * nodes.Zip(nodes.Skip(1)).Count(pair => pair.First.Group != pair.Second.Group);
            foreach (var layer in layers) crossSize = Math.Max(crossSize, Space(layer.Nodes));
            int Lane(int group)
            {
                if (!graph.Swimlane) return -1;
                while (group >= 0 && graph.Groups[group].Parent >= 0) group = graph.Groups[group].Parent;
                return group;
            }
            var laneSizes = new Dictionary<int, (float Start, float Size)>();
            if (graph.Swimlane)
            {
                crossSize = 0;
                var lanes = graph.Groups.Select((group, index) => (group, index)).Where(item => item.group.Parent < 0)
                    .Select(item => item.index);
                if (graph.Nodes.Values.Any(node => node.Group < 0)) lanes = lanes.Append(-1);
                foreach (int lane in lanes)
                {
                    float span = layers.Select(layer => layer.Nodes.Where(node => Lane(node.Group) == lane).ToArray())
                        .Where(nodes => nodes.Length > 0).Select(Space).DefaultIfEmpty(42).Max();
                    float height = span + 52;
                    laneSizes[lane] = (crossSize, height);
                    crossSize += height;
                }
            }
            float along = horizontal ? padding : scene.Header + padding;
            bounds = new Dictionary<GraphNode, Rect>();
            int oldRank = reverseRanks ? layers[^1].Rank : 0;
            foreach (var layer in reverseRanks ? layers.Reverse() : layers)
            {
                along += Math.Min(5, Math.Max(0, Math.Abs(layer.Rank - oldRank) - 1)) * 18;
                oldRank = layer.Rank;
                float breadth = layer.Nodes.Max(node => Along(layout[node]));
                float crossStart = (horizontal ? scene.Header : 0) + padding;
                foreach (var group in layer.Nodes.GroupBy(node => Lane(node.Group)))
                {
                    var nodes = group.ToArray();
                    var lane = graph.Swimlane ? laneSizes[group.Key] : (Start: 0f, Size: crossSize);
                    float across = crossStart + lane.Start + (lane.Size - Space(nodes)) / 2;
                    int previousGroup = nodes[0].Group;
                    foreach (var node in nodes)
                    {
                        if (node.Group != previousGroup) across += 20;
                        var box = layout[node];
                        float center = along + (breadth - Along(box)) / 2;
                        bounds[node] = horizontal ? new(center, across, box.Width, box.Height) : new(across, center, box.Width, box.Height);
                        across += Across(box) + crossGap;
                        previousGroup = node.Group;
                    }
                }
                float edgeLabelGap = graph.Edges.Where(edge => ranks[edge.From] == layer.Rank && edge.Label is not null)
                    .Select(edge => horizontal ? Math.Min(172, DiagramText.Width(edge.Label, 12) + 24) : DiagramText.Height(edge.Label, 12) + 28)
                    .DefaultIfEmpty(0).Max();
                along += breadth + Math.Max(rankGap, edgeLabelGap);
            }
            right = (float)bounds.Values.Max(rect => rect.Right) + padding;
            bottom = (float)bounds.Values.Max(rect => rect.Bottom) + padding;
            if (graph.Swimlane)
            {
                if (horizontal) bottom = scene.Header + padding + crossSize + 10;
                else right = padding + crossSize + 10;
                foreach (var (index, (start, size)) in laneSizes)
                {
                    if (index < 0) continue;
                    var rect = horizontal ? new Rect(8, scene.Header + padding + start, right - 16, size)
                        : new Rect(padding + start, scene.Header + 5, size, bottom - scene.Header - 9);
                    scene.Box(rect, Shape.Round, Mark.Tint(index), Mark.Outline);
                    scene.Text(new(rect.X + 8, rect.Y + 2, rect.Width - 16, 22), graph.Groups[index].Name, 12, bold: true, left: true);
                }
            }

            foreach (var node in graph.Nodes.Values)
            {
                int group = node.Group;
                if (group >= 0) groupBounds[group] = Union(groupBounds[group], bounds[node]);
            }
            for (int group = graph.Groups.Count - 1; group >= 0; group--)
            {
                if (groupBounds[group] is not { } rect) continue;
                rect = new(rect.X - 12, rect.Y - 24, Math.Max(rect.Width + 24, Math.Min(260, DiagramText.Width(graph.Groups[group].Name, 12) + 28)), rect.Height + 36);
                groupBounds[group] = rect;
                if (graph.Groups[group].Parent >= 0)
                    groupBounds[graph.Groups[group].Parent] = Union(groupBounds[graph.Groups[group].Parent], rect);
                right = Math.Max(right, (float)rect.Right + 12);
                bottom = Math.Max(bottom, (float)rect.Bottom + 12);
            }
        }
        for (int group = 0; group < graph.Groups.Count; group++)
        {
            if (graph.Swimlane && graph.Groups[group].Parent < 0) continue;
            if (groupBounds[group] is not { } rect) continue;
            var item = graph.Groups[group];
            scene.Box(rect, Shape.Round, item.Fill ?? Mark.Surface, item.Stroke ?? Mark.Outline);
            scene.Text(new(rect.X + 8, rect.Y + 2, rect.Width - 16, 19), item.Name, 12, item.Ink ?? Mark.Muted, bold: true, left: true);
        }

        var pairs = new Dictionary<(GraphNode, GraphNode), int>();
        var edgeLabels = new List<(Rect Area, string Text, Mark? Ink)>();
        var steps = new List<(Vector2 Center, int Step, Mark? Ink)>();
        bool stepNumbers = scene.Settings.Flag("flowchart.stepNumbers", false);
        float routeBase = horizontal ? bottom : right;
        int outsideCount = 0;
        foreach (var edge in graph.Edges)
        {
            if (edge.Length < 0) continue;
            var key = order[edge.From] <= order[edge.To] ? (edge.From, edge.To) : (edge.To, edge.From);
            pairs.TryGetValue(key, out int duplicate);
            pairs[key] = duplicate + 1;
            var from = bounds[edge.From]; var to = bounds[edge.To];
            bool outer = compound is null && (Math.Abs(ranks[edge.To] - ranks[edge.From]) > 1 || ranks[edge.To] <= ranks[edge.From]);
            float bypass = outer ? routeBase + (outsideCount++ % 32) * 9 : 0;
            bool alongHorizontal = compound is null ? horizontal : Math.Abs((from.Left + from.Width / 2) - (to.Left + to.Width / 2))
                >= Math.Abs((from.Top + from.Height / 2) - (to.Top + to.Height / 2));
            var route = Route(from, to, alongHorizontal, edge.From == edge.To, bypass, duplicate);
            string curve = edge.Curve ?? scene.Settings.Get("flowchart.curve");
            var points = EdgeCurve(route, outer && (curve is "linear" or "stepAfter" or "stepBefore" or "bumpX" or "bumpY") ? null : curve, alongHorizontal);
            points = points.Where((point, index) => index == 0 || point != points[index - 1]).ToArray();
            if (outer)
            {
                if (horizontal) bottom = Math.Max(bottom, bypass + 25);
                else right = Math.Max(right, bypass + 25);
            }
            scene.Path(points, edge.Ink, edge.Start, edge.End, edge.Style, strokeWidth: edge.Width, dashes: edge.Dashes,
                dashSpeed: edge.DashSpeed, step: edge.Step);
            if (stepNumbers && edge.Step > 0)
            {
                var middle = PathMidpoint(points);
                steps.Add((middle + new Vector2(0, edge.Label is { Length: > 0 } ? -18 : 0), edge.Step, edge.Ink));
            }
            if (edge.Label is { Length: > 0 } label)
            {
                float labelWidth = Math.Clamp(DiagramText.Width(label, 12) + 12, 26, 200);
                if (wrapMarkdown) label = DiagramText.Wrap(label, labelWidth - 12, 12);
                else labelWidth = Math.Max(labelWidth, DiagramText.Width(label, 12) + 12);
                float labelHeight = DiagramText.Height(label, 12);
                Vector2 center = PathMidpoint(points);
                var rect = new Rect(Math.Max(2, center.X - labelWidth / 2), Math.Max(2, center.Y - labelHeight / 2), labelWidth, labelHeight);
                edgeLabels.Add((rect, label, edge.LabelInk));
                right = Math.Max(right, (float)rect.Right + 6); bottom = Math.Max(bottom, (float)rect.Bottom + 6);
            }
        }

        foreach (var (area, text, ink) in edgeLabels)
        {
            scene.Box(area, Shape.Round, Mark.Surface, Mark.Surface);
            scene.Text(area, text, 12, ink ?? Mark.Muted);
        }
        foreach (var node in graph.Nodes.Values)
            if (compound?.Expanded.ContainsKey(node) != true) DrawGraphNode(scene, layout[node], bounds[node]);
        foreach (var (center, step, ink) in steps)
        {
            string number = step.ToString(System.Globalization.CultureInfo.InvariantCulture);
            float badgeWidth = Math.Max(19, DiagramText.Width(number, 10) + 8);
            var badge = new Rect(Math.Max(2, center.X - badgeWidth / 2), Math.Max(2, center.Y - 9), badgeWidth, 18);
            scene.Box(badge, Shape.Pill, Mark.Surface, ink ?? Mark.Outline);
            scene.Text(badge, number, 10, bold: true);
        }
        scene.Description ??= string.Join("、", graph.Nodes.Values.Take(16).Select(node => node.Name));
        return scene.Finish(right, bottom);
    }

    private static Vector2 PathMidpoint(Vector2[] points)
    {
        if (points.Length == 1) return points[0];
        float middle = 0;
        for (int i = 1; i < points.Length; i++) middle += Vector2.Distance(points[i - 1], points[i]);
        middle /= 2;
        for (int i = 1; i < points.Length; i++)
        {
            float segment = Vector2.Distance(points[i - 1], points[i]);
            if (middle <= segment) return Vector2.Lerp(points[i - 1], points[i], middle / segment);
            middle -= segment;
        }
        return points[^1];
    }

    private static Vector2[] Route(Rect from, Rect to, bool horizontal, bool self, float bypass, int duplicate)
    {
        float sx = (float)(from.X + from.Width / 2), sy = (float)(from.Y + from.Height / 2);
        float tx = (float)(to.X + to.Width / 2), ty = (float)(to.Y + to.Height / 2);
        float shift = Math.Clamp(duplicate * 8, 0, 22);
        if (self)
        {
            float x = (float)from.Right, y = (float)from.Top;
            return [new(x, sy), new(x + 20 + shift, sy), new(x + 20 + shift, y - 16 - shift), new(sx, y - 16 - shift), new(sx, y)];
        }
        if (bypass > 0)
        {
            if (horizontal)
            {
                float a = (float)from.Bottom, b = (float)to.Bottom;
                return [new(sx + shift, a), new(sx + shift, bypass), new(tx - shift, bypass), new(tx - shift, b)];
            }
            return [new((float)from.Right, sy + shift), new(bypass, sy + shift), new(bypass, ty - shift), new((float)to.Right, ty - shift)];
        }
        if (horizontal)
        {
            float a = (float)(sx < tx ? from.Right : from.Left), b = (float)(sx < tx ? to.Left : to.Right);
            float x = (a + b) / 2 + shift;
            return [new(a, sy), new(x, sy), new(x, ty), new(b, ty)];
        }
        float start = (float)(sy < ty ? from.Bottom : from.Top), end = (float)(sy < ty ? to.Top : to.Bottom);
        float yMid = (start + end) / 2 + shift;
        return [new(sx, start), new(sx, yMid), new(tx, yMid), new(tx, end)];
    }

    private static Rect Union(Rect? a, Rect b) => a is not { } rect ? b : new(Math.Min(rect.Left, b.Left), Math.Min(rect.Top, b.Top),
        Math.Max(rect.Right, b.Right) - Math.Min(rect.Left, b.Left), Math.Max(rect.Bottom, b.Bottom) - Math.Min(rect.Top, b.Top));

    private static int GroupsDepth(Graph graph)
    {
        var depth = new int[graph.Groups.Count];
        for (int i = 0; i < depth.Length; i++) depth[i] = graph.Groups[i].Parent < 0 ? 1 : depth[graph.Groups[i].Parent] + 1;
        return depth.DefaultIfEmpty(0).Max();
    }

    private static NodeLayout MeasureNode(GraphNode node, bool wrapMarkdown)
    {
        if (node.Shape == Shape.Point) return new(node, "", "", "", 16, 16, 16);
        string caption = wrapMarkdown ? DiagramText.Wrap(node.Caption, 260) : node.Caption;
        string members = string.Join('\n', node.Members.Select(text => DiagramText.Wrap(text, 270, 13)));
        string methods = string.Join('\n', node.Methods.Select(text => DiagramText.Wrap(text, 270, 13)));
        float w = Math.Max(74, Math.Max(DiagramText.Width(caption), Math.Max(DiagramText.Width(members, 13), DiagramText.Width(methods, 13))) + 28);
        float labelHeight = DiagramText.Height(caption) + 18;
        float h = labelHeight + (members.Length == 0 ? 0 : DiagramText.Height(members, 13) + 10)
            + (methods.Length == 0 ? 0 : DiagramText.Height(methods, 13) + 10);
        if (node.Shape is Shape.Diamond or Shape.Hexagon or Shape.Ellipse) { w += 30; h += 12; labelHeight += 12; }
        if (node.Shape == Shape.Actor) h += 56;
        if (node.Shape is Shape.Circle or Shape.DoubleCircle) { h = w = Math.Max(w, h + 10); labelHeight = h; }
        return new(node, caption, members, methods, w, h, labelHeight);
    }

    private static void DrawGraphNode(MermaidScene scene, NodeLayout layout, Rect rect)
    {
        var node = layout.Node;
        Mark fill = node.Fill ?? (node.Shape == Shape.Point ? Mark.Text : Mark.Tint(node.Group < 0 ? 0 : node.Group + 1));
        scene.Box(rect, node.Shape, node.Shape == Shape.Actor ? node.Stroke ?? Mark.Text : fill, node.Stroke);
        if (node.Shape == Shape.Point) return;
        scene.Text(new(rect.X + 10, rect.Y + (node.Shape == Shape.Actor ? 56 : 0), rect.Width - 20, layout.LabelHeight), layout.Caption, 14, node.Ink, bold: true);
        float y = (float)rect.Y + layout.LabelHeight;
        foreach (var text in new[] { layout.Members, layout.Methods })
        {
            if (text.Length == 0) continue;
            scene.Line((float)rect.Left, y, (float)rect.Right, y, Mark.Outline);
            float height = DiagramText.Height(text, 13) + 10;
            scene.Text(new(rect.Left + 10, y, rect.Width - 20, height), text, 13, node.Ink, left: true);
            y += height;
        }
    }
}
