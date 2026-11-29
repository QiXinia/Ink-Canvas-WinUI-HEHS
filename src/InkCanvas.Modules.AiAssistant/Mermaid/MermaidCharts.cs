using System.Globalization;
using System.Numerics;
using Windows.Foundation;

namespace InkCanvas.Modules.AiAssistant.Mermaid;

internal static partial class MermaidParser
{
    private static MermaidScene Pie(MermaidScene scene, List<Statement> rows, string options)
    {
        bool showData = Starts(options, "showData");
        if (showData) options = options[8..].Trim();
        if (options.Length > 0 && !Title(scene, options)) throw new FormatException("饼图标题语法无效。");
        var data = new List<(string Name, float Weight)>();
        foreach (var row in rows)
        {
            if (Title(scene, row.Text)) continue;
            var match = Match(row.Text, "^\"(.+)\"\\s*:\\s*(.+)$");
            if (!match.Success) throw row.Error("饼图需要带引号的分类及数值");
            float value = Number(match.Groups[2].Value, row);
            if (value < 0) throw row.Error("饼图数值须为非负");
            data.Add((Label(match.Groups[1].Value), value));
        }
        double sum = data.Sum(item => (double)item.Weight);
        if (sum <= 0 || data.Count > 100) throw new FormatException("饼图需要 1 至 100 个非负分类且总量大于零。");
        float y = scene.Header + 8;
        float radius = 108, centerY = y + radius + 6, legend = y;
        double angle = -Math.PI / 2;
        for (int i = 0; i < data.Count; i++)
        {
            var (name, weight) = data[i];
            double fraction = weight / sum;
            var color = Mark.Accent(i);
            if (fraction > 0)
            {
                double sweep = Math.PI * 2 * fraction;
                int steps = Math.Max(3, (int)Math.Ceiling(fraction * 120));
                var points = new Vector2[steps + 2];
                points[0] = new(130, centerY);
                for (int j = 0; j <= steps; j++)
                {
                    double a = angle + sweep * j / steps;
                    points[j + 1] = new(130 + radius * (float)Math.Cos(a), centerY + radius * (float)Math.Sin(a));
                }
                scene.Path(points, Mark.Surface, closed: true, fill: color);
                if (fraction >= .05)
                {
                    double a = angle + sweep / 2;
                    scene.Text(new(130 + .69 * radius * Math.Cos(a) - 22, centerY + .69 * radius * Math.Sin(a) - 10, 44, 20),
                        (fraction * 100).ToString("0", CultureInfo.InvariantCulture) + "%", 11, Mark.Surface, bold: true);
                }
                angle += sweep;
            }
            if (showData) name += "  " + weight.ToString("G", CultureInfo.InvariantCulture);
            name = DiagramText.Wrap(name, 222, 13);
            float height = Math.Max(26, DiagramText.Height(name, 13));
            scene.Box(new(253, legend + 7, 12, 12), Shape.Round, color, color);
            scene.Text(new(274, legend, 230, height), name, 13, left: true); legend += height;
        }
        scene.Description ??= string.Join("、", data.Select(item => item.Name));
        return scene.Finish(520, Math.Max(y + radius * 2 + 20, legend + 18));
    }

