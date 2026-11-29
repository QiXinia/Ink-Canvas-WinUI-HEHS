using System.Globalization;
using System.Numerics;
using Windows.Foundation;

namespace InkCanvas.Modules.AiAssistant.Mermaid;

internal static partial class MermaidParser
{
    private sealed record Period(string Group, string Name, List<string> Events);
    private static MermaidScene Timeline(MermaidScene scene, List<Statement> rows)
    {
        string section = "";
        var periods = new List<Period>();
        foreach (var row in rows)
        {
            string text = row.Text;
            if (Title(scene, text)) continue;
            if (Starts(text, "section ")) { section = Label(text[8..]); continue; }
            var fields = Split(text, ':').Select(Label).ToArray();
            if (fields[0].Length > 0) periods.Add(new(section, fields[0], []));
            if (periods.Count == 0 || periods.Count > 120) throw row.Error("时间线需要 1 至 120 个阶段");
            periods[^1].Events.AddRange(fields.Skip(1).Where(item => item.Length > 0));
        }
        if (periods.Count == 0) throw new FormatException("时间线没有阶段。");
        float top = scene.Header, width = periods.Count * 160 + 28;
        scene.Line(14, top + 50, width - 14, top + 50, Mark.Outline, end: Tip.Arrow);
        float bottom = top + 76;
        int group = 0;
        string previous = null;
        for (int i = 0; i < periods.Count; i++)
        {
            var period = periods[i];
            float x = 14 + i * 160;
            if (period.Group != previous)
            {
                if (i > 0) group++;
                previous = period.Group;
                scene.Text(new(x, top, 155, 23), period.Group, 12, Mark.Accent(group), bold: true, left: true);
            }
            scene.Box(new(x + 4, top + 28, 146, 43), Shape.Round, Mark.Tint(group), Mark.Accent(group));
            scene.Text(new(x + 8, top + 30, 138, 39), period.Name, 14, bold: true);
            float y = top + 87;
            foreach (var item in period.Events)
            {
                string label = DiagramText.Wrap(item, 132, 13);
                float h = Math.Max(36, DiagramText.Height(label, 13) + 10);
                scene.Line(x + 77, y - 16, x + 77, y, Mark.Accent(group));
                scene.Box(new(x + 4, y, 146, h), Shape.Round, Mark.Surface, Mark.Outline);
                scene.Text(new(x + 9, y + 1, 136, h - 2), label, 13);
                y += h + 12;
            }
            bottom = Math.Max(bottom, y);
        }
        return scene.Finish(width, bottom + 9);
    }

    private static MermaidScene Journey(MermaidScene scene, List<Statement> rows)
    {
        var tasks = new List<(string Section, string Name, float Score, string[] People)>();
        string section = "";
        foreach (var row in rows)
        {
            if (Title(scene, row.Text)) continue;
            if (Starts(row.Text, "section ")) { section = Label(row.Text[8..]); continue; }
            var fields = Split(row.Text, ':');
            if (fields.Count < 2) throw row.Error("旅程任务缺少分数");
            float score = Number(fields[1], row);
            if (score is < 0 or > 5) throw row.Error("旅程分数须介于 0 和 5");
            string[] people = fields.Count > 2 ? Split(fields[2], ',').Select(Label).ToArray() : [];
            tasks.Add((section, Label(fields[0]), score, people));
        }
        if (tasks.Count is 0 or > 112) throw new FormatException("用户旅程需要 1 至 112 项任务。");
        const float slot = 130;
        float x = 54, top = scene.Header + 86, width = x + slot * tasks.Count + 21;
        for (int score = 0; score <= 5; score++)
        {
            float line = top + (5 - score) * 26;
            scene.Line(x, line, width - 12, line, Mark.Grid);
            scene.Text(new(6, line - 9, 41, 18), score.ToString(CultureInfo.InvariantCulture), 11, Mark.Muted);
        }
        var points = new List<Vector2>();
        string group = null;
        int color = -1;
        foreach (var task in tasks)
        {
            if (task.Section != group)
            {
                group = task.Section; color++;
                scene.Text(new(x, top - 82, 3 * slot, 22), group, 12, Mark.Accent(color), bold: true, left: true);
            }
            scene.Box(new(x + 2, top - 55, slot - 5, 44), Shape.Round, Mark.Tint(color), Mark.Outline);
            scene.Text(new(x + 6, top - 53, slot - 13, 40), task.Name, 13, bold: true);
            float y = top + (5 - task.Score) * 26;
            float middle = x + slot / 2;
            points.Add(new(middle, y));
            scene.Text(new(x + 3, top + 137, slot - 6, 46), string.Join("、", task.People), 11, Mark.Muted);
            x += slot;
        }
        scene.Path(points.ToArray(), Mark.Accent(0), style: LineStyle.Thick);
        foreach (var point in points) scene.Box(new(point.X - 5, point.Y - 5, 10, 10), Shape.Circle, Mark.Accent(0), Mark.Surface);
        return scene.Finish(width, top + 194);
    }

