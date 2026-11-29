using System.Numerics;
using Windows.Foundation;

namespace InkCanvas.Modules.AiAssistant.Mermaid;

internal static partial class MermaidParser
{
    private static MermaidScene Radar(MermaidScene scene, List<Statement> rows)
    {
        var axes = new Dictionary<string, string>(StringComparer.Ordinal);
        var series = new List<(string Name, float[] Values)>();
        float minimum = 0;
        float? maximum = null;
        int ticks = 5;
        bool legend = true;
        foreach (var row in rows)
        {
            if (Title(scene, row.Text)) continue;
            var setting = Match(row.Text, @"^(min|max|ticks|showLegend)\s+(.+)$");
            if (setting.Success)
            {
                string value = setting.Groups[2].Value;
                switch (setting.Groups[1].Value.ToLowerInvariant())
                {
                    case "min": minimum = Number(value, row); break;
                    case "max": maximum = Number(value, row); break;
                    case "ticks": ticks = Math.Clamp((int)Number(value, row), 1, 12); break;
                    case "showlegend": legend = !value.Equals("false", StringComparison.OrdinalIgnoreCase); break;
                }
                continue;
            }
            if (Starts(row.Text, "axis "))
            {
                foreach (var field in Split(row.Text[5..], ','))
                {
                    var axis = Match(field.Trim(), @"^(" + Id + @")(?:\[(.*)\])?$");
                    if (!axis.Success) throw row.Error("雷达图轴语法无效");
                    axes[axis.Groups[1].Value] = axis.Groups[2].Success ? Label(axis.Groups[2].Value) : axis.Groups[1].Value;
                }
                continue;
            }
            var curve = Match(row.Text, "^curve\\s+(" + Id + ")(?:\\[\"([^\"]+)\"\\])?\\s*\\{(.*)\\}$");
            if (!curve.Success) throw row.Error("雷达图数据系列语法无效");
            var values = Split(curve.Groups[3].Value, ',');
            var points = values.All(value => value.Contains(':'))
                ? axes.Keys.Select(axis => values.Select(value => Split(value, ':')).Where(pair => pair[0].Trim() == axis)
                    .Select(pair => Number(pair[1], row)).DefaultIfEmpty(minimum).First()).ToArray()
                : values.Select(value => Number(value, row)).ToArray();
            series.Add((curve.Groups[2].Success ? Label(curve.Groups[2].Value) : curve.Groups[1].Value, points));
        }
        if (axes.Count is < 3 or > 32 || series.Count is 0 or > 20 || series.Any(item => item.Values.Length != axes.Count))
            throw new FormatException("雷达图需要 3 至 32 个轴，每个系列应提供对应的数值。");
        float high = maximum ?? series.Max(item => item.Values.Max());
        if (high <= minimum) high = minimum + 1;
        float y = scene.Header + 220;
        const float x = 260, radius = 146;
        Vector2 DirectionAt(int i)
        {
            float angle = -MathF.PI / 2 + 2 * MathF.PI * i / axes.Count;
            return new(MathF.Cos(angle), MathF.Sin(angle));
        }
        var center = new Vector2(x, y);
        var directions = Enumerable.Range(0, axes.Count).Select(DirectionAt).ToArray();
        for (int tick = 1; tick <= ticks; tick++)
        {
            float fraction = (float)tick / ticks;
            scene.Path(directions.Select(direction => center + direction * radius * fraction).ToArray(), Mark.Grid, closed: true);
            scene.Text(new(x + 6, y - radius * fraction - 8, 64, 16), FormatNumber(minimum + (high - minimum) * fraction), 10, Mark.Muted, left: true);
        }
        for (int i = 0; i < axes.Count; i++)
        {
            var ray = directions[i];
            scene.Path([center, center + ray * radius], Mark.Grid);
            var at = center + ray * (radius + 35);
            scene.Text(new(at.X - 67, at.Y - 17, 134, 34), axes.Values.ElementAt(i), 12, bold: true);
        }
        for (int i = 0; i < series.Count; i++)
        {
            var curve = series[i];
            var color = Mark.Accent(i);
            var locations = curve.Values.Select((value, axis) => center + directions[axis] * radius * Math.Clamp((value - minimum) / (high - minimum), 0, 1)).ToArray();
            scene.Path(locations, color, style: LineStyle.Thick, closed: true);
            foreach (var point in locations) scene.Box(new(point.X - 3, point.Y - 3, 6, 6), Shape.Circle, color, color);
            if (!legend) continue;
            float lx = 24 + i % 3 * 163, ly = y + 199 + i / 3 * 22;
            scene.Box(new(lx, ly + 5, 9, 9), Shape.Circle, color, color);
            scene.Text(new(lx + 14, ly, 149, 19), curve.Name, 12, left: true);
        }
        return scene.Finish(520, y + 202 + (legend ? (int)Math.Ceiling(series.Count / 3f) * 22 : 0));
    }

