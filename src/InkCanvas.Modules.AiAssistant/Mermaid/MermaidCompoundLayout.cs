using Windows.Foundation;

namespace InkCanvas.Modules.AiAssistant.Mermaid;

internal static partial class MermaidParser
{
    private sealed record CompoundGraph(Dictionary<GraphNode, int> Expanded);
    private sealed record GroupLayout(float Width, float Height, Dictionary<GraphNode, Rect> Nodes, Dictionary<int, Rect> Boundaries);

    private static CompoundGraph PrepareCompound(Graph graph)
    {
        var entries = new Dictionary<GraphNode, int>();
        var proxy = graph.Groups.Select(group => graph.Node(group.Id)).ToArray();
        for (int i = 0; i < proxy.Length; i++)
        {
            var group = graph.Groups[i];
            var node = proxy[i];
            node.Group = group.Parent;
            node.Name = group.Name;
            node.Shape = Shape.Round;
            node.Fill = group.Fill;
            node.Stroke = group.Stroke;
            node.Ink = group.Ink;
            if (!group.Collapsed) entries.Add(node, i);
        }

        GraphNode Visible(GraphNode node)
        {
            for (int scope = node.Group; scope >= 0; scope = graph.Groups[scope].Parent)
                if (graph.Groups[scope].Collapsed) node = proxy[scope];
            return node;
        }

        for (int i = graph.Edges.Count - 1; i >= 0; i--)
        {
            var edge = graph.Edges[i];
            var from = Visible(edge.From); var to = Visible(edge.To);
            if (from == edge.From && to == edge.To) continue;
            if (from == to) graph.Edges.RemoveAt(i);
            else graph.Edges[i] = edge with { From = from, To = to };
        }
        foreach (var node in graph.Nodes.Values.Where(node => Visible(node) != node).ToArray())
        {
            graph.Nodes.Remove(node.Id);
            entries.Remove(node);
        }
        return new(entries);
    }

    private static GroupLayout ArrangeGroups(Graph graph, CompoundGraph compound, Dictionary<GraphNode, NodeLayout> nodes,
        float crossGap, float rankGap, float groupMargin)
    {
        var allMembers = graph.Nodes.Values.ToLookup(node => node.Group);
        var children = compound.Expanded.ToDictionary(pair => pair.Value, pair => pair.Key);
        var directed = graph.Edges.Select(edge => (edge.From, edge.To, edge.Length)).ToArray();
        return Arrange(-1, graph.Direction);

        GroupLayout Arrange(int scope, string parentDirection)
        {
            var group = scope >= 0 ? graph.Groups[scope] : null;
            bool HasExternalLink() => directed.Any(edge => IsInside(edge.From, scope) != IsInside(edge.To, scope)
                && edge.From != children[scope] && edge.To != children[scope]);
            string direction = group?.Direction is { } local && !HasExternalLink() ? local : parentDirection;
            bool horizontal = direction is "LR" or "RL";
            bool reverse = direction is "BT" or "RL";
            var result = new GroupLayout(104, 54, new(), new());
            var members = allMembers[scope].ToArray();
            if (members.Length == 0) return result;
            var nested = members.Where(compound.Expanded.ContainsKey).ToDictionary(node => node, node => Arrange(compound.Expanded[node], direction));
            var sizes = members.ToDictionary(node => node, node => nested.TryGetValue(node, out var inside) ? (inside.Width, inside.Height)
                : (nodes[node].Width, nodes[node].Height));
            var localLinks = directed.Select(edge => (From: DirectMember(edge.From, scope), To: DirectMember(edge.To, scope), edge.Length))
                .Where(edge => edge.From is not null && edge.To is not null && edge.From != edge.To).ToLookup(edge => edge.From);
            var sorted = new List<GraphNode>(members.Length);
            var seen = new HashSet<GraphNode>();
            void Visit(GraphNode member)
            {
                if (!seen.Add(member)) return;
                foreach (var edge in localLinks[member]) Visit(edge.To);
                sorted.Add(member);
            }
            foreach (var member in members) Visit(member);
            sorted.Reverse();
            var order = sorted.Select((member, index) => (member, index)).ToDictionary(pair => pair.member, pair => pair.index);
            var ranks = members.ToDictionary(node => node, _ => 0);
            foreach (var member in sorted)
                foreach (var edge in localLinks[member])
                    if (order[edge.To] > order[member]) ranks[edge.To] = Math.Max(ranks[edge.To], ranks[member] + Math.Max(1, edge.Length));
            var layers = members.GroupBy(node => ranks[node]).OrderBy(layer => reverse ? -layer.Key : layer.Key).ToArray();
            float Along(GraphNode node) => horizontal ? sizes[node].Width : sizes[node].Height;
            float Across(GraphNode node) => horizontal ? sizes[node].Height : sizes[node].Width;
            float Span(IEnumerable<GraphNode> layer) => layer.Sum(Across) + (layer.Count() - 1) * crossGap;
            float span = layers.Max(Span);
            float left = group is null ? 0 : groupMargin, top = group is null ? 0 : groupMargin + 21;
            float primary = horizontal ? left : top;
            int previousRank = layers[0].Key;
            foreach (var layer in layers)
            {
                primary += Math.Min(6, Math.Max(0, Math.Abs(layer.Key - previousRank) - 1)) * 16;
                previousRank = layer.Key;
                float breadth = layer.Max(Along);
                float cross = (horizontal ? top : left) + (span - Span(layer)) / 2;
                foreach (var node in layer)
                {
                    var (width, height) = sizes[node];
                    float origin = primary + (breadth - Along(node)) / 2;
                    var rect = horizontal ? new Rect(origin, cross, width, height) : new Rect(cross, origin, width, height);
                    result.Nodes[node] = rect;
                    if (nested.TryGetValue(node, out var child))
                    {
                        result.Boundaries.Add(compound.Expanded[node], rect);
                        foreach (var (member, area) in child.Nodes) result.Nodes[member] = Translate(area, rect.X, rect.Y);
                        foreach (var (index, area) in child.Boundaries) result.Boundaries[index] = Translate(area, rect.X, rect.Y);
                    }
                    cross += Across(node) + crossGap;
                }
                primary += breadth + rankGap;
            }
            float right = (horizontal ? primary - rankGap : left + span) + left;
            float bottom = (horizontal ? top + span : primary - rankGap) + (group is null ? 0 : groupMargin);
            if (group is not null) right = Math.Max(right, Math.Min(260, DiagramText.Width(group.Name, 12)) + 16);
            return result with { Width = right, Height = bottom };
        }

        bool IsInside(GraphNode node, int scope)
        {
            for (int index = node.Group; index >= 0; index = graph.Groups[index].Parent)
                if (index == scope) return true;
            return false;
        }

        GraphNode DirectMember(GraphNode node, int scope)
        {
            if (node.Group == scope) return node;
            for (int index = node.Group; index >= 0; index = graph.Groups[index].Parent)
                if (graph.Groups[index].Parent == scope) return children.GetValueOrDefault(index);
            return null;
        }
    }

    private static Rect Translate(Rect area, double x, double y) => new(area.X + x, area.Y + y, area.Width, area.Height);
}
