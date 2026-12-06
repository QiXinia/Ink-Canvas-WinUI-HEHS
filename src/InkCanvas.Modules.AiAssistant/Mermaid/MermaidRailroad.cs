using InkCanvas.Core.Localization;
using Windows.Foundation;

namespace InkCanvas.Modules.AiAssistant.Mermaid;

internal static partial class MermaidParser
{
    private sealed record Rail(string Kind, string Text = "", Rail[] Children = null);
    private sealed record Track(float Width, float Height, float Mid, Action<float, float> Draw);

    private static MermaidScene Info(MermaidScene scene)
    {
        scene.Box(new(12, 16, 276, 78), Shape.Round, Mark.Surface, Mark.Outline);
        scene.Text(new(18, 22, 264, 66), "Ink Canvas · Mermaid", 17, bold: true);
        return scene.Finish(300, 110);
    }

    private static MermaidScene Railroad(MermaidScene scene, List<Statement> rows, string kind)
    {
        bool explicitSyntax = kind is "railroad" or "railroad-beta";
        var tracks = new List<(string Name, Track Track)>();
        var pending = new System.Text.StringBuilder();
        string rule = null;
        Statement origin = null;
        int balance = 0;
        foreach (var row in rows)
        {
            if (rule is null && Title(scene, row.Text)) continue;
            string text = row.Text;
            if (Starts(text, "#") || Starts(text, "//") || Starts(text, "/*") || Starts(text, "(*")) continue;
            var assignment = Match(text, @"^(" + Id + @")\s*(?:::=|<-|=/|=)\s*(.*)$");
            if (assignment.Success && balance == 0)
            {
                Flush();
                rule = assignment.Groups[1].Value;
                text = assignment.Groups[2].Value;
                origin = row;
            }
            if (rule is null) throw row.Error("语法图需要规则名称和定义");
            if (pending.Length > 0) pending.Append(' ');
            pending.Append(text);
            balance += MatchBalance(text);
            if (balance < 0) throw row.Error("规则括号不匹配");
        }
        Flush();
        if (tracks.Count is 0 or > 160) throw new FormatException("语法图需要 1 至 160 条规则。");
        float y = scene.Header + 8, right = 0;
        foreach (var (name, track) in tracks)
        {
            scene.Text(new(14, y, Math.Max(140, track.Width + 28), 24), name, 14, bold: true, left: true);
            y += 27;
            float baseline = y + track.Mid;
            scene.Box(new(12, baseline - 4, 8, 8), Shape.Circle, Mark.Muted, Mark.Muted);
            scene.Line(20, baseline, 38, baseline, Mark.Muted);
            track.Draw(38, y);
            scene.Line(38 + track.Width, baseline, 59 + track.Width, baseline, Mark.Muted, end: Tip.Arrow);
            y += track.Height + 23;
            right = Math.Max(right, track.Width + 74);
        }
        return scene.Finish(right, y);

        void Flush()
        {
            if (rule is null) return;
            if (balance != 0) throw origin.Error("规则括号不匹配");
            var parser = new RailroadExpression(pending.ToString(), origin, kind);
            var expression = parser.Read(explicitSyntax);
            tracks.Add((rule, MeasureTrack(scene, expression)));
            pending.Clear();
        }
    }

