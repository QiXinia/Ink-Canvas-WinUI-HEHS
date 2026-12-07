using System.Text;
using InkCanvas.AnalyticGeometry.Algebra;

namespace InkCanvas.AnalyticGeometry.Handwriting;

/// <summary>
/// Built-in 2D mathematical handwriting recognition engine (similar to Windows Math Input Panel).
/// Groups multi-stroke symbols and English letters, classifies them offline, resolves letter/function
/// context (sin, cos, tan, log, ln, GeoGebra commands, case &amp; digit disambiguation), parses 2D
/// spatial structures (fractions, radicals, superscripts, subscripts), and outputs expression + MathML 3.0.
/// </summary>
public static class MathInkRecognizer
{
    private static readonly string[] KnownFunctions =
    {
        "sin", "cos", "tan", "asin", "acos", "atan", "sinh", "cosh", "tanh",
        "ln", "log", "abs", "exp", "lim", "sqrt", "pi",
    };

    private static readonly string[] KnownCommands =
    {
        "Point", "Line", "Segment", "Circle", "Polygon", "Midpoint", "Vector",
        "Solve", "Factor", "Expand", "Simplify", "Integral", "Derivative", "Limit",
    };

    private static readonly HashSet<char> BicameralLookAlikes = new("copsxzuvwCOPSXZUVW");
    private static readonly string[] Vocabulary = KnownFunctions.Concat(KnownCommands).OrderByDescending(word => word.Length).ToArray();

    public static MathInkRecognitionResult Recognize(
        IReadOnlyList<MathInkStroke> strokes,
        IReadOnlyDictionary<int, string> symbolOverrides = null)
        => RecognizeCore(strokes, symbolOverrides, null, 1.0, null);

    public static MathInkRecognitionResult RecognizeWithPrototypes(
        IReadOnlyList<MathInkStroke> strokes,
        IReadOnlyList<MathInkSymbolPrototype> prototypes,
        IReadOnlyDictionary<int, string> symbolOverrides = null,
        double maximumLegacyConfidenceForPrototypes = 1.0)
        => RecognizeCore(strokes, symbolOverrides, prototypes, maximumLegacyConfidenceForPrototypes, null);

    public static MathInkRecognitionResult RecognizeWithLearnedModel(
        IReadOnlyList<MathInkStroke> strokes,
        MathInkLearnedSymbolModel model,
        IReadOnlyDictionary<int, string> symbolOverrides = null,
        double maximumLegacyConfidence = 1.0,
        double learnedModelWeight = 1.0)
        => RecognizeCore(strokes, symbolOverrides, null, 1.0, model,
            maximumLegacyConfidence, learnedModelWeight);

