using System.Globalization;
using System.Text.RegularExpressions;

namespace InkCanvas.Modules.AiAssistant.Mermaid;

internal static partial class MermaidParser
{
    private const string Id = @"[\p{L}\p{N}_](?:[\p{L}\p{N}_.-]*[\p{L}\p{N}_])?";
    private static readonly Regex HtmlBreak = new(@"<br\s*/?>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly TimeSpan MatchBudget = TimeSpan.FromMilliseconds(150);

    private sealed record Statement(int Line, string Text, int Indent)
    {
        public FormatException Error(string reason = "无法解析此语句") => new($"Mermaid 第 {Line} 行。{reason}。");
    }

    public static MermaidScene Parse(string source, CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(source) || source.Length > 20000) throw new FormatException("Mermaid 源码为空或超过 20000 字符。");
        var lines = ReadStatements(source, token, out var title, out var settings);
        if (lines.Count == 0) throw new FormatException("缺少 Mermaid 图表类型。");
        var header = lines[0];
        lines.RemoveAt(0);
        string kind = Regex.Match(header.Text, @"^[a-zA-Z][\w-]*").Value.ToLowerInvariant();
        string options = header.Text[kind.Length..].Trim();
        var scene = new MermaidScene { Name = title, Settings = settings };
        for (int i = lines.Count - 1; i >= 0; i--)
        {
            var line = lines[i];
            if (Starts(line.Text, "accTitle:")) { scene.Name ??= Label(line.Text[9..]); lines.RemoveAt(i); }
            else if (Starts(line.Text, "accDescr:")) { scene.Description = Label(line.Text[9..]); lines.RemoveAt(i); }
            else if (Starts(line.Text, "accDescr {"))
            {
                int end = lines.FindIndex(i + 1, item => item.Text == "}");
                if (end < 0) throw line.Error("可访问性说明缺少结束符号");
                scene.Description = string.Join(" ", lines.Skip(i + 1).Take(end - i - 1).Select(item => item.Text));
                lines.RemoveRange(i, end - i + 1);
            }
        }
        token.ThrowIfCancellationRequested();
        return kind switch
        {
            "flowchart" or "graph" or "flowchart-elk" => Flow(scene, lines, options),
            "agentflow" => Flow(scene, AgentFlowStatements(lines), options),
            "swimlane" or "swimlane-beta" => Flow(scene, lines, options.Length == 0 ? "LR" : options, swimlane: true),
            "usecase" or "usecase-beta" => UseCase(scene, lines),
            "eventmodeling" => EventModeling(scene, lines),
            "cynefin" or "cynefin-beta" => Cynefin(scene, lines),
            "wardley" or "wardley-beta" => Wardley(scene, lines),
            "statediagram" or "statediagram-v2" => State(scene, lines),
            "classdiagram" or "classdiagram-v2" => Classes(scene, lines),
            "erdiagram" => Entities(scene, lines),
            "mindmap" => MindMap(scene, lines),
            "sequencediagram" => Sequence(scene, lines),
            "zenuml" => Sequence(scene, ZenStatements(lines)),
            "pie" => Pie(scene, lines, options),
            "timeline" => Timeline(scene, lines),
            "journey" => Journey(scene, lines),
            "gantt" => Gantt(scene, lines),
            "xychart" or "xychart-beta" => XYChart(scene, lines, options),
            "quadrantchart" => Quadrant(scene, lines),
            "gitgraph" => Git(scene, lines, options.TrimEnd(':').Trim()),
            "requirementdiagram" => Requirements(scene, lines),
            "block" or "block-beta" => Blocks(scene, lines),
            "packet" or "packet-beta" => Packet(scene, lines),
            "kanban" => Kanban(scene, lines),
            "sankey" or "sankey-beta" => Sankey(scene, lines),
            "architecture" or "architecture-beta" => Architecture(scene, lines),
            "radar" or "radar-beta" => Radar(scene, lines),
            "treemap" or "treemap-beta" => Treemap(scene, lines),
            "venn" or "venn-beta" => Venn(scene, lines),
            "ishikawa" or "ishikawa-beta" => Ishikawa(scene, lines),
            "treeview" or "treeview-beta" => TreeView(scene, lines),
            "railroad" or "railroad-beta" or "railroad-ebnf-beta" or "railroad-abnf-beta" or "railroad-peg-beta" => Railroad(scene, lines, kind),
            "info" => Info(scene),
            "c4context" or "c4container" or "c4component" or "c4dynamic" or "c4deployment" => C4(scene, lines),
            _ => throw header.Error($"原生预览尚不支持 {header.Text} 图表类型"),
        };
    }