    private static int MatchBalance(string text)
    {
        char quote = '\0';
        int balance = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (quote != '\0' && ch == '\\') { i++; continue; }
            if (quote != '\0') { if (ch == quote) quote = '\0'; continue; }
            if (ch is '"' or '\'') quote = ch;
            else if (ch is '(' or '[' or '{') balance++;
            else if (ch is ')' or ']' or '}') balance--;
        }
        return balance;
    }

    private sealed class RailroadExpression(string source, Statement row, string kind)
    {
        private int _index;
        private int _count;

        public Rail Read(bool explicitSyntax)
        {
            var rail = explicitSyntax ? ReadCall(0) : ReadChoice('\0', 0);
            if (Peek() != '\0') throw row.Error("规则定义包含多余字符");
            return rail;
        }

        private Rail ReadCall(int level)
        {
            Limit(level);
            string name = Word().ToLowerInvariant();
            Require('(');
            if (name is "terminal" or "nonterminal" or "special")
            {
                string text = Quoted();
                Require(')');
                return new(name, text);
            }
            if (name is not ("sequence" or "choice" or "optional" or "zeroormore" or "oneormore"))
                throw row.Error("未知的语法图构造 " + name);
            var children = new List<Rail> { ReadCall(level + 1) };
            while (Take(',')) children.Add(ReadCall(level + 1));
            Require(')');
            if (name is "optional" or "zeroormore" or "oneormore" && children.Count != 1) throw row.Error("单元构造需要一个子项");
            return new(name, Children: children.ToArray());
        }

        private Rail ReadChoice(char end, int level)
        {
            Limit(level);
            var choices = new List<Rail> { ReadSequence(end, level) };
            while (Take(kind == "railroad-abnf-beta" || kind == "railroad-peg-beta" ? '/' : '|'))
                choices.Add(ReadSequence(end, level));
            return Combine("choice", choices);
        }

        private Rail ReadSequence(char end, int level)
        {
            var children = new List<Rail>();
            while (Peek() is var ch && ch != '\0' && ch != end && ch is not ('|' or ')' or ']' or '}')
                && (ch != '/' || kind == "railroad-ebnf-beta"))
            {
                if (Take(',')) continue;
                if (children.Count > 0 && ch == '-')
                {
                    _index++;
                    var prior = children[^1];
                    children[^1] = new("exception", Children: [prior, ReadAtom(level)]);
                    continue;
                }
                children.Add(ReadAtom(level));
            }
            if (children.Count == 0) throw row.Error("规则定义缺少元素");
            return Combine("sequence", children);
        }

        private Rail ReadAtom(int level)
        {
            Limit(level);
            char token = Peek();
            if (token is '&' or '!')
            {
                _index++; return new(token == '&' ? "and" : "not", Children: [ReadAtom(level + 1)]);
            }
            if (kind == "railroad-abnf-beta")
            {
                var repetition = Match(source[_index..], @"^(\d*\*\d*|\d+)(?=[\p{L}(""%'\[])");
                if (repetition.Success)
                {
                    _index += repetition.Length;
                    return new("repeat", repetition.Value, [ReadAtom(level + 1)]);
                }
            }
            Rail rail;
            if (token is '(' or '[' or '{')
            {
                _index++;
                char close = token == '(' ? ')' : token == '[' ? ']' : '}';
                rail = ReadChoice(close, level + 1);
                Require(close);
                if (token != '(') rail = new(token == '[' ? "optional" : "zeroormore", Children: [rail]);
            }
            else if (token is '"' or '\'') rail = new("terminal", Quoted());
            else if (token == '?' && kind == "railroad-ebnf-beta")
            {
                int start = ++_index;
                int close = source.IndexOf('?', start);
                if (close < 0) throw row.Error("特殊序列缺少问号");
                rail = new("special", source[start..close].Trim()); _index = close + 1;
            }
            else if (token == '.') { _index++; rail = new("special", Loc.T("modules.ai.mermaid.anyCharacter")); }
            else if (token == '%')
            {
                int start = _index++;
                while (_index < source.Length && (char.IsAsciiLetterOrDigit(source[_index]) || source[_index] is '.' or '-')) _index++;
                rail = new("terminal", source[start.._index]);
            }
            else rail = new("nonterminal", Word());
            char after = Peek();
            if (kind != "railroad-abnf-beta" && after is ('?' or '*' or '+'))
            {
                _index++;
                return new(after == '?' ? "optional" : after == '*' ? "zeroormore" : "oneormore", Children: [rail]);
            }
            return rail;
        }

        private static Rail Combine(string name, List<Rail> items) => items.Count == 1 ? items[0] : new(name, Children: items.ToArray());
        private void Limit(int level)
        {
            if (level > 24 || ++_count > 800) throw row.Error("单条规则过深或元素过多");
        }
        private char Peek()
        {
            while (_index < source.Length && char.IsWhiteSpace(source[_index])) _index++;
            return _index == source.Length ? '\0' : source[_index];
        }
        private bool Take(char value)
        {
            if (Peek() != value) return false;
            _index++; return true;
        }
        private void Require(char value)
        {
            if (!Take(value)) throw row.Error($"规则中应有 {value}");
        }
        private string Word()
        {
            Peek();
            var word = Match(source[_index..], "^" + Id);
            if (!word.Success) throw row.Error("缺少规则标识");
            _index += word.Length; return word.Value;
        }
        private string Quoted()
        {
            char quote = Peek();
            if (quote is not ('"' or '\'')) throw row.Error("缺少带引号的文本");
            int start = ++_index;
            while (_index < source.Length)
            {
                char ch = source[_index++];
                if (ch == quote) return Label(source[start..(_index - 1)]);
                if (ch == '\\' && _index < source.Length) _index++;
            }
            throw row.Error("文本缺少结束引号");
        }
    }

    private static Track MeasureTrack(MermaidScene scene, Rail rail)
    {
        if (rail.Children is null)
        {
            float width = Math.Clamp(DiagramText.Width(rail.Text, 13) + 20, 38, 240);
            string text = DiagramText.Wrap(rail.Text, width - 14, 13);
            float height = DiagramText.Height(text, 13) + 12;
            return new(width, height, height / 2, (x, y) =>
            {
                var area = new Rect(x, y, width, height);
                scene.Box(area, rail.Kind == "terminal" ? Shape.Round : Shape.Box, Mark.Tint(rail.Kind == "special" ? 3 : 0));
                scene.Text(area, text, 13);
            });
        }
        var children = rail.Children.Select(child => MeasureTrack(scene, child)).ToArray();
        if (rail.Kind == "sequence")
        {
            const float gap = 18;
            float width = children.Sum(child => child.Width) + gap * (children.Length - 1);
            float mid = children.Max(child => child.Mid), height = mid + children.Max(child => child.Height - child.Mid);
            return new(width, height, mid, (x, y) =>
            {
                for (int i = 0; i < children.Length; i++)
                {
                    if (i > 0) scene.Line(x - gap, y + mid, x, y + mid, Mark.Muted);
                    var child = children[i];
                    child.Draw(x, y + mid - child.Mid); x += child.Width + gap;
                }
            });
        }
        if (rail.Kind is "choice" or "exception")
        {
            const float gutter = 21, gap = 12;
            float width = children.Max(child => child.Width) + 2 * gutter;
            float height = children.Sum(child => child.Height) + gap * (children.Length - 1), mid = children[0].Mid;
            return new(width, height, mid, (x, y) =>
            {
                float trackY = y;
                foreach (var child in children)
                {
                    float yy = trackY + child.Mid, baseY = y + mid;
                    var lineStyle = rail.Kind == "exception" && trackY != y ? LineStyle.Dashed : LineStyle.Solid;
                    scene.Path([new(x, baseY), new(x + 8, baseY), new(x + 8, yy), new(x + gutter, yy)], style: lineStyle);
                    scene.Path([new(x + gutter + child.Width, yy), new(x + width - 8, yy), new(x + width - 8, baseY), new(x + width, baseY)], style: lineStyle);
                    child.Draw(x + gutter, trackY); trackY += child.Height + gap;
                }
            });
        }
        var part = children[0];
        bool optional = rail.Kind is "optional" or "zeroormore";
        bool loop = rail.Kind is "zeroormore" or "oneormore";
        float upper = optional ? 25 : 0, lower = loop ? 29 : 0;
        float totalWidth = part.Width + 42, center = upper + part.Mid;
        return new(totalWidth, upper + part.Height + lower, center, (x, y) =>
        {
            float left = x + 21, right = left + part.Width, yy = y + center;
            scene.Line(x, yy, left, yy); scene.Line(right, yy, x + totalWidth, yy);
            if (optional) scene.Path([new(x + 7, yy), new(x + 7, y + 9), new(x + totalWidth - 7, y + 9), new(x + totalWidth - 7, yy)]);
            if (loop)
            {
                float bottom = y + upper + part.Height + 16;
                scene.Path([new(x + totalWidth - 10, yy), new(x + totalWidth - 10, bottom), new(x + 10, bottom), new(x + 10, yy)], end: Tip.Arrow);
            }
            part.Draw(left, y + upper);
            if (rail.Kind is "and" or "not" or "repeat")
                scene.Text(new(x, y + upper, 20, part.Height), rail.Kind == "and" ? "&" : rail.Kind == "not" ? "!" : rail.Text, 10, Mark.Muted);
        });
    }
}