    private static MathInkRecognitionResult RecognizeCore(
        IReadOnlyList<MathInkStroke> strokes,
        IReadOnlyDictionary<int, string> symbolOverrides,
        IReadOnlyList<MathInkSymbolPrototype> prototypes,
        double maximumLegacyConfidenceForPrototypes,
        MathInkLearnedSymbolModel learnedModel,
        double maximumLegacyConfidenceForLearnedModel = 1.0,
        double learnedModelWeight = 1.0)
    {
        if (strokes is null || strokes.Count == 0)
            return new MathInkRecognitionResult("", null, Array.Empty<RecognizedSymbol>(), Array.Empty<string>());

        // The grouping and layout thresholds use handwriting units. Keep the user's original
        // coordinates for the correction overlay regardless of how large they write.
        var origin = strokes.Select(stroke => stroke.Bounds).Aggregate(InkBounds.Empty, (a, b) => a.Union(b));
        double[] sizes = strokes.Select(stroke => stroke.Bounds)
            .Select(bounds => bounds.Height >= bounds.Width * .25 ? bounds.Height : 0)
            .Where(height => height >= 3).Order().ToArray();
        double factor = sizes.Length > 0 ? Math.Clamp(48 / sizes[(sizes.Length - 1) * 2 / 3], .15, 12)
            : origin.Width >= 5 ? Math.Clamp(40 / origin.Width, .15, 8) : 1;
        var normalized = strokes.Select(stroke => new MathInkStroke(stroke.Id, stroke.Points.Select(point =>
            new InkSample((point.X - origin.Left) * factor, (point.Y - origin.Top) * factor)).ToArray())).ToArray();
        double typicalHeight = Median(normalized.Where(s => !s.IsDot && !s.IsHorizontalLine).Select(s => s.Bounds.Height));
        var groups = GroupStrokes(normalized, typicalHeight);
        var recognized = new List<RecognizedSymbol>(groups.Count);
        foreach (var group in groups)
        {
            IReadOnlyList<(string Symbol, double Score)> ranked;
            if (group.Count == 1 && IsComma(group[0], typicalHeight))
                ranked = new (string Symbol, double Score)[] { (",", .92), (".", .66) };
            else if (learnedModel is not null)
                ranked = MathSymbolClassifier.Classify(group, learnedModel,
                    maximumLegacyConfidenceForLearnedModel, learnedModelWeight);
            else if (prototypes is not null)
                ranked = MathSymbolClassifier.Classify(group, prototypes, maximumLegacyConfidenceForPrototypes);
            else
                ranked = MathSymbolClassifier.Classify(group);
            var bounds = InkBounds.Empty;
            var ids = new int[group.Count];
            for (int i = 0; i < group.Count; i++) { bounds = bounds.Union(group[i].Bounds); ids[i] = group[i].Id; }
            string best = ranked.Count > 0 ? ranked[0].Symbol : "?";
            double confidence = ranked.Count > 0 ? ranked[0].Score : 0.2;
            var alternatives = ranked.Select(item => item.Symbol).Distinct().ToList();

            if (symbolOverrides is not null)
            {
                foreach (int id in ids)
                {
                    if (symbolOverrides.TryGetValue(id, out string chosen) && !string.IsNullOrWhiteSpace(chosen))
                    {
                        best = chosen;
                        confidence = 1.0;
                        if (!alternatives.Contains(chosen)) alternatives.Insert(0, chosen);
                        else { alternatives.Remove(chosen); alternatives.Insert(0, chosen); }
                        break;
                    }
                }
            }
            recognized.Add(new RecognizedSymbol(best, confidence, bounds, ids, alternatives));
        }

        // Context-aware English letter & function disambiguation using top-K alternatives and relative height.
        recognized = ResolveLetterContext(recognized, symbolOverrides);

        string primary = ParseSpatial(recognized);
        string mathMl = TryCreateMarkup(primary);
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(primary)) candidates.Add(primary);

        // Offer the closest alternative for each ambiguous symbol before offering its lower ranks.
        var ambiguous = recognized
            .Select((sym, idx) => (Symbol: sym, Index: idx))
            .Where(item => item.Symbol.Alternatives.Count > 1 && item.Symbol.Confidence < 0.94)
            .OrderByDescending(item => item.Symbol.Alternatives[0] != item.Symbol.Symbol)
            .ThenBy(item => item.Symbol.Confidence)
            .Take(3).ToArray();
        for (int rank = 0; rank < 2 && candidates.Count < 6; rank++)
        {
            foreach (var entry in ambiguous)
            {
                string alt = entry.Symbol.Alternatives.Where(alt => alt != entry.Symbol.Symbol).ElementAtOrDefault(rank);
                if (alt is null) continue;
                var mutated = recognized.ToList();
                mutated[entry.Index] = entry.Symbol with { Symbol = alt };
                string expr = ParseSpatial(mutated);
                if (!string.IsNullOrWhiteSpace(expr) && !candidates.Contains(expr) && (mathMl is null || TryCreateMarkup(expr) is not null))
                    candidates.Add(expr);
                if (candidates.Count >= 6) break;
            }
        }

