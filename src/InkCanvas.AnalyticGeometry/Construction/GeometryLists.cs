namespace InkCanvas.AnalyticGeometry.Construction;

internal sealed partial class GeometryEvaluator
{
    private GeometryValue ListCommand(string command, string[] args)
    {
        var input = Evaluate(args[0]);
        if (command is "selectedelement" or "selectedindex")
        {
            if (args.Length != 1) throw new FormatException("请选择下拉列表。");
            if (input.ControlKind == "dropdown")
                return command == "selectedindex" ? GeometryValue.Scalar(input.ControlSelectionIndex + 1)
                    : input with { ControlKind = "", ControlTarget = "", ControlSelectionIndex = -1, Options = [] };
            var list = RequireList(input);
            if (list.Count == 0) throw new FormatException("列表没有可选元素。");
            return command == "selectedindex" ? GeometryValue.Scalar(1) : list[0];
        }
        if (command == "indexof" && args.Length is 2 or 3)
        {
            var source = Evaluate(args[1]);
            double from = args.Length == 3 ? N(args[2]) : 1;
            int length = source.Kind == GeometryKind.Text ? source.Display.Length : RequireList(source).Count;
            int start = ListIndex(from, 1, length + 1) - 1;
            if (source.Kind == GeometryKind.Text && input.Kind == GeometryKind.Text)
            {
                int index = source.Display.IndexOf(input.Display, start, StringComparison.Ordinal);
                if (index >= 0) return GeometryValue.Scalar(index + 1);
            }
            else if (source.Kind == GeometryKind.List)
            {
                for (int index = start; index < source.Items.Count; index++)
                {
                    Sample();
                    if (SameListValue(input, source.Items[index])) return GeometryValue.Scalar(index + 1);
                }
            }
            throw new FormatException("列表或文本中没有匹配项。");
        }
        if (command == "insert" && args.Length == 3)
        {
            var target = RequireList(Evaluate(args[1]));
            double position = N(args[2]);
            if (position < 0) position = target.Count + position + 2;
            int index = ListIndex(position, 1, target.Count + 1) - 1;
            return Collection(target.Take(index).Concat(input.Kind == GeometryKind.List ? input.Items : [input]).Concat(target.Skip(index)));
        }
        if (command is "first" or "last" or "take" or "reverse")
            return Slice(command, input, args);
        if (command == "append" && args.Length == 2)
        {
            var second = Evaluate(args[1]);
            if (input.Kind == GeometryKind.List) return Collection(input.Items.Append(second));
            return Collection(RequireList(second).Prepend(input));
        }
        var items = RequireList(input);
        if (command is "ordinalrank" or "tiedrank" && args.Length == 1)
        {
            if (items.Any(item => item.Kind != GeometryKind.Scalar || !double.IsFinite(item.Number)))
                throw new FormatException("排名需要有限实数列表。");
            var sorted = Enumerable.Range(0, items.Count).OrderBy(index => items[index].Number).ToArray();
            var ranks = new double[items.Count];
            for (int start = 0; start < sorted.Length;)
            {
                int end = start + 1;
                if (command == "tiedrank")
                    while (end < sorted.Length && items[sorted[start]].Number == items[sorted[end]].Number) end++;
                double rank = (start + 1 + end) / 2d;
                for (int index = start; index < end; index++) ranks[sorted[index]] = rank;
                start = end;
            }
            return Collection(ranks.Select(GeometryValue.Scalar));
        }
        if (command == "classes" && args.Length is 2 or 3)
        {
            if (items.Count == 0) throw new FormatException("分组需要原始数据。");
            double minimum = items.Min(ScalarNumber), maximum = items.Max(ScalarNumber);
            double first = args.Length == 2 ? minimum : N(args[1]);
            int count;
            double width;
            if (args.Length == 2)
            {
                count = ListIndex(N(args[1]), 1, 4096);
                width = (maximum - minimum) / count;
            }
            else
            {
                width = N(args[2]);
                if (width <= 0 || first > maximum) throw new FormatException("组宽须大于零，且起点须在最大值之前。");
                double groups = Math.Max(1, Math.Ceiling((maximum - first) / width));
                count = ListIndex(groups, 1, 4096);
            }
            if (!double.IsFinite(width) || width <= 0) throw new FormatException("数据需要有效的分组宽度。");
            return Collection(Enumerable.Range(0, count + 1).Select(index => GeometryValue.Scalar(
                args.Length == 2 && index == count ? maximum : first + index * width)));
        }
        if (command == "pointlist" && args.Length == 1)
            return Collection(items.Select(item =>
            {
                var coordinates = RequireList(item);
                if (coordinates.Count is not (2 or 3)) throw new FormatException("点列表每行需要两个或三个坐标。");
                return GeometryValue.Point(new(ScalarNumber(coordinates[0]), ScalarNumber(coordinates[1]),
                    coordinates.Count == 3 ? ScalarNumber(coordinates[2]) : 0));
            }));
        if (command == "union" && args.Length == 2)
        {
            var combined = new List<GeometryValue>();
            foreach (var item in items.Concat(RequireList(Evaluate(args[1]))))
            {
                Sample();
                if (!combined.Any(previous => SameListValue(previous, item))) combined.Add(item);
            }
            return Collection(combined);
        }
        if (command == "intersection" && args.Length == 2)
        {
            var second = RequireList(Evaluate(args[1]));
            var common = new List<GeometryValue>();
            foreach (var item in items)
            {
                Sample();
                if (second.Any(candidate => SameListValue(candidate, item))
                    && !common.Any(candidate => SameListValue(candidate, item))) common.Add(item);
            }
            return Collection(common);
        }
        if (command is "normalize" or "normalise" && args.Length == 1)
        {
            if (items.Count == 0) return Collection([]);
            if (items.All(item => item.Kind == GeometryKind.Scalar && double.IsFinite(item.Number)))
            {
                double minimum = items.Min(item => item.Number), maximum = items.Max(item => item.Number);
                return Collection(items.Select(item => GeometryValue.Scalar(Normalize(item.Number, minimum, maximum))));
            }
            if (items.All(item => item.Kind == GeometryKind.Point && item.Origin.Z == 0))
            {
                double xmin = items.Min(item => item.Origin.X), xmax = items.Max(item => item.Origin.X);
                double ymin = items.Min(item => item.Origin.Y), ymax = items.Max(item => item.Origin.Y);
                return Collection(items.Select(item => GeometryValue.Point(new(Normalize(item.Origin.X, xmin, xmax),
                    Normalize(item.Origin.Y, ymin, ymax)))));
            }
            throw new FormatException("归一化需要实数或二维点列表。");
        }
        if (command == "join")
            return Collection((args.Length == 1 ? items : args.Select(Evaluate)).SelectMany(RequireList));
        if (command == "flatten" && args.Length == 1)
        {
            var output = new List<GeometryValue>();
            var pending = new Stack<GeometryValue>(items.Reverse());
            while (pending.TryPop(out var item))
            {
                Sample();
                if (item.Kind == GeometryKind.List)
                    foreach (var nested in item.Items.Reverse()) pending.Push(nested);
                else output.Add(item);
            }
            return Collection(output);
        }
        if (command == "sort" && args.Length is 1 or 2)
        {
            var keys = args.Length == 2 ? RequireList(Evaluate(args[1])) : items;
            if (keys.Count != items.Count || keys.Count > 0
                && (keys[0].Kind is not (GeometryKind.Scalar or GeometryKind.Text or GeometryKind.Point)
                    || keys.Any(key => key.Kind != keys[0].Kind)))
                throw new FormatException("排序键须是等长、同类型的数值、文本或点列表。");
            return Collection(items.Zip(keys).OrderBy(pair => pair.Second, Comparer<GeometryValue>.Create(CompareListValues))
                .Select(pair => pair.First));
        }
        if (command == "unique" && args.Length == 1)
        {
            if (items.Count == 0) return Collection([]);
            if (items.Any(item => item.Kind != items[0].Kind || item.Kind is not (GeometryKind.Scalar or GeometryKind.Text)))
                throw new FormatException("Unique 需要数值或文本列表。");
            return Collection(items.DistinctBy(item => (item.Kind, item.Number, item.Kind == GeometryKind.Text ? item.Display : ""))
                .Order(Comparer<GeometryValue>.Create(CompareListValues)));
        }
        throw new FormatException("列表指令参数数量无效。");
    }

