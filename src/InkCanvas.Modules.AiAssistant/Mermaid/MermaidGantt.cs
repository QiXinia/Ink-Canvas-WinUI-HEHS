using System.Globalization;
using System.Text.RegularExpressions;
using Windows.Foundation;

namespace InkCanvas.Modules.AiAssistant.Mermaid;

internal static partial class MermaidParser
{
    [Flags]
    private enum GanttTag { None = 0, Milestone = 1, Vertical = 2, Done = 4, Critical = 8, Active = 16 }

    private sealed record GanttTask(Statement Row, string Group, string Name, string Start, string End, GanttTag Tags)
    {
        public bool Is(GanttTag tag) => (Tags & tag) != 0;
    }

    private static MermaidScene Gantt(MermaidScene scene, List<Statement> rows)
    {
        var settings = scene.Settings;
        string group = "", dateFormat = "yyyy-MM-dd", axisFormat = GanttFormat(settings.Get("gantt.axisFormat") ?? "MM-dd");
        string interval = settings.Get("gantt.tickInterval"), todayMarker = settings.Get("gantt.todayMarker") ?? "";
        var weekdays = Enum.GetNames<DayOfWeek>();
        string weekend = "saturday", weekday = settings.Get("gantt.weekday") ?? "sunday";
        bool inclusive = false, topAxis = settings.Flag("gantt.topAxis", false);
        bool compact = (settings.Get("displayMode") ?? settings.Get("gantt.displayMode")) == "compact";
        var includes = new List<string>();
        var excludes = new List<string>();
        var tasks = new List<GanttTask>();
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        int generatedId = 0;
        foreach (var row in rows)
        {
            string text = row.Text;
            if (Title(scene, text) || Starts(text, "click ")) continue;
            if (text.Equals("inclusiveEndDates", StringComparison.OrdinalIgnoreCase)) { inclusive = true; continue; }
            if (text.Equals("topAxis", StringComparison.OrdinalIgnoreCase)) { topAxis = true; continue; }
            var command = Match(text, @"^(section|dateFormat|axisFormat|tickInterval|todayMarker|weekday|weekend|includes|excludes)\s+(.+)$");
            if (command.Success)
            {
                string value = command.Groups[2].Value.Trim();
                switch (command.Groups[1].Value.ToLowerInvariant())
                {
                    case "section": group = Label(value); break;
                    case "dateformat": dateFormat = GanttFormat(value); break;
                    case "axisformat": axisFormat = GanttFormat(value); break;
                    case "tickinterval": interval = value; break;
                    case "todaymarker": todayMarker = value; break;
                    case "weekday": weekday = value; break;
                    case "weekend": weekend = value; break;
                    case "includes": includes.AddRange(CalendarTokens(value)); break;
                    case "excludes": excludes.AddRange(CalendarTokens(value)); break;
                }
                continue;
            }
            int colon = text.IndexOf(':');
            if (colon < 1) throw row.Error("甘特图任务缺少日期");
            var fields = Split(text[(colon + 1)..], ',').Select(value => value.Trim()).ToArray();
            var tags = GanttTag.None;
            int first = 0;
            while (first < fields.Length)
            {
                var tag = fields[first].ToLowerInvariant() switch
                {
                    "milestone" => GanttTag.Milestone, "vert" => GanttTag.Vertical, "done" => GanttTag.Done,
                    "crit" => GanttTag.Critical, "active" => GanttTag.Active, _ => GanttTag.None,
                };
                if (tag == GanttTag.None) break;
                tags |= tag;
                first++;
            }
            int remaining = fields.Length - first;
            if (remaining is < 1 or > 3 || fields.Skip(first).Any(string.IsNullOrWhiteSpace)) throw row.Error("甘特图日期字段无效");
            string id = remaining == 3 ? fields[first] : $"task{++generatedId}";
            if (!ids.TryAdd(id, tasks.Count)) throw row.Error("甘特图任务标识重复");
            tasks.Add(new(row, group, Label(text[..colon]), remaining == 1 ? null : fields[^2], fields[^1], tags));
        }
        if (tasks.Count == 0) throw new FormatException("甘特图没有任务。");
        var skip = new bool[7];
        int weekendIndex = weekend.Equals("friday", StringComparison.OrdinalIgnoreCase) ? (int)DayOfWeek.Friday : (int)DayOfWeek.Saturday;
        foreach (var entry in excludes)
        {
            if (entry.Equals("weekends", StringComparison.OrdinalIgnoreCase)) skip[weekendIndex] = skip[(weekendIndex + 1) % 7] = true;
            int day = Array.FindIndex(weekdays, value => value.Equals(entry, StringComparison.OrdinalIgnoreCase));
            if (day >= 0) skip[day] = true;
        }
        var excludedDates = Dates(excludes);
        var includedDates = Dates(includes);
        var calendar = new GanttCalendar(skip, excludedDates, includedDates);
        var starts = new DateTime?[tasks.Count];
        var ends = new DateTime?[tasks.Count];
        var resolving = new HashSet<(int Index, bool End)>();
        for (int i = 0; i < tasks.Count; i++) { Resolve(i, false); Resolve(i, true); }

        DateTime begin = starts.Min().Value;
        DateTime finish = ends.Max().Value;
        double ticks = Math.Max(TimeSpan.TicksPerMillisecond, finish.Ticks - begin.Ticks);
        float left = compact ? 120 : Math.Clamp(tasks.Max(task => DiagramText.Width(task.Name, 12)) + 30, 126, 260);
        const float plot = 560;
        float width = left + plot + 49;
        float barHeight = settings.Spacing("gantt.barHeight", 16, 10, 46);
        float rowHeight = barHeight + settings.Spacing("gantt.barGap", 13, 4, 28);
        bool hasMarkers = tasks.Any(task => task.Is(GanttTag.Vertical));
        float top = scene.Header + (topAxis ? 24 : 0) + (hasMarkers ? 21 : 0);
        float y = top;
        var content = new MermaidScene();
        var markers = new List<(float X, string Name)>();
        var lanes = new List<float>();
        string previous = null;
        int color = -1;
        for (int i = 0; i < tasks.Count; i++)
        {
            var task = tasks[i];
            DateTime start = starts[i].Value, end = ends[i].Value;
            float x = X(start);
            if (task.Is(GanttTag.Vertical))
            {
                markers.Add((X(Midpoint(start, end)), task.Name));
                continue;
            }
            if (task.Group != previous)
            {
                previous = task.Group;
                color++;
                lanes.Clear();
                if (task.Group.Length > 0)
                {
                    content.Box(new(8, y, width - 16, 24), Shape.Box, Mark.Tint(color) with { Opacity = 115 }, Mark.Grid);
                    content.Text(new(15, y, left - 18, 24), task.Group, 12, bold: true, left: true);
                    y += 27;
                }
            }
            bool milestone = task.Is(GanttTag.Milestone);
            float span = Math.Max(3, X(end) - x);
            if (milestone) { x = X(Midpoint(start, end)) - 6; span = 13; }
            float labelSize = Math.Min(155, DiagramText.Width(task.Name, 12) + 6);
            float labelX = x + span + 4;
            if (labelX + labelSize > width - 4) labelX = Math.Max(left, x - labelSize - 4);
            float rowY = y;
            if (compact)
            {
                float occupiedLeft = Math.Min(x, labelX);
                int lane = lanes.FindIndex(endX => endX <= occupiedLeft);
                if (lane < 0) { lane = lanes.Count; lanes.Add(0); y += rowHeight; }
                rowY = y - (lanes.Count - lane) * rowHeight;
                lanes[lane] = Math.Max(x + span, labelX + labelSize) + 5;
            }
            else y += rowHeight;
            var mark = task.Is(GanttTag.Critical) ? Mark.Accent(4) : task.Is(GanttTag.Done) ? Mark.Accent(1)
                : task.Is(GanttTag.Active) ? Mark.Accent(0) : Mark.Tint(color);
            content.Text(compact ? new(labelX, rowY, labelSize, rowHeight) : new(14, rowY, left - 24, rowHeight), task.Name, 12, left: true);
            content.Box(new(x, rowY + (rowHeight - barHeight) / 2, span, barHeight), milestone ? Shape.Diamond : Shape.Round, mark,
                task.Is(GanttTag.Critical) ? Mark.Accent(4) : Mark.Outline);
        }

        y = Math.Max(y, top + rowHeight);
        int dayCount = (finish.Date - begin.Date).Days;
        if (dayCount <= 480)
        {
            for (int day = 0; day <= dayCount; day++)
            {
                DateTime date = begin.Date.AddDays(day);
                if (!calendar.IsExcluded(date)) continue;
                float x1 = Math.Max(left, X(date));
                float x2 = day == dayCount ? X(finish) : X(date.AddDays(1));
                if (x2 > x1) scene.Box(new(x1, top, x2 - x1, y - top), fill: Mark.Tint(4) with { Opacity = 90 }, stroke: Mark.Surface with { Opacity = 0 });
            }
        }
        foreach (var date in GanttTicks(begin, finish, interval, Array.FindIndex(weekdays, value => value.Equals(weekday, StringComparison.OrdinalIgnoreCase))))
        {
            float x = X(date);
            scene.Line(x, top, x, y, Mark.Grid);
            string caption = date.ToString(axisFormat, CultureInfo.InvariantCulture);
            if (topAxis) scene.Text(new(x - 45, scene.Header, 90, 20), caption, 11, Mark.Muted);
            scene.Text(new(x - 45, y + 2, 90, 20), caption, 11, Mark.Muted);
        }
        scene.Append(content);
        foreach (var (x, name) in markers)
        {
            scene.Line(x, top, x, y, Mark.Accent(2), LineStyle.Dashed);
            scene.Text(new(Math.Clamp(x - 70, 4, width - 144), top - 20, 140, 20), name, 11, Mark.Accent(2), bold: true);
        }
        if (!todayMarker.Equals("off", StringComparison.OrdinalIgnoreCase) && DateTime.Today >= begin && DateTime.Today <= finish)
        {
            var mark = ParseStyleColor(todayMarker, "stroke") ?? Mark.Accent(4);
            var opacity = Match(todayMarker, @"\bopacity\s*:\s*(\d*\.?\d+)");
            var stroke = Match(todayMarker, @"\bstroke-width\s*:\s*(\d*\.?\d+)");
            if (float.TryParse(opacity.Groups[1].Value, CultureInfo.InvariantCulture, out float alpha))
                mark = mark with { Opacity = (byte)(Math.Clamp(alpha, 0, 1) * mark.Opacity) };
            float x = X(DateTime.Today);
            scene.Path([new(x, top), new(x, y)], mark,
                strokeWidth: float.TryParse(stroke.Groups[1].Value, CultureInfo.InvariantCulture, out float lineWidth) ? Math.Clamp(lineWidth, .5f, 16f) : 2);
        }
        return scene.Finish(width, y + 28);

        static string[] CalendarTokens(string value) => value.Split([' ', '\t', ','], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        float X(DateTime date) => left + plot * (float)((date.Ticks - begin.Ticks) / ticks);
        bool ParseDate(string value, out DateTime date) => DateTime.TryParseExact(value, dateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
        IEnumerable<DateTime> Dates(List<string> entries)
        {
            foreach (string entry in entries)
                if (ParseDate(entry, out var date) || DateTime.TryParseExact(entry, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
                    yield return date.Date;
        }

        DateTime Resolve(int index, bool end)
        {
            var values = end ? ends : starts;
            if (values[index] is { } resolved) return resolved;
            var task = tasks[index];
            if (!resolving.Add((index, end))) throw task.Row.Error("甘特图任务有循环依赖");
            DateTime value;
            if (!end)
            {
                if (task.Start is null)
                {
                    if (index == 0) throw task.Row.Error("首个任务需要开始日期");
                    value = Resolve(index - 1, true);
                }
                else if (Starts(task.Start, "after ")) value = Dependencies(task.Start[6..], task.Row, true).Max();
                else if (!ParseDate(task.Start, out value)) throw task.Row.Error("开始日期与 dateFormat 不符");
            }
            else
            {
                DateTime start = Resolve(index, false);
                try
                {
                    if (Starts(task.End, "until ")) value = Dependencies(task.End[6..], task.Row, false).Min();
                    else if (ParseDate(task.End, out value)) { if (inclusive) value = value.AddDays(1); }
                    else value = calendar.Extend(start, GanttDuration(start, task.End, task.Row));
                }
                catch (ArgumentOutOfRangeException) { throw task.Row.Error("甘特图时长或工作日历超出日期范围"); }
                if (value < start) throw task.Row.Error("结束时间早于开始时间");
            }
            resolving.Remove((index, end));
            values[index] = value;
            return value;
        }

        IEnumerable<DateTime> Dependencies(string text, Statement row, bool end)
        {
            var references = text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            if (references.Length == 0) throw row.Error("缺少依赖任务标识");
            foreach (string reference in references)
                yield return ids.TryGetValue(reference, out int index) ? Resolve(index, end) : throw row.Error($"依赖任务 {reference} 未定义");
        }
    }

    private static DateTime Midpoint(DateTime start, DateTime end) => start.AddTicks((end.Ticks - start.Ticks) / 2);

    private static DateTime GanttDuration(DateTime start, string value, Statement row)
    {
        var token = Match(value, @"^(\d+(?:\.\d+)?)\s*(ms|s|m|h|d|w|y)$");
        if (!token.Success) throw row.Error("无法识别结束日期或时长");
        double length = Number(token.Groups[1].Value, row);
        if (token.Groups[2].Value == "M") return start.AddMonths((int)length);
        return token.Groups[2].Value.ToLowerInvariant() switch
        {
            "y" => start.AddMonths((int)(length * 12)),
            "w" => start.AddDays(length * 7),
            "h" => start.AddHours(length),
            "m" => start.AddMinutes(length),
            "s" => start.AddSeconds(length),
            "ms" => start.AddMilliseconds(length),
            _ => start.AddDays(length),
        };
    }

    private static string GanttFormat(string format) => Regex.Replace(format,
        @"YYYY|YY|DD?|A|%[aAbBdmYyHIMSpLxX%Z]", match => match.Value switch
        {
            "YYYY" or "%Y" => "yyyy", "YY" or "%y" => "yy", "DD" or "%d" => "dd", "D" => "d", "A" or "%p" => "tt",
            "%a" => "ddd", "%A" => "dddd", "%m" => "MM", "%b" => "MMM", "%B" => "MMMM", "%H" => "HH",
            "%I" => "hh", "%M" => "mm", "%S" => "ss", "%L" => "fff", "%x" => "MM/dd/yyyy", "%X" => "HH:mm:ss",
            "%Z" => "zzz", _ => "'%'",
        });

    private static IEnumerable<DateTime> GanttTicks(DateTime begin, DateTime finish, string interval, int weekday)
    {
        var token = Match(interval ?? "", @"^([1-9]\d*)(millisecond|second|minute|hour|day|week|month)$");
        if (!token.Success || !int.TryParse(token.Groups[1].Value, out int count))
        {
            for (int i = 0; i <= (finish == begin ? 0 : 5); i++) yield return begin.AddTicks((long)((finish.Ticks - begin.Ticks) * (i / 5d)));
            yield break;
        }
        string unit = token.Groups[2].Value.ToLowerInvariant();
        if (unit == "month")
        {
            int from = (begin.Year - 1) * 12 + begin.Month - 1;
            int to = (finish.Year - 1) * 12 + finish.Month - 1;
            long stride = count * Math.Max(1L, (long)Math.Ceiling((to - from) / (count * 7d)));
            for (long month = (from + stride - 1) / stride * stride; month <= to; month += stride)
            {
                var tick = new DateTime(1 + (int)month / 12, 1 + (int)month % 12, 1);
                if (tick >= begin) yield return tick;
            }
            yield break;
        }
        long unitTicks = unit switch
        {
            "week" => 7 * TimeSpan.TicksPerDay, "day" => TimeSpan.TicksPerDay, "hour" => TimeSpan.TicksPerHour,
            "minute" => TimeSpan.TicksPerMinute, "second" => TimeSpan.TicksPerSecond, _ => TimeSpan.TicksPerMillisecond,
        };
        long origin = unit == "week" ? ((Math.Max(0, weekday) + 6) % 7) * TimeSpan.TicksPerDay : 0;
        long spacing = Math.Min(count, DateTime.MaxValue.Ticks / unitTicks) * unitTicks;
        long step = spacing * Math.Max(1L, (long)Math.Ceiling((finish.Ticks - begin.Ticks) / (spacing * 7d)));
        for (long tick = origin + (begin.Ticks - origin + step - 1) / step * step; tick <= finish.Ticks; tick += step)
            if (tick >= begin.Ticks) yield return new DateTime(tick);
    }

    private sealed class GanttCalendar
    {
        private readonly bool[] _excludedWeekdays;
        private readonly int _excludedPerWeek;
        private readonly Dictionary<DateTime, bool> _exceptions = new();
        private readonly DateTime[] _exceptionDates;
        private readonly int[] _prefix;

        public GanttCalendar(bool[] excludedWeekdays, IEnumerable<DateTime> excludedDates, IEnumerable<DateTime> includedDates)
        {
            _excludedWeekdays = excludedWeekdays;
            _excludedPerWeek = excludedWeekdays.Count(value => value);
            foreach (var date in excludedDates) _exceptions[date] = true;
            foreach (var date in includedDates) _exceptions[date] = false;
            _exceptionDates = _exceptions.Keys.Where(date => _exceptions[date] != excludedWeekdays[(int)date.DayOfWeek]).Order().ToArray();
            _prefix = new int[_exceptionDates.Length + 1];
            for (int i = 0; i < _exceptionDates.Length; i++) _prefix[i + 1] = _prefix[i] + (_exceptions[_exceptionDates[i]] ? 1 : -1);
        }

        public bool IsExcluded(DateTime date) => _exceptions.GetValueOrDefault(date.Date, _excludedWeekdays[(int)date.DayOfWeek]);

        public DateTime Extend(DateTime start, DateTime end)
        {
            int days = (int)(end - start).TotalDays;
            if (days == 0 || (_excludedPerWeek == 0 && _exceptionDates.Length == 0)) return end;
            int low = days, high = (DateTime.MaxValue - start).Days;
            if (WorkingDays(high) < days) throw new ArgumentOutOfRangeException(nameof(end));
            while (low < high)
            {
                int middle = low + (high - low) / 2;
                if (WorkingDays(middle) < days) low = middle + 1;
                else high = middle;
            }
            return end.AddDays(low - days);

            int WorkingDays(int count)
            {
                int excluded = count / 7 * _excludedPerWeek;
                for (int offset = 1; offset <= count % 7; offset++)
                    if (_excludedWeekdays[((int)start.DayOfWeek + offset) % 7]) excluded++;
                return count - excluded - (_prefix[UpperBound(start.Date.AddDays(count))] - _prefix[UpperBound(start.Date)]);
            }
        }

        private int UpperBound(DateTime date)
        {
            int index = Array.BinarySearch(_exceptionDates, date);
            return index >= 0 ? index + 1 : ~index;
        }
    }
}