    private sealed class TreeCell(string name, float? value = null, string style = null)
    {
        public readonly string Name = name;
        public readonly string Style = style;
        public readonly List<TreeCell> Children = [];
        public float Total = value ?? 0;
        public bool IsLeaf => value.HasValue;
    }

    private static MermaidScene Treemap(MermaidScene scene, List<Statement> rows)
    {
        var root = new TreeCell("");
        var path = new Stack<(int Indent, TreeCell Cell)>();
        var styles = new Dictionary<string, string>();
        path.Push((-1, root));
        foreach (var row in rows)
        {
            if (Title(scene, row.Text)) continue;
            var style = Match(row.Text, @"^classDef\s+(\S+)\s+(.+)$");
            if (style.Success) { styles[style.Groups[1].Value] = style.Groups[2].Value; continue; }
            var match = Match(row.Text, "^\"([^\"]+)\"(?:\\s*:\\s*([^:]+?))?\\s*(?:::[:](" + Id + "))?$");
            if (!match.Success) throw row.Error("树图需要带引号的项目名称");
            float? value = match.Groups[2].Success ? Number(match.Groups[2].Value, row) : null;
            if (value <= 0) throw row.Error("树图权重应大于零");
            while (path.Peek().Indent >= row.Indent) path.Pop();
            var parent = path.Peek().Cell;
            if (parent.IsLeaf || path.Count > 32) throw row.Error("树图层级无效");
            var cell = new TreeCell(Label(match.Groups[1].Value), value, match.Groups[3].Value);
            parent.Children.Add(cell); path.Push((row.Indent, cell));
        }
        float Total(TreeCell cell) => cell.IsLeaf ? cell.Total : cell.Total = cell.Children.Sum(Total);
        float total = Total(root);
        if (total <= 0) throw new FormatException("树图需要带数值的叶节点。");
        const float width = 650, height = 390;
        void Draw(TreeCell parent, Rect rect, int depth, int baseColor)
        {
            bool horizontal = rect.Width >= rect.Height;
            double position = horizontal ? rect.Left : rect.Top;
            foreach (var cell in parent.Children.Where(child => child.Total > 0))
            {
                int color = depth == 0 ? baseColor++ : baseColor;
                double size = (horizontal ? rect.Width : rect.Height) * cell.Total / parent.Total;
                var area = horizontal ? new Rect(position + 1, rect.Top + 1, Math.Max(0, size - 2), Math.Max(0, rect.Height - 2))
                    : new Rect(rect.Left + 1, position + 1, Math.Max(0, rect.Width - 2), Math.Max(0, size - 2));
                position += size;
                if (area.Width < 2 || area.Height < 2) continue;
                styles.TryGetValue(cell.Style, out var css);
                scene.Box(area, Shape.Box, ParseStyleColor(css ?? "", "fill") ?? Mark.Tint(color), ParseStyleColor(css ?? "", "stroke") ?? Mark.Outline);
                if (area.Width < 45 || area.Height < 20) continue;
                scene.Text(cell.IsLeaf ? new(area.X + 2, area.Y, area.Width - 4, area.Height) : new(area.X + 4, area.Y, area.Width - 8, 20),
                    cell.IsLeaf && area.Height >= 38 ? cell.Name + "\n" + FormatNumber(cell.Total) : cell.Name, cell.IsLeaf ? 12 : 13,
                    ParseStyleColor(css ?? "", "color"), bold: true);
                if (!cell.IsLeaf && area.Width > 16 && area.Height > 32)
                    Draw(cell, new(area.X + 3, area.Y + 22, area.Width - 6, area.Height - 25), depth + 1, color);
            }
        }
        Draw(root, new(10, scene.Header, width - 20, height), 0, 0);
        return scene.Finish(width, scene.Header + height + 10);
    }