    private sealed record Series(bool Bar, float[] Values, string Name);
    private static MermaidScene XYChart(MermaidScene scene, List<Statement> rows, string options)
    {
        bool horizontal = Starts(options, "horizontal");
        string xTitle = "", yTitle = "";
        float? lower = null, upper = null;
        string[] categories = [];
        var series = new List<Series>();
        foreach (var row in rows)
        {
            string text = row.Text;
            if (Title(scene, text)) continue;
            var data = Match(text, "^(bar|line)\\s*(?:\"([^\"]*)\"\\s*)?\\[([^\\]]+)\\]$");
            if (data.Success)
            {
                series.Add(new(Starts(data.Groups[1].Value, "bar"), Split(data.Groups[3].Value, ',').Select(value => Number(value, row)).ToArray(), Label(data.Groups[2].Value)));
                continue;
            }
            var axis = Match(text, "^(x-axis|y-axis)\\s*(?:\"([^\"]*)\"\\s*)?(.*)$");
            if (!axis.Success) throw row.Error();
            string range = axis.Groups[3].Value.Trim();
            if (Starts(axis.Groups[1].Value, "x-axis"))
            {
                xTitle = Label(axis.Groups[2].Value);
                if (range.StartsWith('[') && range.EndsWith(']')) categories = Split(range[1..^1], ',').Select(Label).ToArray();
                else if (range.Length > 0)
                {
                    var numbers = Match(range, @"^(-?[\d.]+)\s*-->\s*(-?[\d.]+)$");
                    if (!numbers.Success) throw row.Error("横轴范围语法无效");
                    float a = Number(numbers.Groups[1].Value, row), b = Number(numbers.Groups[2].Value, row);
                    if (b < a) throw row.Error("横轴范围顺序无效");
                    int steps = Math.Clamp((int)(b - a) + 1, 1, 180);
                    categories = Enumerable.Range(0, steps).Select(i => FormatNumber(steps == 1 ? a : a + i * (b - a) / (steps - 1))).ToArray();
                }
            }
            else
            {
                yTitle = Label(axis.Groups[2].Value);
                if (range.Length == 0) continue;
                var limits = Match(range, @"^(-?[\d.e+]+)\s*-->\s*(-?[\d.e+]+)$");
                if (!limits.Success) throw row.Error("纵轴范围语法无效");
                lower = Number(limits.Groups[1].Value, row); upper = Number(limits.Groups[2].Value, row);
                if (lower >= upper) throw row.Error("纵轴下限必须小于上限");
            }
        }
        if (series.Count is 0 or > 24) throw new FormatException("坐标图需要 1 至 24 个数据系列。");
        int count = Math.Max(categories.Length, series.Max(item => item.Values.Length));
        if (count is 0 or > 180) throw new FormatException("坐标图分类超过 180。");
        float min = lower ?? Math.Min(0, series.Min(item => item.Values.Min()));
        float max = upper ?? Math.Max(0, series.Max(item => item.Values.Max()));
        if (max <= min) max = min + 1;
        const float left = 86;
        float top = scene.Header + 24, w = horizontal ? 462 : Math.Max(400, count * 55), h = horizontal ? Math.Max(235, count * 32) : 252;
        int barCount = series.Count(item => item.Bar), barIndex = 0;
        float slot = (horizontal ? h : w) / count;
        float Ratio(float value) => Math.Clamp((value - min) / (max - min), 0, 1);
        Vector2 Point(float index, float value) => horizontal ? new(left + w * Ratio(value), top + (index + .5f) * slot)
            : new(left + (index + .5f) * slot, top + h * (1 - Ratio(value)));
        for (int i = 0; i <= 5; i++)
        {
            float at = i / 5f;
            string label = FormatNumber(min + (max - min) * at);
            if (horizontal)
            {
                float x = left + w * at; scene.Line(x, top, x, top + h, Mark.Grid);
                scene.Text(new(x - 29, top + h + 4, 58, 19), label, 11, Mark.Muted);
            }
            else
            {
                float y = top + h * (1 - at); scene.Line(left, y, left + w, y, Mark.Grid);
                scene.Text(new(2, y - 9, left - 9, 18), label, 11, Mark.Muted);
            }
        }
        for (int i = 0; i < count; i++)
        {
            string name = i < categories.Length ? categories[i] : (i + 1).ToString(CultureInfo.InvariantCulture);
            if (horizontal) scene.Text(new(2, top + i * slot, left - 9, slot), name, 11, Mark.Muted);
            else scene.Text(new(left + i * slot, top + h + 3, slot, 40), name, 11, Mark.Muted);
        }
        scene.Box(new(left, top, w, 1), Shape.Box, Mark.Outline, Mark.Outline);
        scene.Line(left, top, left, top + h, Mark.Outline);
        scene.Line(left, top + h, left + w, top + h, Mark.Outline);
        for (int group = 0; group < series.Count; group++)
        {
            var data = series[group];
            var color = Mark.Accent(group);
            var points = data.Values.Select((value, index) => Point(index, value)).ToArray();
            if (data.Bar)
            {
                float band = slot * .75f / barCount, shift = (barIndex++ - (barCount - 1) / 2f) * band;
                var origin = Point(0, 0);
                foreach (var point in points)
                {
                    var rect = horizontal ? new Rect(Math.Min(origin.X, point.X), point.Y + shift - band / 2, Math.Max(1, Math.Abs(point.X - origin.X)), band * .83f)
                        : new Rect(point.X + shift - band / 2, Math.Min(origin.Y, point.Y), band * .83f, Math.Max(1, Math.Abs(point.Y - origin.Y)));
                    scene.Box(rect, Shape.Box, color, color);
                }
            }
            else
            {
                scene.Path(points, color, style: LineStyle.Thick);
                foreach (var point in points) scene.Box(new(point.X - 4, point.Y - 4, 8, 8), Shape.Circle, color, color);
            }
            if (data.Name.Length > 0)
            {
                float x = left + group % 5 * (w / 5);
                float y = top + h + 58 + group / 5 * 20;
                scene.Box(new(x, y + 3, 9, 9), Shape.Circle, color, color);
                scene.Text(new(x + 13, y, w / 5 - 13, 18), data.Name, 11, left: true);
            }
        }
        scene.Text(new(left, top - 23, w, 20), horizontal ? xTitle : yTitle, 13, Mark.Muted, left: true);
        scene.Text(new(left, top + h + 36, w, 20), horizontal ? yTitle : xTitle, 13, Mark.Muted, bold: true);
        return scene.Finish(left + w + 22, top + h + 64 + (series.Any(item => item.Name.Length > 0) ? (int)Math.Ceiling(series.Count / 5f) * 20 : 0));
    }