        var displaySymbols = recognized.Select(symbol => symbol with
        {
            Bounds = new(origin.Left + symbol.Bounds.Left / factor, origin.Top + symbol.Bounds.Top / factor,
                origin.Left + symbol.Bounds.Right / factor, origin.Top + symbol.Bounds.Bottom / factor),
        }).ToArray();
        return new MathInkRecognitionResult(primary, mathMl, displaySymbols, candidates);
    }

    private static string TryCreateMarkup(string expression)
    {
        try { return MathMarkup.ToMathML(expression); }
        catch (FormatException) { return null; }
    }

    private static List<RecognizedSymbol> ResolveLetterContext(
        List<RecognizedSymbol> symbols,
        IReadOnlyDictionary<int, string> overrides)
    {
        if (symbols.Count == 0) return symbols;
        var ordered = symbols.OrderBy(s => s.Bounds.Left).ToList();
        var locked = new HashSet<int>();
        if (overrides is not null)
        {
            for (int i = 0; i < ordered.Count; i++)
                if (ordered[i].StrokeIds.Any(overrides.ContainsKey)) locked.Add(i);
        }

        double medianHeight = Median(ordered
            .Where(s => s.Symbol is not ("-" or "=" or "." or "," or "·"))
            .Select(s => s.Bounds.Height)
            .DefaultIfEmpty(36));

        // 1. Disambiguate bicameral letters (C/c, O/o, S/s, P/p, U/u, V/v, W/w, X/x, Z/z) using relative size & context.
        for (int i = 0; i < ordered.Count; i++)
        {
            if (locked.Contains(i)) continue;
            var sym = ordered[i];
            if (sym.Symbol.Length != 1) continue;
            char ch = sym.Symbol[0];
            bool followedByPointDef = i + 2 < ordered.Count && ordered[i + 1].Symbol == "=" && ordered[i + 2].Symbol == "(";
            bool followedByFuncCall = i + 1 < ordered.Count && ordered[i + 1].Symbol == "(";

            if (followedByPointDef && char.IsLetter(ch))
            {
                string upper = char.ToUpperInvariant(ch).ToString();
                if (sym.Alternatives.Contains(upper) || BicameralLookAlikes.Contains(ch))
                    ordered[i] = sym with { Symbol = upper };
            }
            else if (followedByFuncCall && char.IsLetter(ch) && i == 0 && sym.Bounds.Height <= medianHeight * 1.25)
            {
                string lower = char.ToLowerInvariant(ch).ToString();
                if (sym.Alternatives.Contains(lower))
                    ordered[i] = sym with { Symbol = lower };
            }
            else if (BicameralLookAlikes.Contains(ch) && ordered.Count >= 2)
            {
                bool clearlyTall = sym.Bounds.Height > medianHeight * 1.28;
                string preferred = clearlyTall ? char.ToUpperInvariant(ch).ToString() : char.ToLowerInvariant(ch).ToString();
                if (sym.Alternatives.Contains(preferred) && sym.Symbol != preferred)
                    ordered[i] = sym with { Symbol = preferred };
            }
        }

        // 2. Match multi-letter math functions and GeoGebra commands using each symbol's top-K alternatives.
        for (int i = 0; i < ordered.Count; i++)
        {
            foreach (string word in Vocabulary)
            {
                if (i + word.Length > ordered.Count) continue;
                bool aligned = true;
                for (int k = 0; k < word.Length; k++)
                {
                    var current = ordered[i + k];
                    if (k > 0)
                    {
                        var prev = ordered[i + k - 1];
                        double gap = current.Bounds.Left - prev.Bounds.Right;
                        double dy = Math.Abs(current.Bounds.CenterY - prev.Bounds.CenterY);
                        if (gap > Math.Max(medianHeight * 1.35, 52) || dy > Math.Max(medianHeight * 0.75, 28))
                        { aligned = false; break; }
                    }
                    if (!CanMatchLetter(current, word[k], locked.Contains(i + k)))
                    { aligned = false; break; }
                }
                if (!aligned) continue;

                // Promote the matched word letters so downstream spatial parser cleanly recognizes the function/command.
                for (int k = 0; k < word.Length; k++)
                {
                    if (locked.Contains(i + k)) continue;
                    string letter = word[k].ToString();
                    var alts = ordered[i + k].Alternatives.ToList();
                    if (!alts.Contains(letter)) alts.Insert(0, letter);
                    ordered[i + k] = ordered[i + k] with { Symbol = letter, Confidence = Math.Max(ordered[i + k].Confidence, 0.90), Alternatives = alts };
                }
                i += word.Length - 1;
                break;
            }
        }

        // 3. Local digit vs letter disambiguation ('0' vs 'o'/'O', '1' vs 'l'/'I').
        for (int i = 0; i < ordered.Count; i++)
        {
            if (locked.Contains(i)) continue;
            var sym = ordered[i];
            if (i > 0 && IsNumericNeighbor(sym.Bounds, ordered[i - 1]) ||
                i + 1 < ordered.Count && IsNumericNeighbor(sym.Bounds, ordered[i + 1]))
            {
                string digit = sym.Symbol switch { "o" or "O" => "0", "l" or "I" => "1", "s" or "S" => "5", _ => null };
                if (digit is not null && sym.Alternatives.Take(4).Contains(digit))
                    ordered[i] = sym with { Symbol = digit, Confidence = Math.Min(sym.Confidence, .91) };
            }
        }

        for (int i = 1; i + 1 < ordered.Count; i++)
        {
            if (locked.Contains(i)) continue;
            var symbol = ordered[i];
            var left = ordered[i - 1];
            var right = ordered[i + 1];
            double height = Math.Min(left.Bounds.Height, right.Bounds.Height);
            if (height < 20 || Math.Abs(left.Bounds.Bottom - right.Bounds.Bottom) > height * .27
                || !IsOperand(left.Symbol) || !IsOperand(right.Symbol)
                || symbol.Bounds.Left < left.Bounds.Right - 2 || symbol.Bounds.Right > right.Bounds.Left + 2) continue;
            double middle = (left.Bounds.CenterY + right.Bounds.CenterY) / 2;
            if (Math.Abs(symbol.Bounds.CenterY - middle) > height * .20 || symbol.Bounds.Height > height * .64) continue;
            if (symbol.Symbol is "x" or "X" && symbol.Alternatives.Contains("×"))
                ordered[i] = symbol with { Symbol = "×", Confidence = .89 };
            else if (symbol.Symbol == ".")
                ordered[i] = symbol with { Symbol = "·", Confidence = .89 };
        }

        return ordered;
    }

    private static bool IsOperand(string symbol) => symbol.Length == 1 && (char.IsLetterOrDigit(symbol[0]) || symbol == "π");

    private static bool IsNumericNeighbor(InkBounds symbol, RecognizedSymbol neighbor)
    {
        if (neighbor.Symbol.Length != 1 || !char.IsAsciiDigit(neighbor.Symbol[0])) return false;
        double height = Math.Max(symbol.Height, neighbor.Bounds.Height);
        double gap = Math.Max(neighbor.Bounds.Left - symbol.Right, symbol.Left - neighbor.Bounds.Right);
        return gap <= height * .55 && Math.Abs(symbol.Bottom - neighbor.Bounds.Bottom) <= height * .26;
    }

    private static bool CanMatchLetter(RecognizedSymbol sym, char expected, bool isLocked)
    {
        if (sym.Symbol.Length == 1 && char.ToLowerInvariant(sym.Symbol[0]) == char.ToLowerInvariant(expected)) return true;
        if (isLocked) return false;
        char lower = char.ToLowerInvariant(expected);
        foreach (string alt in sym.Alternatives)
        {
            if (alt.Length == 1 && char.ToLowerInvariant(alt[0]) == lower) return true;
        }
        // Common handwritten confusions inside known function words (e.g. '0' for 'o', '1' for 'l'/'i', '5' for 's', '2' for 'z').
        return (lower, sym.Symbol) switch
        {
            ('o', "0") => true,
            ('l', "1") or ('l', "I") or ('l', "|") => true,
            ('i', "1") or ('i', "l") => true,
            ('s', "5") => true,
            ('z', "2") => true,
            ('g', "9") => true,
            _ => false,
        };
    }

    private static List<List<MathInkStroke>> GroupStrokes(IReadOnlyList<MathInkStroke> strokes, double medianHeight)
    {
        int n = strokes.Count;
        var parent = Enumerable.Range(0, n).ToArray();
        int Find(int i) => parent[i] == i ? i : parent[i] = Find(parent[i]);
        void Union(int a, int b) { int ra = Find(a), rb = Find(b); if (ra != rb) parent[rb] = ra; }

        double medianWidth = Median(strokes.Where(s => !s.IsDot && !s.IsHorizontalLine).Select(s => s.Bounds.Width).DefaultIfEmpty(26));
        double touchTolerance = Math.Clamp(Math.Max(medianWidth * .18, medianHeight * .09), 3, 8);
        var radicals = strokes.Where(MathSymbolClassifier.IsRadicalShape).ToHashSet();

        // Detect candidate long fraction bars first so they are NOT merged with numerator/denominator strokes.
        var fractionBars = new HashSet<int>();
        for (int i = 0; i < n; i++)
        {
            var bar = strokes[i];
            if (!bar.IsHorizontalLine || bar.Bounds.Width < Math.Max(18, medianWidth * .72)) continue;
            bool hasAbove = false, hasBelow = false;
            for (int j = 0; j < n; j++)
            {
                if (i == j || strokes[j].IsDot) continue;
                var other = strokes[j];
                if (IsFractionSide(other.Bounds, bar.Bounds, medianHeight, above: true)) hasAbove = true;
                if (IsFractionSide(other.Bounds, bar.Bounds, medianHeight, above: false)) hasBelow = true;
            }
            if (hasAbove && hasBelow) fractionBars.Add(i);
        }

        for (int i = 0; i < n; i++)
        {
            if (fractionBars.Contains(i)) continue;
            for (int j = i + 1; j < n; j++)
            {
                if (fractionBars.Contains(j)) continue;
                var a = strokes[i];
                var b = strokes[j];
                if (a.IsDot || b.IsDot || IsComma(a, medianHeight) || IsComma(b, medianHeight)) continue;
                if (radicals.Contains(a) && LooksLikeRadicalTouchingContent(a, b)
                    || radicals.Contains(b) && LooksLikeRadicalTouchingContent(b, a)) continue;

                // Horizontal marks form an equals sign only when they share a column and
                // have comparable lengths. A fraction bar is already protected above.
                if (a.IsHorizontalLine && b.IsHorizontalLine)
                {
                    double width = Math.Max(a.Bounds.Width, b.Bounds.Width);
                    double shortWidth = Math.Min(a.Bounds.Width, b.Bounds.Width);
                    double gap = Math.Abs(a.Bounds.CenterY - b.Bounds.CenterY);
                    if (shortWidth >= width * .6 && Math.Abs(a.Bounds.CenterX - b.Bounds.CenterX) <= width * .27
                        && gap >= 2 && gap <= Math.Min(width * .8, medianHeight * .75))
                        Union(i, j);
                    continue;
                }

                // 1. Direct intersection or near-touching strokes forming multi-stroke letters (A, B, D, E, F, H, K, P, R, T, X, Y, a, b, d, f, k, p, q, t, x, y).
                if (MathInkStroke.SegmentsIntersect(a, b, touchTolerance))
                {
                    double overlapX = Math.Min(a.Bounds.Right, b.Bounds.Right) - Math.Max(a.Bounds.Left, b.Bounds.Left);
                    double minW = Math.Max(1, Math.Min(a.Bounds.Width, b.Bounds.Width));
                    bool touching = MathInkStroke.SegmentsIntersect(a, b, 1.3);
                    bool endToEnd = Math.Abs(a.Bounds.Bottom - b.Bounds.Top) <= touchTolerance
                        || Math.Abs(b.Bounds.Bottom - a.Bounds.Top) <= touchTolerance;
                    bool narrowOverlap = overlapX >= 0 && (a.IsVerticalLine || b.IsVerticalLine);
                    if (touching || overlapX >= minW * .24 || narrowOverlap || endToEnd)
                    {
                        Union(i, j);
                        continue;
                    }
                }

                // 'π' / 'T' top bar with vertical leg(s) underneath.
                if (a.IsHorizontalLine ^ b.IsHorizontalLine)
                {
                    var bar = a.IsHorizontalLine ? a : b;
                    var leg = a.IsHorizontalLine ? b : a;
                    if (leg.IsVerticalLine && leg.Bounds.CenterX >= bar.Bounds.Left && leg.Bounds.CenterX <= bar.Bounds.Right
                        && leg.Bounds.Top >= bar.Bounds.Top - 5 && leg.Bounds.Top <= bar.Bounds.Bottom + touchTolerance)
                    {
                        Union(i, j);
                    }
                }
            }
        }

        var dots = Enumerable.Range(0, n).Where(i => strokes[i].IsDot).ToList();
        var usedDots = new HashSet<int>();
        for (int i = 0; i < n && dots.Count >= 2; i++)
        {
            if (!strokes[i].IsHorizontalLine || fractionBars.Contains(i)) continue;
            var bar = strokes[i].Bounds;
            var nearby = dots.Where(j => !usedDots.Contains(j) && Math.Abs(strokes[j].Bounds.CenterX - bar.CenterX) <= bar.Width * .28)
                .Select(j => (Index: j, Offset: strokes[j].Bounds.CenterY - bar.CenterY))
                .OrderBy(dot => Math.Abs(dot.Offset)).ToArray();
            int top = nearby.Where(dot => dot.Offset <= -4 && dot.Offset >= -bar.Width * .7).Select(dot => dot.Index).FirstOrDefault(-1);
            int bottom = nearby.Where(dot => dot.Offset >= 4 && dot.Offset <= bar.Width * .7).Select(dot => dot.Index).FirstOrDefault(-1);
            if (top < 0 || bottom < 0) continue;
            Union(i, top); Union(i, bottom);
            usedDots.Add(top); usedDots.Add(bottom);
        }
        foreach (int dot in dots)
        {
            if (usedDots.Contains(dot)) continue;
            var point = strokes[dot].Bounds;
            int stem = -1;
            double distance = double.PositiveInfinity;
            for (int i = 0; i < n; i++)
            {
                var bounds = strokes[i].Bounds;
                double dx = Math.Abs(point.CenterX - strokes[i].Points.MinBy(p => p.Y).X);
                double dy = bounds.Top - point.CenterY;
                if (bounds.Height < 14 || bounds.Width > bounds.Height * .72 || dy < 2 || dy > bounds.Height * .52
                    || dx > Math.Max(3, bounds.Height * .17)) continue;
                double cost = dx * 2 + dy;
                if (cost < distance) { distance = cost; stem = i; }
            }
            if (stem >= 0) Union(dot, stem);
        }

        var map = new Dictionary<int, List<MathInkStroke>>();
        for (int i = 0; i < n; i++)
        {
            int root = Find(i);
            if (!map.TryGetValue(root, out var list)) map[root] = list = new List<MathInkStroke>();
            list.Add(strokes[i]);
        }
        return map.Values.ToList();
    }

    private static bool IsComma(MathInkStroke stroke, double typicalHeight)
    {
        var bounds = stroke.Bounds;
        double down = stroke.End.Y - stroke.Start.Y;
        double left = stroke.Start.X - stroke.End.X;
        return bounds.Height >= 4 && bounds.Height <= typicalHeight * .37
            && bounds.Width <= bounds.Height * .95 && Math.Abs(down) >= bounds.Height * .75
            && down * left > 0 && Math.Abs(left) >= Math.Max(1.8, bounds.Height * .20);
    }

    private static bool IsFractionSide(InkBounds symbol, InkBounds bar, double typicalHeight, bool above)
    {
        if (symbol.CenterX < bar.Left || symbol.CenterX > bar.Right) return false;
        double gap = above ? bar.CenterY - symbol.Bottom : symbol.Top - bar.CenterY;
        double centerDistance = above ? bar.CenterY - symbol.CenterY : symbol.CenterY - bar.CenterY;
        return gap >= -3 && gap <= Math.Max(typicalHeight * 1.55, bar.Width * .55) && centerDistance >= 5;
    }

    private static bool LooksLikeRadicalTouchingContent(MathInkStroke radical, MathInkStroke content)
    {
        if (radical.Bounds.Width < 24 || radical.Bounds.Height < 18) return false;
        return content.Bounds.Left > radical.Bounds.Left + radical.Bounds.Width * 0.25
            && content.Bounds.Right <= radical.Bounds.Right + 10
            && content.Bounds.Top >= radical.Bounds.Top - 4
            && content.Bounds.Bottom <= radical.Bounds.Bottom + 8;
    }

    private static string ParseSpatial(IReadOnlyList<RecognizedSymbol> items)
    {
        if (items.Count == 0) return "";
        var remaining = items.ToList();
        var tokens = new List<(InkBounds Bounds, string Text, bool IsOperator, bool IsAtom)>();

        double typicalHeight = Median(remaining
            .Where(s => s.Symbol is not ("-" or "=" or "." or "," or "·"))
            .Select(s => s.Bounds.Height)
            .DefaultIfEmpty(36));

        // Parse the widest enclosing structures first. Recurse into each part so a
        // radical can contain a fraction and a fraction can contain another radical.
        var structures = remaining
            .Where(s => s.Symbol == "√" || s.Symbol == "-" && s.Bounds.Width >= Math.Max(18, s.Bounds.Height * 2.2))
            .OrderByDescending(s => s.Bounds.Width)
            .ToArray();

        foreach (var shape in structures)
        {
            if (!remaining.Contains(shape)) continue;
            if (shape.Symbol == "√")
            {
                var inside = remaining.Where(s => !ReferenceEquals(s, shape) && InsideRadical(shape.Bounds, s.Bounds)).ToList();
                if (inside.Count == 0) continue;
                string body = ParseSpatial(inside);
                AddStructure(shape, inside, $"sqrt({body})");
                continue;
            }

            var above = remaining.Where(s => !ReferenceEquals(s, shape)
                && IsFractionSide(s.Bounds, shape.Bounds, typicalHeight, above: true)).ToList();
            var below = remaining.Where(s => !ReferenceEquals(s, shape)
                && IsFractionSide(s.Bounds, shape.Bounds, typicalHeight, above: false)).ToList();
            if (!above.Any(s => IsOperand(s.Symbol) || s.Symbol == "√") || !below.Any(s => IsOperand(s.Symbol) || s.Symbol == "√")) continue;
            AddStructure(shape, above.Concat(below), $"({ParseSpatial(above)})/({ParseSpatial(below)})");
        }

        void AddStructure(RecognizedSymbol shape, IEnumerable<RecognizedSymbol> parts, string expression)
        {
            var box = shape.Bounds;
            remaining.Remove(shape);
            foreach (var item in parts)
            {
                remaining.Remove(item);
                box = box.Union(item.Bounds);
            }
            tokens.Add((box, expression, false, true));
        }

        foreach (var sym in remaining)
        {
            string mapped = NormalizeSymbol(sym.Symbol);
            bool isOp = mapped is "+" or "-" or "*" or "/" or "=" or "," or "<" or ">" or "<=" or ">=" or "!=" or "(" or ")" or "[" or "]";
            tokens.Add((sym.Bounds, mapped, isOp, !isOp || mapped == ")"));
        }

        tokens.Sort((a, b) => a.Bounds.Left.CompareTo(b.Bounds.Left));

        // Step 3: Left-to-right assembly with superscript / subscript grouping.
        var output = new List<(string Text, bool IsOperator, bool IsAtom)>();
        int idx = 0;
        while (idx < tokens.Count)
        {
            var current = tokens[idx];
            idx++;

            if (current.IsAtom && current.Text != "." && idx < tokens.Count)
            {
                var supTokens = new List<RecognizedSymbol>();
                var subTokens = new List<RecognizedSymbol>();
                double baseTop = current.Bounds.Top;
                double baseBottom = current.Bounds.Bottom;
                double baseHeight = Math.Max(14, current.Bounds.Height);
                double baseMidY = current.Bounds.CenterY;
                double cursorRight = current.Bounds.Right;

                while (idx < tokens.Count)
                {
                    var next = tokens[idx];
                    if (next.Bounds.Left - cursorRight > Math.Max(baseHeight * .62, 12)
                        || next.Bounds.CenterX <= current.Bounds.CenterX) break;
                    bool isSup = (!next.IsOperator && next.Text != ".") || next.Text is "-" or "+";
                    bool looksSup = isSup
                        && next.Bounds.CenterY < baseTop + baseHeight * 0.36
                        && next.Bounds.Bottom < baseMidY + baseHeight * 0.18
                        && next.Bounds.Height < baseHeight * 0.92;
                    bool looksSub = !next.IsOperator && next.Text != "."
                        && next.Bounds.CenterY > baseBottom - baseHeight * 0.34
                        && next.Bounds.Top > baseMidY - baseHeight * 0.12
                        && next.Bounds.Height < baseHeight * 0.85;

                    if (looksSup && subTokens.Count == 0)
                    {
                        supTokens.Add(new RecognizedSymbol(next.Text, 1, next.Bounds, Array.Empty<int>(), Array.Empty<string>()));
                        cursorRight = Math.Max(cursorRight, next.Bounds.Right);
                        idx++;
                    }
                    else if (looksSub && supTokens.Count == 0)
                    {
                        subTokens.Add(new RecognizedSymbol(next.Text, 1, next.Bounds, Array.Empty<int>(), Array.Empty<string>()));
                        cursorRight = Math.Max(cursorRight, next.Bounds.Right);
                        idx++;
                    }
                    else break;
                }

                string text = current.Text;
                if (supTokens.Any(token => token.Symbol is not ("+" or "-")))
                {
                    string sup = ParseSpatial(supTokens);
                    text = sup.Length == 1 ? $"{text}^{sup}" : $"{text}^({sup})";
                }
                else if (subTokens.Count > 0)
                {
                    string sub = ParseSpatial(subTokens);
                    text = $"{text}_{sub}";
                }
                else idx -= supTokens.Count;
                output.Add((text, current.IsOperator && text == current.Text, true));
            }
            else
            {
                output.Add((current.Text, current.IsOperator, current.IsAtom));
            }
        }

        return AssembleExpression(output);
    }

    private static bool InsideRadical(InkBounds radical, InkBounds symbol)
        => symbol.Left >= radical.Left + radical.Width * .22 && symbol.CenterX <= radical.Right
            && symbol.Right <= radical.Right + radical.Width * .12
            && symbol.Top >= radical.Top - 5 && symbol.CenterY <= radical.Bottom + 10;

    private static string AssembleExpression(List<(string Text, bool IsOperator, bool IsAtom)> tokens)
    {
        if (tokens.Count == 0) return "";
        var sb = new StringBuilder();
        for (int i = 0; i < tokens.Count; i++)
        {
            string matchedFunc = TryMatchWord(tokens, i, KnownFunctions, out int consumed);
            if (matchedFunc is not null)
            {
                if (sb.Length > 0 && NeedsImplicitMultiply(sb[^1], matchedFunc[0])) sb.Append('*');
                sb.Append(matchedFunc);
                i += consumed - 1;
                if (matchedFunc != "pi" && i + 1 < tokens.Count && tokens[i + 1].Text != "(")
                {
                    sb.Append('(');
                    sb.Append(tokens[++i].Text);
                    sb.Append(')');
                }
                continue;
            }

            string matchedCmd = TryMatchWord(tokens, i, KnownCommands, out int cmdConsumed);
            if (matchedCmd is not null)
            {
                sb.Append(matchedCmd);
                i += cmdConsumed - 1;
                continue;
            }

            string part = tokens[i].Text;
            if (sb.Length > 0 && part.Length > 0 && NeedsImplicitMultiply(sb[^1], part[0]))
                sb.Append('*');
            sb.Append(part);
        }
        return sb.ToString();
    }

    private static string TryMatchWord(List<(string Text, bool IsOperator, bool IsAtom)> tokens, int start, string[] words, out int consumed)
    {
        consumed = 0;
        foreach (string word in words)
        {
            if (start + word.Length > tokens.Count) continue;
            bool match = true;
            for (int k = 0; k < word.Length; k++)
            {
                if (tokens[start + k].Text.Length != 1 || char.ToLowerInvariant(tokens[start + k].Text[0]) != char.ToLowerInvariant(word[k]))
                { match = false; break; }
            }
            if (match) { consumed = word.Length; return word; }
        }
        return null;
    }

    private static bool NeedsImplicitMultiply(char prev, char next)
    {
        bool prevEndsAtom = char.IsAsciiDigit(prev) || prev == ')';
        bool nextStartsAtom = char.IsLetter(next) || next == '(';
        return prevEndsAtom && nextStartsAtom;
    }

    private static string NormalizeSymbol(string symbol) => symbol switch
    {
        "×" => "*",
        "÷" => "/",
        "−" => "-",
        "π" => "pi",
        "·" => "*",
        "≠" => "!=",
        "≤" => "<=",
        "≥" => ">=",
        _ => symbol,
    };

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.OrderBy(v => v).ToArray();
        return sorted.Length == 0 ? 36 : sorted[sorted.Length / 2];
    }
}