    private static MermaidScene Sankey(MermaidScene scene, List<Statement> rows)
    {
        var graph = new Graph();
        var data = new List<(GraphNode From, GraphNode To, float Value)>();
        foreach (var row in rows)
        {
            if (Title(scene, row.Text)) continue;
            var csv = Split(row.Text, ',');
            if (csv.Count != 3) throw row.Error("桑基图需要来源、目标和数值三列");
            float value = Number(csv[2], row);
            if (value <= 0) throw row.Error("流量须大于零");
            var from = graph.Node(Label(csv[0])); var to = graph.Node(Label(csv[1]));
            if (from == to) throw row.Error("流量不能指向相同节点");
            data.Add((from, to, value));
        }
        if (data.Count == 0 || data.Count > 420) throw new FormatException("桑基图需要 1 至 420 条流量。");
        var outgoing = data.ToLookup(item => item.From);
        var incoming = data.ToLookup(item => item.To);
        var indegree = graph.Nodes.Values.ToDictionary(node => node, node => incoming[node].Count());
        var ranks = graph.Nodes.Values.ToDictionary(node => node, _ => 0);
        var queue = new Queue<GraphNode>(graph.Nodes.Values.Where(node => indegree[node] == 0));
        int processed = 0;
        while (queue.TryDequeue(out var node))
        {
            processed++;
            foreach (var edge in outgoing[node])
            {
                ranks[edge.To] = Math.Max(ranks[edge.To], ranks[node] + 1);
                if (--indegree[edge.To] == 0) queue.Enqueue(edge.To);
            }
        }
        if (processed != graph.Nodes.Count) throw new FormatException("桑基图的流量出现闭环。");
        var layers = graph.Nodes.Values.GroupBy(node => ranks[node]).ToArray();
        var volumes = graph.Nodes.Values.ToDictionary(node => node, node => Math.Max(incoming[node].Sum(item => item.Value), outgoing[node].Sum(item => item.Value)));
        float factor = 300 / layers.Max(layer => layer.Sum(node => volumes[node]));
        float top = scene.Header + 26;
        var positions = new Dictionary<GraphNode, (float X, float Y, float Height, int Color)>();
        float height = 0;
        foreach (var layer in layers)
        {
            float y = top;
            foreach (var node in layer)
            {
                float size = Math.Max(4, volumes[node] * factor);
                positions[node] = (70 + layer.Key * 190, y, size, positions.Count);
                y += size + 17;
            }
            height = Math.Max(height, y);
        }
        var fromOffset = graph.Nodes.Values.ToDictionary(node => node, _ => 0f);
        var toOffset = graph.Nodes.Values.ToDictionary(node => node, _ => 0f);
        foreach (var edge in data)
        {
            var a = positions[edge.From]; var b = positions[edge.To];
            float band = Math.Max(1, edge.Value * factor);
            float y0 = a.Y + fromOffset[edge.From], y1 = b.Y + toOffset[edge.To];
            fromOffset[edge.From] += band; toOffset[edge.To] += band;
            var points = new Vector2[26];
            for (int i = 0; i <= 12; i++)
            {
                float t = i / 12f, ease = t * t * (3 - 2 * t);
                float x = a.X + 12 + (b.X - a.X - 12) * t, yy = y0 + (y1 - y0) * ease;
                points[i] = new(x, yy); points[25 - i] = new(x, yy + band);
            }
            scene.Path(points, Mark.Tint(a.Color), closed: true, fill: Mark.Tint(a.Color));
        }
        foreach (var (node, position) in positions)
        {
            var (x, y, h, color) = position;
            scene.Box(new(x, y, 12, h), Shape.Round, Mark.Accent(color), Mark.Accent(color));
            scene.Text(new(x + 17, y + h / 2 - 15, 112, 30), node.Name, 12, bold: true, left: true);
        }
        return scene.Finish(160 + layers.Length * 190, height + 12);
    }
}