    private static double Normalize(double value, double minimum, double maximum)
    {
        if (maximum == minimum) return 0;
        if (double.IsFinite(maximum - minimum)) return (value - minimum) / (maximum - minimum);
        return (value / 2 - minimum / 2) / (maximum / 2 - minimum / 2);
    }

    private static bool SameListValue(GeometryValue first, GeometryValue second)
    {
        if (first.Kind != second.Kind) return false;
        return first.Kind switch
        {
            GeometryKind.Scalar or GeometryKind.Boolean => first.Number.Equals(second.Number),
            GeometryKind.Point or GeometryKind.Vector or GeometryKind.Complex => first.Origin == second.Origin,
            GeometryKind.List => first.Items.Count == second.Items.Count && first.Items.Zip(second.Items).All(pair => SameListValue(pair.First, pair.Second)),
            _ => first.Display == second.Display,
        };
    }

    private GeometryValue Slice(string command, GeometryValue source, string[] args)
    {
        bool isText = source.Kind == GeometryKind.Text;
        var items = isText ? null : RequireList(source);
        string[] characters = isText ? TextElements(source.Display) : null;
        int length = characters?.Length ?? items.Count;
        if (args.Length > 3 || command != "take" && args.Length > 2 || command == "take" && args.Length == 1
            || command == "reverse" && args.Length != 1)
            throw new FormatException("截取指令参数数量无效。");

        int start = 0, count = length;
        if (command == "take")
        {
            start = ListIndex(N(args[1]), 1, length) - 1;
            int end = args.Length == 3 ? ListIndex(N(args[2]), 0, length) : length;
            count = Math.Max(0, end - start);
        }
        else if (command != "reverse")
        {
            count = args.Length == 2 ? ListIndex(N(args[1]), 0, length) : Math.Min(1, length);
            if (command == "last") start = length - count;
        }

        if (isText)
            return source with { Display = string.Concat(command == "reverse" ? characters.Reverse() : characters.Skip(start).Take(count)) };
        return Collection(command == "reverse" ? items.Reverse() : items.Skip(start).Take(count));
    }