    private static MermaidScene Quadrant(MermaidScene scene, List<Statement> rows)
    {
        var labels = new string[4];
        var pointData = new List<(string Name, float X, float Y)>();
        string left = "", right = "", low = "", high = "";
        foreach (var row in rows)
        {
            if (Title(scene, row.Text)) continue;
            var axis = Match(row.Text, @"^([xy])-axis\s+(.+?)\s*-->\s*(.+)$");
            if (axis.Success)
            {
                if (axis.Groups[1].Value.Equals("x", StringComparison.OrdinalIgnoreCase))
                { left = Label(axis.Groups[2].Value); right = Label(axis.Groups[3].Value); }
                else { low = Label(axis.Groups[2].Value); high = Label(axis.Groups[3].Value); }
                continue;
            }
            var section = Match(row.Text, @"^quadrant-([1-4])\s+(.+)$");
            if (section.Success) { labels[section.Groups[1].Value[0] - '1'] = Label(section.Groups[2].Value); continue; }
            var point = Match(row.Text, @"^(.+?)\s*:\s*\[\s*([^,]+),\s*([^\]]+)\](?:\s*:::\S+)?$");
            if (!point.Success) throw row.Error();
            float x = Number(point.Groups[2].Value, row), y = Number(point.Groups[3].Value, row);
            if (x is < 0 or > 1 || y is < 0 or > 1) throw row.Error("象限图坐标须介于 0 和 1");
            pointData.Add((Label(point.Groups[1].Value), x, y));
        }
        const float margin = 70, size = 400;
        float top = scene.Header + 28;
        (int X, int Y)[] positions = [(1, 0), (0, 0), (0, 1), (1, 1)];
        for (int i = 0; i < 4; i++)
        {
            var (x, y) = positions[i];
            var rect = new Rect(margin + x * size / 2, top + y * size / 2, size / 2, size / 2);
            scene.Box(rect, Shape.Box, Mark.Tint(i), Mark.Outline);
            scene.Text(new(rect.X + 4, rect.Y + 4, rect.Width - 8, 23), labels[i], 13, Mark.Muted, bold: true);
        }
        foreach (var (name, x, y) in pointData)
        {
            float px = margin + x * size, py = top + (1 - y) * size;
            scene.Box(new(px - 4, py - 4, 8, 8), Shape.Circle, Mark.Text, Mark.Surface);
            float labelX = x > .8f ? px - 116 : px + 6;
            scene.Text(new(labelX, py - 14, 110, 28), name, 11, left: x <= .8f);
        }
        scene.Text(new(margin, top + size + 3, size / 2, 30), left, 12, Mark.Muted);
        scene.Text(new(margin + size / 2, top + size + 3, size / 2, 30), right, 12, Mark.Muted);
        scene.Text(new(3, top - 22, margin - 6, 38), high, 12, Mark.Muted);
        scene.Text(new(3, top + size - 16, margin - 6, 38), low, 12, Mark.Muted);
        return scene.Finish(size + margin * 2, top + size + 44);
    }

    private static string FormatNumber(float number) => number.ToString("0.##", CultureInfo.InvariantCulture);
}
