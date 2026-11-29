using System.Numerics;
using Windows.Foundation;

namespace InkCanvas.Modules.AiAssistant.Mermaid;

internal static partial class MermaidParser
{
    private sealed record Actor(string Id, string Name, string Type);
    private sealed record SequenceItem(string Kind, string From, string To, string Text, string Arrow = "", int Depth = 0,
        bool FromCenter = false, bool ToCenter = false, string Created = null, string Destroyed = null);
    private sealed record SequenceFrame(string Name, string Text, float Y, float End, int Depth);

    private static MermaidScene Sequence(MermaidScene scene, List<Statement> rows)
    {
        var actors = new Dictionary<string, Actor>(StringComparer.Ordinal);
        var items = new List<SequenceItem>();
        var frames = new Stack<string>();
        var boxes = new Stack<(int Start, string Label, Mark? Fill)>();
        var actorBoxes = new List<(int Start, int End, string Label, Mark? Fill)>();
        string create = null, destroy = null;
        var removed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            string text = row.Text;
            if (Title(scene, text)) continue;
            var actor = Match(text, @"^(?:(create)\s+)?(participant|actor)\s+(" + Id + @")(?:\s*@\{(.*?)\})?(?:\s+as\s+(.+))?$");
            if (actor.Success)
            {
                string id = actor.Groups[3].Value;
                bool creating = actor.Groups[1].Success;
                if (creating && (actors.ContainsKey(id) || create is not null)) throw row.Error("待创建参与者重复");
                var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var field in Attributes(actor.Groups[4].Value)) fields[field.Key] = field.Value;
                string name = actor.Groups[5].Success ? Label(actor.Groups[5].Value) : fields.GetValueOrDefault("alias", id);
                string type = fields.GetValueOrDefault("type", actor.Groups[2].Value).ToLowerInvariant();
                AddActor(id);
                actors[id] = new(id, name, type);
                if (creating) create = id;
                continue;
            }
            if (Starts(text, "autonumber"))
            {
                items.Add(new("number", "", "", text[10..].Trim()));
                continue;
            }
            if (text == "end")
            {
                if (!frames.TryPop(out var name)) throw row.Error("缺少与 end 对应的分组");
                if (name == "box")
                {
                    var box = boxes.Pop();
                    if (actors.Count > box.Start) actorBoxes.Add((box.Start, actors.Count - 1, box.Label, box.Fill));
                }
                else items.Add(new("end", "", "", "", Depth: frames.Count));
                continue;
            }
            var frame = Match(text, @"^(loop|alt|opt|par|critical|break|rect|box)\b\s*(.*)$");
            if (frame.Success)
            {
                string kind = frame.Groups[1].Value.ToLowerInvariant(), label = Label(frame.Groups[2].Value);
                var (caption, fill) = SequenceColor(label);
                if (kind == "box") boxes.Push((actors.Count, caption, fill));
                else items.Add(new("frame", kind, "", label, Depth: frames.Count));
                frames.Push(kind);
                continue;
            }
            var split = Match(text, @"^(else|and|option)\b\s*(.*)$");
            if (split.Success)
            {
                if (frames.Count == 0) throw row.Error("分支缺少对应的分组");
                items.Add(new("split", split.Groups[1].Value, "", Label(split.Groups[2].Value), Depth: frames.Count - 1));
                continue;
            }
            var active = Match(text, @"^(activate|deactivate|destroy)\s+(" + Id + ")$");
            if (active.Success)
            {
                string id = active.Groups[2].Value; AddActor(id);
                string action = active.Groups[1].Value.ToLowerInvariant();
                if (action == "destroy")
                {
                    if (destroy is not null || removed.Contains(id)) throw row.Error("待销毁参与者重复");
                    destroy = id;
                }
                else items.Add(new(action, id, "", ""));
                continue;
            }
            var note = Match(text, @"^note\s+(right of|left of|over)\s+(" + Id + @")(?:\s*,\s*(" + Id + @"))?\s*:\s*(.+)$");
            if (note.Success)
            {
                string from = note.Groups[2].Value, to = note.Groups[3].Value;
                AddActor(from); if (to.Length > 0) AddActor(to);
                items.Add(new("note", from, to, Label(note.Groups[4].Value), note.Groups[1].Value.ToLowerInvariant())); continue;
            }
            var message = Match(text, @"^(?<from>" + Id + @")\s*(?<fromCenter>\(\))?\s*(?<arrow><<-{1,2}>>|-{1,2}(?:>>?|x|\)|\|[\\/]|\\\\|//)|(?:/\||\\\\|//)-{1,2})(?<toCenter>\(\))?(?<active>[+-]?)\s*(?<to>" + Id + @")\s*:\s*(?<text>.*)$");
            if (message.Success)
            {
                string from = message.Groups["from"].Value, to = message.Groups["to"].Value;
                if (removed.Contains(from) || removed.Contains(to)) throw row.Error("消息引用了已销毁的参与者");
                if (create is not null && create != to) throw row.Error("创建声明后的消息须发给新参与者");
                if (destroy is not null && destroy != from && destroy != to) throw row.Error("销毁声明后的消息须涉及被销毁的参与者");
                AddActor(from); AddActor(to);
                items.Add(new("message", from, to, Label(message.Groups["text"].Value), message.Groups["arrow"].Value,
                    FromCenter: message.Groups["fromCenter"].Success, ToCenter: message.Groups["toCenter"].Success, Created: create, Destroyed: destroy));
                if (message.Groups["active"].Value == "+") items.Add(new("activate", to, "", ""));
                if (message.Groups["active"].Value == "-") items.Add(new("deactivate", from, "", ""));
                if (destroy is not null) removed.Add(destroy);
                create = destroy = null;
                continue;
            }
            if (Starts(text, "link ") || Starts(text, "links ") || Starts(text, "properties ") || Starts(text, "details ")) continue;
            throw row.Error("无法识别时序图语句");
        }
        if (frames.Count != 0) throw new FormatException("时序图分组缺少 end。");
        if (create is not null || destroy is not null) throw new FormatException("时序图的创建或销毁声明缺少对应消息。");
        if (actors.Count == 0) throw new FormatException("时序图没有参与者。");

        var people = actors.Values.ToArray();
        var indices = people.Select((person, index) => (person.Id, index)).ToDictionary(pair => pair.Id, pair => pair.index, StringComparer.Ordinal);
        var gaps = new float[Math.Max(0, people.Length - 1)];
        float actorWidth = scene.Settings.Spacing("sequence.width", 120, 58);
        float actorHeight = scene.Settings.Spacing("sequence.height", 42, 34);
        float actorMargin = scene.Settings.Spacing("sequence.actorMargin", 16, 8);
        float messageMargin = scene.Settings.Spacing("sequence.messageMargin", 20, 6, 80);
        bool mirror = scene.Settings.Flag("sequence.mirrorActors", true);
        bool alignLeft = scene.Settings.Get("sequence.messageAlign") == "left";
        Array.Fill(gaps, actorWidth + actorMargin);
        foreach (var item in items.Where(item => item.Kind == "message" && item.From != item.To))
        {
            int a = indices[item.From], b = indices[item.To];
            float space = Math.Min(310, DiagramText.Width(item.Text, 13) + 32) / Math.Abs(a - b);
            for (int i = Math.Min(a, b); i < Math.Max(a, b); i++) gaps[i] = Math.Max(gaps[i], space);
        }
        var centers = new float[people.Length];
        centers[0] = Math.Max(174, actorWidth / 2 + 25);
        for (int i = 1; i < centers.Length; i++) centers[i] = centers[i - 1] + gaps[i - 1];
        float width = centers[^1] + Math.Max(184, actorWidth / 2 + 25);
        float top = scene.Header + (actorBoxes.Count == 0 ? 3 : 32);
        float y = top + Math.Max(64, actorHeight + 20);
        var messages = new List<(SequenceItem Item, float Y, float Height, string Text)>();
        var activeFrames = new Stack<(SequenceItem Item, float Y)>();
        var frameBounds = new List<SequenceFrame>();
        foreach (var item in items)
        {
            if (item.Kind == "frame") { activeFrames.Push((item, y)); y += 29; continue; }
            if (item.Kind == "end")
            {
                var parent = activeFrames.Pop(); y += 15;
                frameBounds.Add(new(parent.Item.From, parent.Item.Text, parent.Y, y, parent.Item.Depth)); continue;
            }
            string label = item.Text;
            float height = 0;
            if (item.Kind is "message" or "note" or "split")
            {
                float room = item.Kind switch
                {
                    "split" => width - 90,
                    "note" when item.To.Length > 0 => Math.Abs(centers[indices[item.From]] - centers[indices[item.To]]) + 76,
                    "message" when item.From != item.To => Math.Abs(centers[indices[item.From]] - centers[indices[item.To]]) - 18,
                    _ => 132,
                };
                label = DiagramText.Wrap(label, room, 13);
                height = DiagramText.Height(label, 13) + messageMargin + (item.Kind == "message" && item.From == item.To ? 19 : 0);
                if (item.Created is not null) height += actorHeight;
            }
            messages.Add((item, y, height, label)); y += height;
        }
        foreach (var box in actorBoxes)
        {
            float left = centers[box.Start] - actorWidth / 2 - 5, right = centers[box.End] + actorWidth / 2 + 5;
            scene.Box(new(left, scene.Header, right - left, y - scene.Header + (mirror ? actorHeight + 24 : 18)),
                Shape.Round, box.Fill ?? Mark.Tint(box.Start % 8), Mark.Grid);
            scene.Text(new(left, scene.Header + 3, right - left, 22), box.Label, 12, Mark.Muted, bold: true);
        }
        foreach (var frame in frameBounds.OrderBy(frame => frame.Depth))
        {
            float x = 14 + Math.Min(12, frame.Depth) * 6;
            var (caption, fill) = SequenceColor(frame.Text);
            scene.Box(new(x, frame.Y, width - 2 * x, frame.End - frame.Y), Shape.Box, frame.Name == "rect" ? fill ?? Mark.Tint(1) : Mark.Surface, Mark.Outline);
            if (frame.Name != "rect" || caption.Length > 0)
                scene.Text(new(x + 8, frame.Y + 2, width - 2 * x - 16, 22), frame.Name + (caption.Length > 0 ? "   " + caption : ""), 12, bold: true, left: true);
        }
        var born = new Dictionary<string, float>(StringComparer.Ordinal);
        var endedAt = new Dictionary<string, float>(StringComparer.Ordinal);
        foreach (var (item, at, _, label) in messages)
        {
            if (item.Created is not null) born[item.Created] = MessageY(item, at, label);
            if (item.Destroyed is not null) endedAt[item.Destroyed] = MessageY(item, at, label);
        }
        for (int i = 0; i < centers.Length; i++)
        {
            float x = centers[i];
            var person = people[i];
            var type = ActorShape(person.Type);
            float headerY = born.TryGetValue(person.Id, out float at) ? at - actorHeight / 2 : top;
            float lifelineStart = headerY + actorHeight;
            float lifelineEnd = endedAt.GetValueOrDefault(person.Id, y + 16);
            if (lifelineEnd > lifelineStart) scene.Line(x, lifelineStart, x, lifelineEnd, Mark.Outline, LineStyle.Dashed);
            SequenceActor(scene, x, headerY, person.Name, i, type, actorWidth, actorHeight);
            if (mirror && !endedAt.ContainsKey(person.Id)) SequenceActor(scene, x, y + 16, person.Name, i, type, actorWidth, actorHeight);
        }
        var activations = new Dictionary<string, Stack<float>>();
        var activeBoxes = new List<(Rect Area, int Level)>();
        var signals = new MermaidScene();
        bool numbered = scene.Settings.Flag("sequence.showSequenceNumbers", false);
        float number = 1, step = 1;
        float lastSignal = top + actorHeight;
        foreach (var (item, at, height, label) in messages)
        {
            if (item.Kind == "number")
            {
                if (item.Text.Equals("off", StringComparison.OrdinalIgnoreCase)) { numbered = false; continue; }
                numbered = true;
                if (item.Text.Equals("on", StringComparison.OrdinalIgnoreCase)) continue;
                string[] parts = item.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                number = parts.Length > 0 && float.TryParse(parts[0], System.Globalization.CultureInfo.InvariantCulture, out float initial)
                    && float.IsFinite(initial) ? initial : 1;
                step = parts.Length > 1 && float.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out float increment) && float.IsFinite(increment) ? increment : 1;
                continue;
            }
            if (item.Kind == "activate")
            {
                if (!activations.TryGetValue(item.From, out var stack)) activations[item.From] = stack = new();
                stack.Push(lastSignal); continue;
            }
            if (item.Kind == "deactivate")
            {
                if (activations.TryGetValue(item.From, out var stack) && stack.TryPop(out float start)) Activation(item.From, start, lastSignal, stack.Count);
                continue;
            }
            if (item.Kind == "split")
            {
                float x = 14 + Math.Min(12, item.Depth) * 6;
                scene.Line(x, at, width - x, at, Mark.Outline, LineStyle.Dashed);
                scene.Text(new(x + 8, at + 3, width - 2 * x - 16, height - 6), item.From + "   " + label, 12, Mark.Muted, left: true);
                continue;
            }
            int from = indices[item.From];
            float a = centers[from], b = item.To.Length == 0 ? a : centers[indices[item.To]];
            if (item.Kind == "note")
            {
                float left = item.Arrow == "left of" ? a - 150 : item.Arrow == "right of" ? a + 11 : Math.Min(a, b) - 70;
                float noteWidth = item.To.Length == 0 ? 138 : Math.Abs(a - b) + 140;
                scene.Box(new(left, at + 2, noteWidth, height - 4), Shape.Note, Mark.Tint(3));
                scene.Text(new(left + 7, at + 2, noteWidth - 14, height - 4), label, 13); continue;
            }
            float lineY = MessageY(item, at, label);
            lastSignal = lineY;
            var (startTip, tip) = SequenceTips(item.Arrow);
            var style = item.Arrow.Contains("--", StringComparison.Ordinal) ? LineStyle.Dashed : LineStyle.Solid;
            if (item.From == item.To)
            {
                signals.Text(new(a + 7, at, 143, DiagramText.Height(label, 13)), label, 13, left: alignLeft);
                var route = new Vector2[] { new(Endpoint(item.From, a, 1, item.FromCenter), lineY), new(a + 56, lineY),
                    new(a + 56, lineY + 18), new(Endpoint(item.To, a, 1, item.ToCenter), lineY + 18) };
                signals.Path(scene.Settings.Flag("sequence.rightAngles", false) ? route : EdgeCurve(route, "basis", true),
                    start: startTip, end: tip, style: style);
                lastSignal = lineY + 18;
            }
            else
            {
                signals.Text(new(Math.Min(a, b) + 6, at, Math.Abs(a - b) - 12, DiagramText.Height(label, 13)), label, 13, left: alignLeft);
                int direction = Math.Sign(b - a);
                a = Endpoint(item.From, a, direction, item.FromCenter);
                b = item.Created == item.To ? b - direction * actorWidth / 2 : Endpoint(item.To, b, -direction, item.ToCenter);
                signals.Path([new(a, lineY), new(b, lineY)], start: startTip, end: tip, style: style);
            }
            if (item.Destroyed is { } destroyed)
            {
                float x = centers[indices[destroyed]];
                signals.Line(x - 7, lineY - 7, x + 7, lineY + 7, Mark.Accent(4));
                signals.Line(x - 7, lineY + 7, x + 7, lineY - 7, Mark.Accent(4));
            }
            if (numbered)
            {
                signals.Box(new(a - 11, lineY - 9, 22, 18), Shape.Pill, Mark.Surface, Mark.Outline);
                signals.Text(new(a - 11, lineY - 9, 22, 18), number.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture), 10);
                number += step;
            }
        }
        foreach (var (id, stack) in activations)
            while (stack.TryPop(out float start)) Activation(id, start, endedAt.GetValueOrDefault(id, y + 6), stack.Count);
        foreach (var (area, _) in activeBoxes.OrderBy(item => item.Level)) scene.Box(area, Shape.Box, Mark.Tint(1), Mark.Outline);
        scene.Append(signals);
        scene.Description ??= string.Join("、", people.Select(person => person.Name));
        return scene.Finish(width, y + (mirror ? actorHeight + 32 : 33));

        void AddActor(string id)
        {
            if (actors.Count >= 72 && !actors.ContainsKey(id)) throw new FormatException("时序图参与者超过 72。");
            actors.TryAdd(id, new(id, id, "participant"));
        }
        void Activation(string id, float start, float end, int level)
        {
            if (born.TryGetValue(id, out float birth)) start = Math.Max(start, birth + actorHeight / 2);
            if (endedAt.TryGetValue(id, out float death)) end = Math.Min(end, death);
            if (end > start) activeBoxes.Add((new(centers[indices[id]] + level * 3 - 4, start, 8, end - start), level));
        }
        float Endpoint(string id, float at, int direction, bool center) => !center && activations.TryGetValue(id, out var stack) && stack.Count > 0
            ? at + 3 * (stack.Count - 1) + direction * 4 : at;
        float MessageY(SequenceItem item, float at, string label) => at + DiagramText.Height(label, 13) + 5 + (item.Created is null ? 0 : actorHeight / 2);
    }

    private static void SequenceActor(MermaidScene scene, float x, float top, string name, int index, Shape shape, float width, float height)
    {
        var area = new Rect(x - width / 2, top, width, height);
        if (shape == Shape.Actor)
        {
            scene.Box(new(x - 23, top, 46, 25), Shape.Actor, Mark.Accent(index));
            scene.Text(new(area.X, top + 24, width, height - 24), name, 13, bold: true);
        }
        else
        {
            scene.Box(area, shape, Mark.Tint(index));
            scene.Text(new(area.X + 5, area.Y, area.Width - 10, area.Height), name, 13, bold: true);
        }
    }

    private static Shape ActorShape(string type) => type switch
    {
        "actor" => Shape.Actor, "database" => Shape.Cylinder, "queue" => Shape.Pill, "boundary" => Shape.Hexagon,
        "control" => Shape.Circle, "entity" => Shape.Ellipse, "collections" => Shape.Box, _ => Shape.Round,
    };

    private static (string Caption, Mark? Fill) SequenceColor(string text)
    {
        var color = Match(text, @"^(transparent|rgba?\([^)]+\)|#[\da-f]{3,8}|\w+)(?:\s+|$)");
        if (!color.Success) return (text, null);
        string value = color.Groups[1].Value;
        if (value.Equals("transparent", StringComparison.OrdinalIgnoreCase)) return (text[color.Length..], Mark.Surface with { Opacity = 0 });
        var parsed = StyleColor(value);
        return parsed is null ? (text, null) : (text[color.Length..], parsed.Value with { Opacity = Math.Min(parsed.Value.Opacity, (byte)58) });
    }

    private static (Tip Start, Tip End) SequenceTips(string arrow)
    {
        if (arrow[0] is '/' or '\\')
            return (arrow[0] == '\\' ? Tip.StickBottom : arrow[1] == '|' ? Tip.HalfTop : Tip.StickTop, Tip.None);
        return (arrow.StartsWith("<<", StringComparison.Ordinal) ? Tip.Arrow : Tip.None, arrow[^1] switch
        {
            'x' => Tip.Cross, ')' => Tip.Open, '>' when arrow.EndsWith(">>") => Tip.Arrow,
            '\\' => arrow[^2] == '|' ? Tip.HalfTop : Tip.StickTop,
            '/' => arrow[^2] == '|' ? Tip.HalfBottom : Tip.StickBottom, _ => Tip.None,
        });
    }

    private static List<Statement> ZenStatements(List<Statement> rows)
    {
        var result = new List<Statement>();
        var blocks = new Stack<(string Kind, string From, string To)>();
        foreach (var row in rows)
        {
            string text = row.Text;
            if (Starts(text, "//") || Starts(text, "autonumber") && text.Length > 10) continue;
            if (Starts(text, "title ") || text.Equals("autonumber", StringComparison.OrdinalIgnoreCase))
            { result.Add(row); continue; }
            if (text == "}")
            {
                if (!blocks.TryPop(out var ended)) throw row.Error("找不到对应的代码块");
                Emit(ended.Kind == "call" ? "deactivate " + ended.To : "end");
                continue;
            }
            var branch = Match(text, @"^\}\s*else(?:\s*if\s*\((.*?)\))?\s*\{$");
            if (branch.Success)
            {
                if (!blocks.TryPeek(out var prior) || prior.Kind != "alt") throw row.Error("else 缺少对应的 if");
                Emit("else " + branch.Groups[1].Value); continue;
            }
            var fragment = Match(text, @"^(if|while|for|foreach|loop|opt|par|try)\s*(.*?)\s*\{$");
            if (fragment.Success)
            {
                string kind = fragment.Groups[1].Value.ToLowerInvariant() switch { "if" => "alt", "try" => "critical", "opt" => "opt", "par" => "par", _ => "loop" };
                Emit(kind + " " + fragment.Groups[2].Value);
                blocks.Push((kind, "", "")); continue;
            }
            string caller = blocks.FirstOrDefault(block => block.Kind == "call").To ?? "Caller";
            var message = Match(text, @"^(" + Id + @")\s*->\s*(" + Id + @")\s*:\s*(.+)$");
            if (message.Success) { Emit(message.Groups[1].Value + "->>" + message.Groups[2].Value + ": " + message.Groups[3].Value); continue; }
            var reply = Match(text, @"^return\s+(.+)$");
            if (reply.Success)
            {
                var call = blocks.FirstOrDefault(block => block.Kind == "call");
                if (call.To is null) throw row.Error("return 缺少调用者");
                Emit(call.To + "-->>" + call.From + ": " + reply.Groups[1].Value); continue;
            }
            var invocation = Match(text, @"^(?:(?:" + Id + @")\s*=\s*)?(?:(" + Id + @")\s*->\s*)?([\p{L}\p{N}_-]+)\.([\p{L}\p{N}_-]+(?:\([^{}]*\))?)\s*(\{)?$");
            if (invocation.Success)
            {
                string from = invocation.Groups[1].Success ? invocation.Groups[1].Value : caller, to = invocation.Groups[2].Value;
                bool nested = invocation.Groups[4].Success;
                Emit(from + (nested ? "->>+" : "->>") + to + ": " + invocation.Groups[3].Value);
                if (nested) blocks.Push(("call", from, to));
                continue;
            }
            var actor = Match(text, "^(@\\w+\\s+)?(" + Id + ")(?:\\s+as\\s+(.+))?$");
            if (actor.Success) { Emit((Starts(actor.Groups[1].Value, "@Actor") ? "actor " : "participant ") + actor.Groups[2].Value + (actor.Groups[3].Success ? " as " + actor.Groups[3].Value : "")); continue; }
            throw row.Error("无法识别 ZenUML 语句");

            void Emit(string value) => result.Add(row with { Text = value.TrimEnd() });
        }
        if (blocks.Count != 0) throw new FormatException("ZenUML 代码块缺少结束符。");
        return result;
    }
}