    private GeometryValue ListStatistic(string command, string[] args)
    {
        var numeric = command == "product" && args.Length == 4 ? Sequence(args) : Evaluate(args[0]);
        if (args.Length > 2 && !(command == "product" && args.Length == 4)) throw new FormatException("统计指令参数数量无效。");
        var items = RequireList(numeric);
        var option = args.Length == 2 ? Evaluate(args[1]) : null;
        int count = command == "product" && option?.Kind == GeometryKind.Scalar ? ListIndex(option.Number, 0, items.Count) : items.Count;
        var frequencies = option?.Kind == GeometryKind.List ? RequireList(option) : null;
        if (option is not null && frequencies is null && !(command == "product" && option.Kind == GeometryKind.Scalar)
            || frequencies is not null && (frequencies.Count != count || frequencies.Any(item => item.Kind != GeometryKind.Scalar
                || !double.IsFinite(item.Number) || item.Number < 0)))
            throw new FormatException("需要有效的频数列表。");
        double Weight(int index) => frequencies?[index].Number ?? 1;
        if (items.Take(count).Any(item => item.Kind != GeometryKind.Scalar || !double.IsFinite(item.Number)))
            throw new FormatException("统计指令需要有限实数。");
        if (command == "product")
            return GeometryValue.Scalar(Enumerable.Range(0, count).Aggregate(1d,
                (product, index) => product * Math.Pow(items[index].Number, Weight(index))));

        double weight = Enumerable.Range(0, count).Sum(Weight);
        if (weight <= 0 || !double.IsFinite(weight)) throw new FormatException("统计指令需要正的总频数。");
        if (command == "median")
        {
            if (Enumerable.Range(0, count).Any(index => Weight(index) != Math.Truncate(Weight(index))))
                throw new FormatException("中位数需要整数频数。");
            double lowerRank = Math.Floor((weight + 1) / 2), upperRank = Math.Ceiling((weight + 1) / 2);
            double cumulative = 0;
            double? lower = null;
            foreach (int index in Enumerable.Range(0, count).OrderBy(index => items[index].Number))
            {
                cumulative += Weight(index);
                if (cumulative >= lowerRank) lower ??= items[index].Number;
                if (cumulative >= upperRank) return GeometryValue.Scalar(lower.Value / 2 + items[index].Number / 2);
            }
            throw new FormatException("中位数的频数超出精度范围。");
        }

        double mean = Enumerable.Range(0, count).Sum(index => items[index].Number * (Weight(index) / weight));
        double degrees = command.StartsWith("sample", StringComparison.Ordinal) ? weight - 1 : weight;
        if (degrees <= 0) throw new FormatException("样本方差需要至少两个样本。");
        double variance = Enumerable.Range(0, count).Sum(index =>
        {
            double difference = items[index].Number - mean;
            return difference * difference * (Weight(index) / degrees);
        });
        return GeometryValue.Scalar(command.EndsWith("sd", StringComparison.Ordinal) ? Math.Sqrt(variance) : variance);
    }

    private static string[] TextElements(string text)
    {
        var elements = System.Globalization.StringInfo.GetTextElementEnumerator(text);
        var result = new List<string>();
        while (elements.MoveNext()) result.Add(elements.GetTextElement());
        return result.ToArray();
    }

    private static IReadOnlyList<GeometryValue> RequireList(GeometryValue value)
        => value.Kind == GeometryKind.List ? value.Items : throw new FormatException("此指令需要列表。");

    private static int ListIndex(double value, int minimum, int maximum)
        => double.IsFinite(value) && value == Math.Truncate(value) && value >= minimum && value <= maximum
            ? (int)value : throw new FormatException("序号超出范围。");

    private static int CompareListValues(GeometryValue a, GeometryValue b)
    {
        if (a.Kind == GeometryKind.Text) return StringComparer.Ordinal.Compare(a.Display, b.Display);
        if (a.Kind == GeometryKind.Scalar) return a.Number.CompareTo(b.Number);
        int x = a.Origin.X.CompareTo(b.Origin.X);
        if (x != 0) return x;
        int y = a.Origin.Y.CompareTo(b.Origin.Y);
        return y != 0 ? y : a.Origin.Z.CompareTo(b.Origin.Z);
    }
}