    private static List<Statement> ReadStatements(string source, CancellationToken token, out string title, out DiagramSettings settings)
    {
        title = null;
        settings = new();
        var result = new List<Statement>();
        bool frontmatter = false, directive = false, first = true;
        var frontmatterKeys = new Stack<(int Indent, string Key)>();
        var directives = new System.Text.StringBuilder();
        var multiline = new System.Text.StringBuilder();
        int index = 0, start = 0, indent = 0;
        int attributesDepth = 0;
        bool quoted = false;
        foreach (string raw in source.ReplaceLineEndings("\n").Split('\n'))
        {
            token.ThrowIfCancellationRequested();
            index++;
            string text = raw.Trim().TrimStart('\uFEFF');
            if (multiline.Length == 0)
            {
                if (text.Length == 0) continue;
                if (first && text == "---") { first = false; frontmatter = true; continue; }
                first = false;
                if (frontmatter)
                {
                    if (text == "---") { frontmatter = false; continue; }
                    int depth = Indent(raw);
                    var property = Match(text, @"^([\w-]+)\s*:\s*(.*)$");
                    if (!property.Success) continue;
                    string key = property.Groups[1].Value, value = property.Groups[2].Value;
                    while (frontmatterKeys.TryPeek(out var parent) && parent.Indent >= depth) frontmatterKeys.Pop();
                    if (value.Length == 0) frontmatterKeys.Push((depth, key));
                    else if (depth == 0 && key == "title") title = Label(value);
                    else if (depth == 0 && key == "displayMode") settings.Set(key, value);
                    else if (frontmatterKeys.Count > 0 && frontmatterKeys.Last().Key == "config")
                        settings.Set(string.Join(".", frontmatterKeys.Reverse().Skip(1).Select(item => item.Key).Append(key)), value);
                    continue;
                }
                if (text.StartsWith("%%{", StringComparison.Ordinal)) directive = true;
                if (directive)
                {
                    directives.AppendLine(text);
                    if (text.Contains("}%%", StringComparison.Ordinal))
                    {
                        directive = false;
                        settings.ApplyDirective(directives.ToString());
                        directives.Clear();
                    }
                    continue;
                }
                if (text.StartsWith("%%", StringComparison.Ordinal)) continue;
                indent = Indent(raw);
                start = index;
            }
            else multiline.Append('\n');
            multiline.Append(text);
            for (int i = 0; i < text.Length; i++)
            {
                if (quoted && text[i] == '\\') { i++; continue; }
                char ch = text[i];
                if (ch == '"') { quoted = !quoted; continue; }
                if (quoted) continue;
                if (ch == '{' && (attributesDepth > 0 || i > 0 && text[i - 1] == '@')) attributesDepth++;
                else if (ch == '}' && attributesDepth > 0) attributesDepth--;
            }
            if (quoted || attributesDepth > 0) continue;
            foreach (var piece in Split(multiline.ToString(), ';'))
                if (piece.Trim() is { Length: > 0 } content) result.Add(new(start, content, indent));
            multiline.Clear();
            if (result.Count > 1000) throw new FormatException("图表语句数量超过 1000。");
        }
        if (frontmatter || directive) throw new FormatException("Mermaid 前置设置没有结束。");
        if (multiline.Length > 0) throw new Statement(start, "", indent).Error(quoted ? "字符串缺少结束引号" : "属性缺少结束符");
        return result;

        static int Indent(string line)
        {
            int count = 0;
            foreach (char ch in line)
            {
                if (ch == ' ') count++;
                else if (ch == '\t') count += 4;
                else break;
            }
            return count;
        }
    }

    private static List<string> Split(string text, char separator)
    {
        var values = new List<string>();
        bool quoted = false, escaped = false;
        int depth = 0, start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (quoted && escaped) { escaped = false; continue; }
            if (quoted && ch == '\\') { escaped = true; continue; }
            if (ch == '"') { quoted = !quoted; continue; }
            if (quoted) continue;
            if (ch is '[' or '(' or '{') depth++;
            else if (ch is ']' or ')' or '}') depth = Math.Max(0, depth - 1);
            else if (ch == separator && depth == 0)
            {
                values.Add(text[start..i]); start = i + 1;
            }
        }
        values.Add(text[start..]);
        return values;
    }

    private static bool Starts(string text, string prefix) => text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    private static Match Match(string text, string pattern)
    {
        try { return Regex.Match(text, pattern, RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Singleline, MatchBudget); }
        catch (RegexMatchTimeoutException) { throw new FormatException("Mermaid 语句过长或结构过于复杂。"); }
    }

    private static string Label(string value)
    {
        string text = value.Trim().Trim('"').Replace("\\\"", "\"", StringComparison.Ordinal);
        text = System.Net.WebUtility.HtmlDecode(HtmlBreak.Replace(text, "\n"));
        text = Regex.Replace(text, @"#(\d{1,7}|[a-zA-Z]{2,24});", static match =>
        {
            string encoded = "&" + (char.IsAsciiDigit(match.Groups[1].Value[0]) ? "#" : "") + match.Groups[1].Value + ";";
            string decoded = System.Net.WebUtility.HtmlDecode(encoded);
            return decoded == encoded ? match.Value : decoded;
        });
        return DiagramText.Markdown(text);
    }

    private static bool Title(MermaidScene scene, string value)
    {
        var match = Match(value, @"^title\s*[: ]\s*(.+)$");
        if (!match.Success) return false;
        scene.Name = Label(match.Groups[1].Value);
        return true;
    }

    private static float Number(string value, Statement row)
    {
        if (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float number)
            || !float.IsFinite(number) || Math.Abs(number) > 1_000_000_000) throw row.Error("数值无效或超出范围");
        return number;
    }
}
