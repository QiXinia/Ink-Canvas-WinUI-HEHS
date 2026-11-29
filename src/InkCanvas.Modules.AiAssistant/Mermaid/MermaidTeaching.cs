using System.Numerics;
using Windows.Foundation;

namespace InkCanvas.Modules.AiAssistant.Mermaid;

internal static partial class MermaidParser
{
    private static MermaidScene Cynefin(MermaidScene scene, List<Statement> rows)
    {
        string[] domains = ["complex", "complicated", "chaotic", "clear", "confusion"];
        var items = domains.Select(_ => new List<string>()).ToArray();
        var links = new List<(int From, int To, string Caption)>();
        int active = -1;
        foreach (var row in rows)
        {
            if (Title(scene, row.Text)) continue;
            int chosen = Array.IndexOf(domains, row.Text.ToLowerInvariant());
            if (chosen >= 0) { active = chosen; continue; }
            var edge = Match(row.Text, @"^(\w+)\s*-->\s*(\w+)(?:\s*:\s*(.+))?$");
            if (edge.Success)
            {
                int from = Array.IndexOf(domains, edge.Groups[1].Value.ToLowerInvariant()), to = Array.IndexOf(domains, edge.Groups[2].Value.ToLowerInvariant());
                if (from < 0 || to < 0) throw row.Error("决策域不存在");
                links.Add((from, to, Label(edge.Groups[3].Value)));
            }
            else if (active >= 0 && row.Text.StartsWith('"') && row.Text.EndsWith('"')) items[active].Add(Label(row.Text));
            else throw row.Error("请先声明决策域，再添加带引号的项目");
        }
        const float w = 240, gap = 88;
        float top = scene.Header + 12, h = Math.Max(150, items.Take(4).Max(group => group.Count) * 26 + 47);
        var areas = Enumerable.Range(0, 4).Select(i => new Rect(16 + i % 2 * (w + gap), top + i / 2 * (h + gap), w, h))
            .Append(new Rect(16 + w - 23, top + h + 8, gap + 46, gap - 16)).ToArray();
        for (int i = 0; i < areas.Length; i++)
        {
            var area = areas[i];
            scene.Box(area, Shape.Round, Mark.Tint(i), Mark.Outline);
            scene.Text(new(area.X + 4, area.Y + 4, area.Width - 8, 23), domains[i].ToUpperInvariant(), 13, Mark.Accent(i), bold: true);
            scene.Text(new(area.X + 9, area.Y + 34, area.Width - 18, area.Height - 39), string.Join('\n', items[i]), 13);
        }
        foreach (var (from, to, label) in links)
        {
            var a = areas[from]; var b = areas[to];
            bool sameRow = Math.Abs((a.Top + a.Height / 2) - (b.Top + b.Height / 2)) < 1;
            var edge = Route(a, b, sameRow, from == to, 0, 0);
            scene.Path(edge, end: Tip.Arrow);
            var center = (edge[0] + edge[^1]) / 2;
            var tag = new Rect(center.X - 42, center.Y - 21, 84, 42);
            if (label.Length == 0) continue;
            scene.Box(tag, Shape.Round, Mark.Surface, Mark.Surface);
            scene.Text(tag, label, 10, Mark.Muted);
        }
        return scene.Finish(w * 2 + gap + 32, top + h * 2 + gap + 16);
    }

    private sealed record MapPoint(string Name, float Value, float Evolution, Vector2 Offset, string Kind, string Tags, string Parent);