    private sealed record Commit(int Branch, string Name, string Tag, int Prior, int Merged, string Type);
    private static MermaidScene Git(MermaidScene scene, List<Statement> rows, string options)
    {
        var branches = new List<string> { "main" };
        var heads = new Dictionary<string, int>(StringComparer.Ordinal) { ["main"] = -1 };
        var commits = new List<Commit>();
        string current = "main";
        var declared = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (Title(scene, row.Text)) continue;
            var command = Match(row.Text, @"^(commit|branch|checkout|switch|merge|cherry-pick)\b\s*(.*)$");
            if (!command.Success) throw row.Error();
            string action = command.Groups[1].Value.ToLowerInvariant(), arguments = command.Groups[2].Value;
            string branch = Label(Match(arguments, "^(\"[^\"]+\"|\\S+)").Value);
            if (action == "branch")
            {
                if (branch.Length == 0 || !heads.TryAdd(branch, heads[current])) throw row.Error("分支缺少名称或重名");
                branches.Add(branch); continue;
            }
            if (action is "checkout" or "switch")
            {
                if (!heads.ContainsKey(branch)) throw row.Error("分支尚未定义");
                current = branch; continue;
            }
            int merge = -1;
            if (action == "merge" && (!heads.TryGetValue(branch, out merge) || merge < 0)) throw row.Error("要合并的分支没有提交");
            string name = Property("id");
            if (action == "cherry-pick" && !declared.TryGetValue(name, out merge)) throw row.Error("要拣选的提交尚未定义");
            if (name.Length == 0) name = action == "merge" ? "merge " + branch : (commits.Count + 1).ToString(CultureInfo.InvariantCulture);
            if (action != "cherry-pick") declared[name] = commits.Count;
            commits.Add(new(branches.IndexOf(current), name, Property("tag"), heads[current], merge, Property("type")));
            heads[current] = commits.Count - 1;
            string Property(string key) => Label(Match(arguments, "(?:^|\\s)" + key + "\\s*:\\s*(\"[^\"]*\"|[^\\s,]+)").Groups[1].Value);
        }
        if (commits.Count == 0) throw new FormatException("Git 图没有提交。");
        bool vertical = Direction(options) is "TB" or "BT" && options.Length > 0;
        bool reverse = options.Equals("BT", StringComparison.OrdinalIgnoreCase);
        const float pitch = 112, lane = 92;
        float top = scene.Header;
        Vector2 Location(int index, int branch) => vertical
            ? new(76 + branch * lane, top + 54 + (reverse ? commits.Count - index - 1 : index) * pitch)
            : new(134 + index * pitch, top + 28 + branch * lane);
        for (int i = 0; i < branches.Count; i++)
        {
            var a = Location(0, i); var b = Location(commits.Count - 1, i);
            if (vertical) scene.Line(a.X, Math.Min(a.Y, b.Y) - 19, a.X, Math.Max(a.Y, b.Y) + 36, Mark.Grid);
            else scene.Line(a.X - 30, a.Y, b.X + 35, a.Y, Mark.Grid);
            scene.Text(vertical ? new(a.X - 45, top, 90, 22) : new(5, a.Y - 18, 92, 34), branches[i], 12, Mark.Accent(i), bold: true);
        }
        for (int i = 0; i < commits.Count; i++)
        {
            var commit = commits[i]; var at = Location(i, commit.Branch);
            foreach (int previousIndex in new[] { commit.Prior, commit.Merged }.Distinct())
                if (previousIndex >= 0)
                {
                    var previous = Location(previousIndex, commits[previousIndex].Branch);
                    scene.Path([previous, at], Mark.Accent(commit.Branch), style: previousIndex == commit.Merged ? LineStyle.Dashed : LineStyle.Thick);
                }
        }
        for (int i = 0; i < commits.Count; i++)
        {
            var commit = commits[i]; var point = Location(i, commit.Branch);
            var mark = Mark.Accent(commit.Branch);
            scene.Box(new(point.X - 7, point.Y - 7, 14, 14), commit.Type.Equals("HIGHLIGHT", StringComparison.OrdinalIgnoreCase)
                ? Shape.Diamond : Shape.Circle, commit.Type.Equals("REVERSE", StringComparison.OrdinalIgnoreCase) ? Mark.Surface : mark, mark);
            scene.Text(new(point.X - 52, point.Y + 8, 104, 34), commit.Name, 11, bold: true);
            scene.Text(new(point.X - 52, point.Y + 37, 104, 20), commit.Tag, 11, mark);
        }
        return scene.Finish(vertical ? 96 + lane * branches.Count : 105 + pitch * commits.Count,
            vertical ? top + 28 + pitch * commits.Count : top + lane * branches.Count + 13);
    }
}