    private static MermaidScene Wardley(MermaidScene scene, List<Statement> rows)
    {
        var nodes = new Dictionary<string, MapPoint>(StringComparer.Ordinal);
        var notes = new List<MapPoint>();
        var edges = new List<(string From, string To, string Arrow)>();
        var moves = new List<(string Name, float Evolution, float? Value)>();
        (string Name, float End)[] stages = [("Genesis", .25f), ("Custom", .5f), ("Product", .75f), ("Commodity", 1)];
        string parent = null;
        float width = 720, height = 485;
        foreach (var row in rows)
        {
            if (Title(scene, row.Text)) continue;
            if (row.Text == "}" && parent is not null) { parent = null; continue; }
            var pipeline = Match(row.Text, @"^pipeline\s+(.+?)\s*\{$");
            if (pipeline.Success)
            {
                parent = Label(pipeline.Groups[1].Value);
                if (!nodes.ContainsKey(parent)) throw row.Error("管线组件需要先定义");
                continue;
            }
            var canvas = Match(row.Text, @"^size\s*\[([^,]+),([^\]]+)\]$");
            if (canvas.Success)
            {
                width = Math.Clamp(Number(canvas.Groups[1].Value, row), 400, 1600);
                height = Math.Clamp(Number(canvas.Groups[2].Value, row), 320, 1200); continue;
            }
            if (Starts(row.Text, "evolution "))
            {
                string[] values = row.Text[10..].Split("->", StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                if (values.Length is 0 or > 16) throw row.Error("演化阶段数量无效");
                stages = values.Select((value, i) =>
                {
                    int at = value.LastIndexOf('@');
                    return at < 0 ? (Label(value), (i + 1f) / values.Length) : (Label(value[..at]), Coordinate(value[(at + 1)..], row));
                }).ToArray();
                if (stages.Zip(stages.Skip(1)).Any(pair => pair.First.End >= pair.Second.End) || stages[0].End == 0) throw row.Error("演化轴分段顺序无效");
                continue;
            }
            var evolve = Match(row.Text, @"^evolve\s+(.+)\s+(\d+(?:\.\d+)?)$");
            if (evolve.Success) { moves.Add((Label(evolve.Groups[1].Value), Coordinate(evolve.Groups[2].Value, row), null)); continue; }
            var trend = Match(row.Text, @"^(.+?)\s*-\.-\s*\(([^,]+),([^)]+)\)$");
            if (trend.Success)
            {
                moves.Add((Label(trend.Groups[1].Value), Coordinate(trend.Groups[2].Value, row), Coordinate(trend.Groups[3].Value, row))); continue;
            }
            var point = Match(row.Text, @"^(component|anchor|note|accelerator|deaccelerator)\s+(.+?)\s*\[([^,\]]+)(?:,([^\]]+))?\]\s*(?:label\s*\[([^,]+),([^\]]+)\])?\s*(.*)$");
            if (point.Success)
            {
                string kind = point.Groups[1].Value.ToLowerInvariant(), name = Label(point.Groups[2].Value);
                bool inside = parent is not null && !point.Groups[4].Success;
                float value = inside ? nodes[parent].Value : Coordinate(point.Groups[3].Value, row);
                float evolution = inside ? Coordinate(point.Groups[3].Value, row) : Coordinate(point.Groups[4].Value, row);
                var offset = point.Groups[5].Success
                    ? new Vector2(Math.Clamp(Number(point.Groups[5].Value, row), -220, 220), Math.Clamp(Number(point.Groups[6].Value, row), -120, 120)) : new(10, -24);
                var item = new MapPoint(name, value, evolution, offset, kind, point.Groups[7].Value, parent);
                if (kind is "anchor" or "component") nodes[name] = item;
                else notes.Add(item);
                continue;
            }
            var edge = Match(row.Text, @"^(.+?)\s*(->|\+(?:'[^']*')?<?>)\s*(.+)$");
            if (!edge.Success) throw row.Error("无法识别沃德利地图语句");
            edges.Add((Label(edge.Groups[1].Value), Label(edge.Groups[3].Value), edge.Groups[2].Value));
        }
        if (parent is not null) throw new FormatException("管线缺少结束符。");
        const float left = 105, right = 92;
        float top = scene.Header + 52, plotWidth = width - left - right, plotHeight = height - 90;
        var all = nodes.Values.ToArray();
        Vector2 Position(float value, float evolution) => new(left + evolution * plotWidth, top + (1 - value) * plotHeight);
        Vector2 At(MapPoint point) => Position(point.Value, point.Evolution);
        scene.Text(new(5, top - 31, 96, 28), "Visibility", 12, Mark.Muted);
        scene.Line(left, top + plotHeight, left + plotWidth + 15, top + plotHeight, Mark.Outline, end: Tip.Arrow);
        scene.Line(left, top + plotHeight, left, top - 10, Mark.Outline, end: Tip.Arrow);
        float previous = 0;
        foreach (var (label, stop) in stages)
        {
            float x = left + previous * plotWidth, next = left + stop * plotWidth;
            scene.Line(next, top, next, top + plotHeight, Mark.Grid, LineStyle.Dashed);
            scene.Text(new(x, top + plotHeight + 5, next - x, 42), label, 12, Mark.Muted);
            previous = stop;
        }
        foreach (var group in all.Where(item => item.Parent is not null).GroupBy(item => item.Parent))
        {
            var ends = group.Select(At).OrderBy(point => point.X).ToArray();
            scene.Box(new(ends[0].X - 12, ends[0].Y - 12, ends[^1].X - ends[0].X + 24, 24), Shape.Round, Mark.Tint(1), Mark.Outline);
        }
        foreach (var (from, to, arrow) in edges)
        {
            var a = At(Find(from)); var b = At(Find(to));
            scene.Path([a, b], Mark.Muted, start: arrow.Contains('<') ? Tip.Open : Tip.None, end: Tip.Open,
                style: arrow.StartsWith('+') ? LineStyle.Dashed : LineStyle.Solid);
        }
        foreach (var (name, next, value) in moves)
        {
            var item = Find(name);
            scene.Path([At(item), Position(value ?? item.Value, next)], Mark.Accent(4), end: Tip.Arrow, style: LineStyle.Dashed);
        }
        foreach (var point in all.Concat(notes))
        {
            var at = At(point);
            if (point.Kind is "note" or "accelerator" or "deaccelerator")
            {
                var rect = new Rect(at.X - 58, at.Y - 22, 116, 44);
                scene.Box(rect, Shape.Note, Mark.Tint(3), Mark.Outline);
                scene.Text(rect, point.Name, 11); continue;
            }
            var shape = point.Tags.Contains("(buy)") ? Shape.Diamond : point.Tags.Contains("(outsource)") ? Shape.Box : Shape.Circle;
            var color = Mark.Accent(point.Kind == "anchor" ? 0 : 1);
            scene.Box(new(at.X - 5, at.Y - 5, 10, 10), shape, color, color);
            scene.Text(new(Math.Max(4, at.X + point.Offset.X), Math.Max(scene.Header, at.Y + point.Offset.Y), 142, 33), point.Name, 12, bold: point.Kind == "anchor", left: true);
        }
        return scene.Finish(width + 54, top + plotHeight + 53);

        MapPoint Find(string id) => nodes.TryGetValue(id, out var item) ? item : throw new FormatException("找不到地图组件 " + id + "。");
        static float Coordinate(string value, Statement row)
        {
            float position = Number(value.Trim(), row);
            return position is < 0 or > 1 ? throw row.Error("坐标须介于 0 和 1") : position;
        }
    }

    private static MermaidScene TreeView(MermaidScene scene, List<Statement> rows)
    {
        var parents = new Stack<(int Indent, float X, float Y)>();
        float y = scene.Header, right = 300;
        foreach (var row in rows)
        {
            if (Title(scene, row.Text)) { y = Math.Max(y, scene.Header); continue; }
            string name = row.Text;
            string description = "";
            int annotation = Closing(name, 0, "##");
            if (annotation >= 0) { description = Label(name[(annotation + 2)..]); name = name[..annotation].TrimEnd(); }
            var style = Match(name, @"\s+:::(\w+)");
            if (style.Success) name = name.Remove(style.Index, style.Length);
            var icon = Match(name, @"\s+icon\([^)]*\)");
            if (icon.Success) name = name.Remove(icon.Index, icon.Length);
            name = Label(name);
            if (name.Length == 0) throw row.Error("树视图节点缺少名称");
            while (parents.TryPeek(out var higher) && higher.Indent >= row.Indent) parents.Pop();
            if (parents.Count >= 50) throw row.Error("树视图层级超过 50");
            float x = 16 + parents.Count * 26, middle = y + 14;
            if (parents.TryPeek(out var parent))
                scene.Path([new(parent.X + 5, parent.Y + 8), new(parent.X + 5, middle), new(x - 3, middle)], Mark.Outline);
            bool folder = name.EndsWith('/');
            var ink = folder || style.Success ? Mark.Accent(0) : Mark.Muted;
            scene.Box(new(x, middle - 6, 11, 12), folder ? Shape.Round : Shape.Note, Mark.Tint(0), ink);
            float width = Math.Min(380, DiagramText.Width(name) + 14);
            float detailsWidth = Math.Min(440, DiagramText.Width(description, 12) + 8);
            scene.Text(new(x + 17, y, width, 28), name, 14, bold: folder, left: true);
            scene.Text(new(x + 25 + width, y, detailsWidth, 28), description, 12, Mark.Muted, left: true);
            right = Math.Max(right, x + 32 + width + detailsWidth);
            parents.Push((row.Indent, x, middle)); y += 29;
        }
        return scene.Finish(right + 10, y + 12);
    }

    private static MermaidScene Ishikawa(MermaidScene scene, List<Statement> rows)
    {
        var statements = rows.Where(row => !Title(scene, row.Text)).ToArray();
        if (statements.Length == 0) throw new FormatException("鱼骨图缺少需要分析的问题。");
        var causes = new List<(string Name, List<(string Text, int Depth)> Details)>();
        var levels = new Stack<int>();
        for (int i = 1; i < statements.Length; i++)
        {
            var row = statements[i];
            while (levels.TryPeek(out int indent) && indent >= row.Indent) levels.Pop();
            if (levels.Count == 0) causes.Add((Label(row.Text), []));
            else causes[^1].Details.Add((Label(row.Text), levels.Count - 1));
            levels.Push(row.Indent);
        }
        float spine = scene.Header + Math.Max(96, causes.Select(cause => 86 + cause.Details.Count * 27).DefaultIfEmpty(96).Max());
        const float pitch = 255;
        float head = 105 + (causes.Count + 1) / 2 * pitch;
        scene.Line(16, spine, head, spine, Mark.Accent(0), LineStyle.Thick, Tip.Arrow);
        for (int i = 0; i < causes.Count; i++)
        {
            var (name, detail) = causes[i];
            int direction = i % 2 == 0 ? -1 : 1;
            float x = 22 + i / 2 * pitch, rootX = x + 179;
            float farY = spine + direction * (55 + detail.Count * 27);
            scene.Path([new(rootX, spine), new(x + 29, farY)], Mark.Accent(i), style: LineStyle.Thick);
            scene.Box(new(x, farY - 17, 150, 33), Shape.Round, Mark.Tint(i), Mark.Outline);
            scene.Text(new(x + 4, farY - 16, 142, 31), name, 13, bold: true);
            for (int j = 0; j < detail.Count; j++)
            {
                var item = detail[j];
                float y = farY - direction * (26 + j * 27);
                float onRib = x + 29 + 150 * (y - farY) / (spine - farY);
                float line = Math.Min(22 + item.Depth * 13, 75);
                scene.Line(onRib, y, onRib + line, y, Mark.Accent(i));
                scene.Text(new(onRib + line + 3, y - 11, 145, 22), item.Text, 12, left: true);
            }
        }
        var effect = new Rect(head, spine - 31, 161, 62);
        scene.Box(effect, Shape.Pill, Mark.Tint(0), Mark.Accent(0));
        scene.Text(new(head + 8, spine - 28, 145, 56), Label(statements[0].Text), 16, bold: true);
        return scene.Finish(head + 181, 2 * spine - scene.Header + 14);
    }

    private static MermaidScene Venn(MermaidScene scene, List<Statement> rows)
    {
        var sets = new Dictionary<string, (string Name, float? Weight)>(StringComparer.Ordinal);
        var unions = new List<(string[] Sets, string Label, float? Weight)>();
        foreach (var row in rows)
        {
            if (Title(scene, row.Text)) continue;
            var item = Match(row.Text, @"^(set|union|text)\s+(.+)$");
            if (!item.Success) throw row.Error("无法识别集合图语句");
            string kind = item.Groups[1].Value.ToLowerInvariant();
            var data = Match(item.Groups[2].Value, @"^([^[]+?)(?:\[(.*?)\])?(?:\s*:\s*(\d+(?:\.\d+)?))?$");
            if (!data.Success) throw row.Error();
            var ids = Split(data.Groups[1].Value, ',').Select(Label).ToArray();
            string name = data.Groups[2].Success ? Label(data.Groups[2].Value) : string.Join(" ∩ ", ids);
            float? weight = data.Groups[3].Success ? Number(data.Groups[3].Value, row) : null;
            if (kind == "set")
            {
                if (ids.Length != 1 || ids[0].Length == 0 || weight <= 0 || !sets.TryAdd(ids[0], (name, weight)))
                    throw row.Error("集合名称或权重无效");
            }
            else
            {
                if (ids.Any(id => !sets.ContainsKey(id)) || kind == "union" && ids.Distinct().Count() < 2) throw row.Error("集合交叠引用无效");
                unions.Add((ids, name, weight));
            }
        }
        if (sets.Count is < 1 or > 3) throw new FormatException("原生集合图支持 1 至 3 个集合。");
        float top = scene.Header + 7;
        string[] labels = sets.Values.Select(item => item.Name).ToArray();
        int count = labels.Length;
        Vector2[] centers = count switch
        {
            1 => [new(265, top + 190)],
            2 => [new(209, top + 190), new(321, top + 190)],
            _ => [new(204, top + 145), new(326, top + 145), new(265, top + 247)],
        };
        float maxWeight = sets.Values.Select(set => set.Weight ?? 1).Max();
        var radii = sets.Values.Select(set => Math.Clamp(120 * MathF.Sqrt((set.Weight ?? maxWeight) / maxWeight), 27, 120)).ToArray();
        if (count == 2)
        {
            float maximum = Math.Min(radii[0], radii[1]);
            var specified = unions.FirstOrDefault(item => item.Sets.Length == 2 && item.Weight.HasValue).Weight;
            float gap = radii.Sum() - maximum;
            if (specified.HasValue)
                gap = Spacing(radii[0], radii[1], Math.Clamp(specified.Value / maxWeight, 0, 1) * Math.PI * 120 * 120);
            centers[0].X = 265 - gap / 2; centers[1].X = 265 + gap / 2;
        }
        var origin = new Vector2(265, top + 185);
        for (int i = 0; i < count; i++)
        {
            var at = centers[i]; float radius = radii[i];
            scene.Box(new(at.X - radius, at.Y - radius, 2 * radius, 2 * radius), Shape.Circle,
                Mark.Accent(i) with { Opacity = 58 }, Mark.Accent(i));
        }
        for (int i = 0; i < count; i++)
        {
            var center = centers[i];
            if (count > 1 && Vector2.DistanceSquared(center, origin) > 1)
                center += Vector2.Normalize(center - origin) * radii[i] * .44f;
            scene.Text(new(center.X - 68, center.Y - 17, 136, 34), labels[i], 13, Mark.Accent(i), bold: true);
        }
        string[] keys = sets.Keys.ToArray();
        foreach (var region in unions)
        {
            var places = region.Sets.Select(key => centers[Array.IndexOf(keys, key)]).ToArray();
            var at = places.Aggregate(Vector2.Zero, (sum, point) => sum + point) / places.Length;
            if (count == 3 && places.Length == 2 && Vector2.DistanceSquared(at, origin) > 1)
                at += Vector2.Normalize(at - origin) * 27;
            scene.Text(new(at.X - 60, at.Y - 13, 120, 26), region.Label, 12, bold: true);
        }
        return scene.Finish(530, top + 388);

        static float Spacing(double a, double b, double overlap)
        {
            double low = Math.Abs(a - b), high = a + b;
            for (int i = 0; i < 25; i++)
            {
                double d = (low + high) / 2;
                double alpha = Math.Acos(Math.Clamp((d * d + a * a - b * b) / (2 * d * a), -1, 1));
                double beta = Math.Acos(Math.Clamp((d * d + b * b - a * a) / (2 * d * b), -1, 1));
                double area = a * a * (alpha - Math.Sin(2 * alpha) / 2) + b * b * (beta - Math.Sin(2 * beta) / 2);
                if (area > overlap) low = d; else high = d;
            }
            return (float)((low + high) / 2);
        }
    }
}
