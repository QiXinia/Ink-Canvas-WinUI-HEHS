using System.Numerics;

namespace InkCanvas.Core.Ink;

/// <summary>Strength presets for online Smart Script vector handwriting refinement.</summary>
public enum SmartScriptMode
{
    Off = 0,
    Subtle = 1,
    Balanced = 2,
    Strong = 3,
}

public readonly record struct SmartScriptOptions(
    float Strength,
    bool LevelBaseline,
    bool HarmonizeSlant,
    bool HarmonizeHeight,
    bool HarmonizeSpacing)
{
    public static SmartScriptOptions FromMode(SmartScriptMode mode) => mode switch
    {
        SmartScriptMode.Subtle => new(0.40f, LevelBaseline: true, HarmonizeSlant: false, HarmonizeHeight: false, HarmonizeSpacing: false),
        SmartScriptMode.Balanced => new(0.68f, LevelBaseline: true, HarmonizeSlant: true, HarmonizeHeight: true, HarmonizeSpacing: true),
        SmartScriptMode.Strong => new(0.90f, LevelBaseline: true, HarmonizeSlant: true, HarmonizeHeight: true, HarmonizeSpacing: true),
        _ => new(0f, false, false, false, false),
    };
}

/// <summary>
/// Pure C# online vector handwriting beautification engine (inspired by Apple Smart Script),
/// combining:
/// <list type="bullet">
/// <item>7-point cubic Savitzky-Golay denoising and speed-based width polish from <c>tmarkovski/longhand</c>.</item>
/// <item>Sharp-corner-preserving RDP + Chaikin subdivision from <c>qiyangdev/PenGPTSwift</c>.</item>
/// <item>Centripetal Catmull-Rom resampling and core-band/baseline leveling from <c>greydanus/pengpt</c>.</item>
/// </list>
/// </summary>
public static class SmartScriptEngine
{
    private static readonly float[] SavGolKernel = [-2f / 21f, 3f / 21f, 6f / 21f, 7f / 21f, 6f / 21f, 3f / 21f, -2f / 21f];
    private const int SavGolHalf = 3;
    private const float MaxBaselineAngleRad = 15f * MathF.PI / 180f;
    private const float MaxSlantAngleRad = 32f * MathF.PI / 180f;
    private const float MaxSlantCorrectionRad = 12f * MathF.PI / 180f;
    private const float ChangeThresholdSq = 0.04f; // 0.2 DIP squared

    private sealed class StrokeWork
    {
        public required InkStroke Source { get; init; }
        public required Vector2[] Positions { get; set; }
        public required Rect Bounds { get; set; }
        public required bool IsMicro { get; init; }
        public required float ArcLength { get; init; }
        public bool Changed { get; set; }
    }

    private sealed class GlyphCluster
    {
        public List<StrokeWork> Strokes { get; } = [];
        public Rect Bounds { get; set; } = Rect.Empty;
        public float BaselineY { get; set; }
        public bool HasBodyStroke { get; set; }
    }

    /// <summary>
    /// Refines a batch of strokes (e.g., a lasso selection). Returns a 1:1 list aligned with
    /// <paramref name="strokes"/>, or <c>null</c> when nothing meaningfully changed.
    /// </summary>
    public static List<InkStroke> RefineStrokes(IReadOnlyList<InkStroke> strokes, SmartScriptMode mode)
    {
        if (strokes is null || strokes.Count == 0 || mode == SmartScriptMode.Off) return null;
        return RefineStrokes(strokes, SmartScriptOptions.FromMode(mode));
    }

    // Internal overload avoids thread-static leaks by keeping core pure.
    public static List<InkStroke> RefineStrokes(IReadOnlyList<InkStroke> strokes, SmartScriptOptions options)
    {
        if (strokes is null || strokes.Count == 0 || options.Strength <= 0f) return null;
        var result = BuildRefined(strokes, options, out bool anyChanged);
        return anyChanged ? result : null;
    }

    /// <summary>
    /// Fast incremental online refinement for the newly committed stroke alongside recent
    /// same-line neighbor strokes. Returns only strokes whose geometry changed.
    /// </summary>
    public static Dictionary<InkStroke, InkStroke> RefineOnline(
        InkStroke latest,
        IReadOnlyList<InkStroke> recentLineCandidates,
        SmartScriptMode mode)
    {
        if (latest is null || mode == SmartScriptMode.Off || !IsHandwritingStroke(latest, out _))
            return null;

        var options = SmartScriptOptions.FromMode(mode);
        var scope = new List<InkStroke>(Math.Min(recentLineCandidates?.Count ?? 0, 24) + 1);
        var latestBounds = latest.Bounds;
        float padY = MathF.Max(28f, latestBounds.Height * 1.4f);
        float maxGapX = MathF.Max(180f, latestBounds.Height * 6f);

        if (recentLineCandidates is not null)
        {
            foreach (var candidate in recentLineCandidates)
            {
                if (candidate is null || ReferenceEquals(candidate, latest)) continue;
                if (!IsHandwritingStroke(candidate, out _)) continue;
                if (candidate.InkLayerIndex != latest.InkLayerIndex) continue;
                if (candidate.Attributes.EffectiveColor != latest.Attributes.EffectiveColor) continue;
                var b = candidate.Bounds;
                float dy = MathF.Abs(b.Center.Y - latestBounds.Center.Y);
                float dx = MathF.Max(0f, MathF.Max(b.Left - latestBounds.Right, latestBounds.Left - b.Right));
                if (dy <= padY && dx <= maxGapX)
                    scope.Add(candidate);
            }
        }
        scope.Add(latest);

        // Online mode avoids retroactively disturbing earlier words too strongly: only run
        // full baseline/slant harmonization when we have a compact active line.
        var onlineOptions = scope.Count <= 2
            ? options with { LevelBaseline = false, HarmonizeSlant = false, HarmonizeHeight = false, HarmonizeSpacing = false }
            : options;

        var refined = BuildRefined(scope, onlineOptions, out bool anyChanged);
        if (!anyChanged) return null;

        Dictionary<InkStroke, InkStroke> updates = null;
        for (int i = 0; i < scope.Count; i++)
        {
            if (ReferenceEquals(scope[i], refined[i])) continue;
            updates ??= new Dictionary<InkStroke, InkStroke>();
            updates[scope[i]] = refined[i];
        }
        return updates;
    }

    private static List<InkStroke> BuildRefined(IReadOnlyList<InkStroke> strokes, SmartScriptOptions options, out bool anyChanged)
    {
        anyChanged = false;
        float strength = Math.Clamp(options.Strength, 0f, 1f);
        var works = new List<StrokeWork>(strokes.Count);
        var output = new List<InkStroke>(strokes.Count);
        var workIndexByOutput = new int[strokes.Count];

        for (int i = 0; i < strokes.Count; i++)
        {
            var stroke = strokes[i];
            output.Add(stroke);
            workIndexByOutput[i] = -1;
            if (!IsHandwritingStroke(stroke, out bool isMicro)) continue;

            var raw = ExtractPositions(stroke);
            float arc = stroke.ArcLength();
            var refinedPos = isMicro ? raw : RefineStrokeGeometry(raw, stroke.Attributes.BaseWidth, strength);
            bool changed = !isMicro && HasMeaningfulDelta(raw, refinedPos);
            workIndexByOutput[i] = works.Count;
            works.Add(new StrokeWork
            {
                Source = stroke,
                Positions = refinedPos,
                Bounds = ComputeBounds(refinedPos, stroke.Attributes.BaseWidth),
                IsMicro = isMicro,
                ArcLength = arc,
                Changed = changed,
            });
        }

        if (works.Count >= 2 && (options.LevelBaseline || options.HarmonizeSlant || options.HarmonizeHeight || options.HarmonizeSpacing))
        {
            var lines = GroupLines(works);
            foreach (var line in lines)
                HarmonizeLine(line, options, strength);
        }

        for (int i = 0; i < strokes.Count; i++)
        {
            int wi = workIndexByOutput[i];
            if (wi < 0) continue;
            var work = works[wi];
            if (!work.Changed) continue;
            var rebuilt = RebuildStroke(work.Source, work.Positions, strength);
            output[i] = rebuilt;
            anyChanged = true;
        }
        return output;
    }

    public static bool IsHandwritingStroke(InkStroke stroke, out bool isMicro)
    {
        isMicro = false;
        if (stroke is null || stroke.Count == 0 || stroke.IsRecognizedShape
            || stroke.ShapeSource is not null || stroke.Attributes.IsHighlighter)
            return false;

        var bounds = stroke.Bounds;
        if (bounds.IsEmpty) return false;
        if (bounds.Height > 220f) return false;

        float arc = stroke.ArcLength();
        float chord = Vector2.Distance(stroke.Points[0].Position, stroke.Points[^1].Position);
        if (chord > 180f && arc > 0f && chord / arc > 0.96f)
            return false;

        float microThreshold = MathF.Max(8f, stroke.Attributes.BaseWidth * 2.5f);
        isMicro = stroke.Count < 4 || arc < microThreshold;
        return true;
    }

    /// <summary>
    /// Refines a single polyline using:
    /// 1) 7-pt cubic Savitzky-Golay filter (longhand),
    /// 2) sharp-corner-preserving RDP + Chaikin subdivision (PenGPTSwift),
    /// 3) centripetal Catmull-Rom arc-length resampling (pengpt),
    /// blended back toward the original curve by <paramref name="strength"/>.
    /// </summary>
    public static Vector2[] RefineStrokeGeometry(IReadOnlyList<Vector2> raw, float baseWidth, float strength)
    {
        int n = raw.Count;
        if (n < 4 || strength <= 0f)
        {
            var copy = new Vector2[n];
            for (int i = 0; i < n; i++) copy[i] = raw[i];
            return copy;
        }

        // 1. Savitzky-Golay denoising (window 7, poly order 3), clamping edges and pinning endpoints.
        var sg = ApplySavGol(raw);

        // 2. Deduplicate adjacent coinciding points.
        var unique = new List<Vector2>(n) { sg[0] };
        for (int i = 1; i < n; i++)
        {
            if (Vector2.DistanceSquared(sg[i], unique[^1]) > 1e-4f)
                unique.Add(sg[i]);
        }
        if (unique.Count < 3)
            return sg;

        // Compute adaptive RDP tolerance from bounding extent and base width.
        var bounds = ComputeBounds(sg, baseWidth);
        float scale = MathF.Max(bounds.Width, bounds.Height);
        float tolerance = Math.Clamp(scale * 0.045f, 0.8f, 3.2f);

        var corners = ReduceCorners(unique, tolerance);
        if (corners.Count < 3)
            return BlendByArcLength(raw, sg, strength);

        // Detect sharp corners (strokes/hooks/angles) so they stay crisp.
        var cuts = new List<int> { 0 };
        for (int i = 1; i < corners.Count - 1; i++)
        {
            if (IsSharp(corners[i] - corners[i - 1], corners[i + 1] - corners[i]))
                cuts.Add(i);
        }
        int lastIdx = corners.Count - 1;
        cuts.Add(lastIdx);

        bool closed = corners.Count > 4 && cuts.Count == 2
            && Vector2.Distance(corners[lastIdx], corners[0]) < tolerance * 2.5f
            && !IsSharp(corners[0] - corners[lastIdx - 1], corners[1] - corners[0]);

        var pieces = new List<Vector2[]>(cuts.Count);
        if (closed)
        {
            var ring = new Vector2[corners.Count - 1];
            for (int i = 0; i < ring.Length; i++) ring[i] = corners[i];
            pieces.Add(Chaikin(ring, closed: true, rounds: 3));
        }
        else
        {
            for (int c = 0; c < cuts.Count - 1; c++)
            {
                int start = cuts[c];
                int end = cuts[c + 1];
                int len = end - start + 1;
                var piece = new Vector2[len];
                for (int i = 0; i < len; i++) piece[i] = corners[start + i];
                pieces.Add(Chaikin(piece, closed: false, rounds: 3));
            }
        }

        // Flatten pieces and apply lightweight centripetal Catmull-Rom polish per piece.
        var smooth = new List<Vector2>(n * 2);
        for (int p = 0; p < pieces.Count; p++)
        {
            var dense = CentripetalCatmullRom(pieces[p], samplesPerSegment: 3);
            for (int i = p == 0 ? 0 : 1; i < dense.Length; i++)
                smooth.Add(dense[i]);
        }

        // Blend refined curve back toward raw at identical normalized arc-length positions.
        return BlendByArcLength(raw, smooth, strength);
    }

    private static Vector2[] ApplySavGol(IReadOnlyList<Vector2> raw)
    {
        int n = raw.Count;
        var outPts = new Vector2[n];
        if (n < 5)
        {
            for (int i = 0; i < n; i++) outPts[i] = raw[i];
            return outPts;
        }
        outPts[0] = raw[0];
        outPts[n - 1] = raw[n - 1];
        for (int i = 1; i < n - 1; i++)
        {
            Vector2 sum = Vector2.Zero;
            for (int k = -SavGolHalf; k <= SavGolHalf; k++)
            {
                int j = Math.Clamp(i + k, 0, n - 1);
                sum += raw[j] * SavGolKernel[k + SavGolHalf];
            }
            outPts[i] = sum;
        }
        return outPts;
    }

    private static List<Vector2> ReduceCorners(List<Vector2> points, float tolerance)
    {
        int n = points.Count;
        var keep = new bool[n];
        keep[0] = true;
        keep[n - 1] = true;

        var stack = new Stack<(int Start, int End)>();
        stack.Push((0, n - 1));
        while (stack.Count > 0)
        {
            var (start, end) = stack.Pop();
            if (end <= start + 1) continue;
            var axis = points[end] - points[start];
            float lenSq = axis.LengthSquared();
            int furthest = -1;
            float maxDist = tolerance;
            for (int i = start + 1; i < end; i++)
            {
                var offset = points[i] - points[start];
                float proj = lenSq > 1e-6f ? Math.Clamp(Vector2.Dot(offset, axis) / lenSq, 0f, 1f) : 0f;
                float dist = Vector2.Distance(offset, axis * proj);
                if (dist > maxDist)
                {
                    maxDist = dist;
                    furthest = i;
                }
            }
            if (furthest >= 0)
            {
                keep[furthest] = true;
                stack.Push((start, furthest));
                stack.Push((furthest, end));
            }
        }

        var result = new List<Vector2>();
        for (int i = 0; i < n; i++)
            if (keep[i]) result.Add(points[i]);
        return result;
    }

    private static Vector2[] Chaikin(Vector2[] points, bool closed, int rounds)
    {
        var curve = points;
        for (int r = 0; r < rounds && curve.Length > 2; r++)
        {
            int edges = closed ? curve.Length : curve.Length - 1;
            var next = new Vector2[edges * 2];
            int idx = 0;
            for (int i = 0; i < edges; i++)
            {
                var a = curve[i];
                var b = curve[(i + 1) % curve.Length];
                next[idx++] = a * 0.75f + b * 0.25f;
                next[idx++] = a * 0.25f + b * 0.75f;
            }
            if (!closed)
            {
                next[0] = curve[0];
                next[^1] = curve[^1];
            }
            curve = next;
        }
        if (closed && curve.Length > 0)
        {
            var closedCurve = new Vector2[curve.Length + 1];
            Array.Copy(curve, closedCurve, curve.Length);
            closedCurve[^1] = curve[0];
            return closedCurve;
        }
        return curve;
    }

    private static Vector2[] CentripetalCatmullRom(Vector2[] points, int samplesPerSegment)
    {
        int n = points.Length;
        if (n < 3 || samplesPerSegment <= 1) return points;
        var outPts = new List<Vector2>((n - 1) * samplesPerSegment + 1) { points[0] };
        for (int i = 0; i < n - 1; i++)
        {
            var p1 = points[i];
            var p2 = points[i + 1];
            var p0 = i > 0 ? points[i - 1] : 2f * p1 - p2;
            var p3 = i + 2 < n ? points[i + 2] : 2f * p2 - p1;

            float d01 = MathF.Sqrt(MathF.Max(1e-6f, Vector2.Distance(p0, p1)));
            float d12 = MathF.Sqrt(MathF.Max(1e-6f, Vector2.Distance(p1, p2)));
            float d23 = MathF.Sqrt(MathF.Max(1e-6f, Vector2.Distance(p2, p3)));

            float t0 = 0f;
            float t1 = t0 + d01;
            float t2 = t1 + d12;
            float t3 = t2 + d23;

            for (int s = 1; s <= samplesPerSegment; s++)
            {
                float t = t1 + (t2 - t1) * (s / (float)samplesPerSegment);
                var a1 = LerpSafe(p0, p1, t0, t1, t);
                var a2 = LerpSafe(p1, p2, t1, t2, t);
                var a3 = LerpSafe(p2, p3, t2, t3, t);
                var b1 = LerpSafe(a1, a2, t0, t2, t);
                var b2 = LerpSafe(a2, a3, t1, t3, t);
                var c = LerpSafe(b1, b2, t1, t2, t);
                outPts.Add(c);
            }
        }
        return outPts.ToArray();
    }

    private static Vector2 LerpSafe(Vector2 a, Vector2 b, float ta, float tb, float t)
    {
        float span = tb - ta;
        if (span < 1e-6f) return a;
        return a * ((tb - t) / span) + b * ((t - ta) / span);
    }

    private static Vector2[] BlendByArcLength(IReadOnlyList<Vector2> raw, IReadOnlyList<Vector2> refined, float strength)
    {
        int n = raw.Count;
        var rawArc = CumulativeLengths(raw);
        var refArc = CumulativeLengths(refined);
        float rawTotal = rawArc[^1];
        float refTotal = refArc[^1];
        if (rawTotal < 1e-4f || refTotal < 1e-4f)
        {
            var copy = new Vector2[n];
            for (int i = 0; i < n; i++) copy[i] = raw[i];
            return copy;
        }

        var result = new Vector2[n];
        result[0] = raw[0];
        result[n - 1] = raw[n - 1];
        int cursor = 0;
        for (int i = 1; i < n - 1; i++)
        {
            float target = (rawArc[i] / rawTotal) * refTotal;
            while (cursor < refined.Count - 2 && refArc[cursor + 1] < target) cursor++;
            float span = refArc[cursor + 1] - refArc[cursor];
            float frac = span > 1e-6f ? Math.Clamp((target - refArc[cursor]) / span, 0f, 1f) : 0f;
            var smoothPt = Vector2.Lerp(refined[cursor], refined[cursor + 1], frac);
            result[i] = Vector2.Lerp(raw[i], smoothPt, strength);
        }
        return result;
    }

    private static bool IsSharp(Vector2 a, Vector2 b)
    {
        float denom = a.Length() * b.Length();
        if (denom < 1e-6f) return false;
        return Vector2.Dot(a, b) <= -0.45f * denom;
    }

    private static List<List<StrokeWork>> GroupLines(List<StrokeWork> works)
    {
        var heights = works.Where(w => !w.IsMicro && w.Bounds.Height > 2f).Select(w => w.Bounds.Height).OrderBy(h => h).ToList();
        float medianHeight = heights.Count > 0 ? heights[heights.Count / 2] : 28f;
        float lineBand = MathF.Max(18f, medianHeight * 0.72f);

        var sorted = works.OrderBy(w => w.Bounds.Center.Y).ThenBy(w => w.Bounds.Left).ToList();
        var lines = new List<List<StrokeWork>>();
        var lineCenters = new List<float>();

        foreach (var work in sorted)
        {
            float cy = work.Bounds.Center.Y;
            int bestLine = -1;
            float bestDiff = lineBand;
            for (int i = 0; i < lines.Count; i++)
            {
                float diff = MathF.Abs(cy - lineCenters[i]);
                if (diff <= bestDiff)
                {
                    bestDiff = diff;
                    bestLine = i;
                }
            }
            if (bestLine < 0)
            {
                lines.Add([work]);
                lineCenters.Add(cy);
            }
            else
            {
                lines[bestLine].Add(work);
                float count = lines[bestLine].Count;
                lineCenters[bestLine] = lineCenters[bestLine] * ((count - 1f) / count) + cy / count;
            }
        }

        foreach (var line in lines)
            line.Sort((a, b) => a.Bounds.Left.CompareTo(b.Bounds.Left));
        return lines;
    }

    private static void HarmonizeLine(List<StrokeWork> line, SmartScriptOptions options, float strength)
    {
        if (line.Count < 2) return;
        var bodyHeights = line.Where(w => !w.IsMicro && w.Bounds.Height > 2f)
            .Select(w => w.Bounds.Height).OrderBy(h => h).ToList();
        float medianHeight = bodyHeights.Count > 0 ? bodyHeights[bodyHeights.Count / 2] : 28f;
        if (medianHeight < 6f) return;

        var clusters = ClusterGlyphs(line, medianHeight);
        if (clusters.Count == 0) return;

        var bodyClusters = clusters.Where(c => c.HasBodyStroke).ToList();
        if (bodyClusters.Count == 0) return;

        // Compute line bounds & centroid for transforms.
        var lineBounds = bodyClusters.Aggregate(Rect.Empty, (acc, c) => acc.Union(c.Bounds));
        var linePivot = lineBounds.Center;

        // 1. Robust trimmed least-squares baseline leveling.
        float lineWidth = lineBounds.Width;
        if (options.LevelBaseline && (bodyClusters.Count >= 3 || lineWidth > medianHeight * 2.2f))
        {
            var samples = bodyClusters.Select(c => new Vector2(c.Bounds.Center.X, c.BaselineY)).ToList();
            if (TryFitTrimmedLine(samples, out float slope, out float intercept))
            {
                float angle = MathF.Atan(slope);
                if (MathF.Abs(angle) > 0.008f && MathF.Abs(angle) <= MaxBaselineAngleRad)
                {
                    float rotation = -angle * strength;
                    var rot = Matrix3x2.CreateRotation(rotation, linePivot);
                    ApplyLineTransform(clusters, rot);
                    lineBounds = bodyClusters.Aggregate(Rect.Empty, (acc, c) => acc.Union(c.Bounds));
                }
            }
        }

        // 2. Slant harmonization: align outlier glyph slants toward length-weighted median.
        if (options.HarmonizeSlant && bodyClusters.Count >= 2)
        {
            var slants = new List<(GlyphCluster Cluster, float Angle)>();
            var weighted = new List<(float Angle, float Weight)>();
            foreach (var c in bodyClusters)
            {
                if (EstimateClusterSlant(c, out float angle, out float weight))
                {
                    slants.Add((c, angle));
                    weighted.Add((angle, weight));
                }
            }
            if (weighted.Count >= 2)
            {
                float targetSlant = WeightedMedian(weighted);
                foreach (var (cluster, angle) in slants)
                {
                    float delta = Math.Clamp((targetSlant - angle) * 0.65f * strength, -MaxSlantCorrectionRad * strength, MaxSlantCorrectionRad * strength);
                    if (MathF.Abs(delta) < 0.025f) continue;
                    float shearX = -MathF.Tan(delta);
                    var pivot = new Vector2(cluster.Bounds.Center.X, cluster.BaselineY);
                    var shear = Matrix3x2.CreateTranslation(-pivot)
                        * new Matrix3x2(1f, 0f, shearX, 1f, 0f, 0f)
                        * Matrix3x2.CreateTranslation(pivot);
                    ApplyClusterTransform(cluster, shear);
                }
            }
        }

        // 3. Gentle baseline snapping and outlier height harmonization.
        var baselines = bodyClusters.Select(c => c.BaselineY).OrderBy(y => y).ToList();
        float targetBaseline = baselines[baselines.Count / 2];

        foreach (var cluster in bodyClusters)
        {
            float dy = 0f;
            if (options.LevelBaseline)
            {
                float offset = targetBaseline - cluster.BaselineY;
                if (MathF.Abs(offset) > 0.5f && MathF.Abs(offset) <= medianHeight * 0.55f)
                    dy = offset * 0.65f * strength;
            }

            float scale = 1f;
            if (options.HarmonizeHeight && bodyClusters.Count >= 3 && cluster.Bounds.Height > 4f)
            {
                float ratio = cluster.Bounds.Height / medianHeight;
                if (ratio < 0.75f || ratio > 1.25f)
                {
                    float desired = Math.Clamp(MathF.Pow(1f / ratio, 0.5f * strength), 0.82f, 1.22f);
                    if (MathF.Abs(desired - 1f) > 0.03f) scale = desired;
                }
            }

            if (dy != 0f || scale != 1f)
            {
                var pivot = new Vector2(cluster.Bounds.Center.X, cluster.BaselineY);
                var transform = Matrix3x2.CreateTranslation(-pivot)
                    * Matrix3x2.CreateScale(scale)
                    * Matrix3x2.CreateTranslation(pivot.X, pivot.Y + dy);
                ApplyClusterTransform(cluster, transform);
            }
        }

        // 4. Minimal collision/spacing nudging between adjacent body clusters.
        if (options.HarmonizeSpacing && bodyClusters.Count >= 2)
        {
            bodyClusters.Sort((a, b) => a.Bounds.Left.CompareTo(b.Bounds.Left));
            float minGap = MathF.Max(2f, medianHeight * 0.10f);
            float maxGap = medianHeight * 1.4f;
            float cursorRight = bodyClusters[0].Bounds.Right;
            for (int i = 1; i < bodyClusters.Count; i++)
            {
                var c = bodyClusters[i];
                float gap = c.Bounds.Left - cursorRight;
                float shiftX = 0f;
                if (gap < -medianHeight * 0.12f)
                {
                    // Mild accidental overlap: nudge gently apart without jumping across words.
                    shiftX = MathF.Min(medianHeight * 0.25f, (minGap - gap) * 0.45f * strength);
                }
                else if (gap > minGap * 2.2f && gap < maxGap * 0.5f)
                {
                    // Slightly tighten jittery intra-word gaps.
                    float targetGap = medianHeight * 0.20f;
                    shiftX = (targetGap - gap) * 0.25f * strength;
                }
                if (MathF.Abs(shiftX) >= 0.4f)
                    ApplyClusterTransform(c, Matrix3x2.CreateTranslation(shiftX, 0f));
                cursorRight = MathF.Max(cursorRight, c.Bounds.Right);
            }
        }
    }

    private static List<GlyphCluster> ClusterGlyphs(List<StrokeWork> line, float medianHeight)
    {
        float mergeGap = medianHeight * 0.22f;
        var clusters = new List<GlyphCluster>();
        var micros = new List<StrokeWork>();

        foreach (var work in line)
        {
            if (work.IsMicro)
            {
                micros.Add(work);
                continue;
            }
            if (clusters.Count > 0 && work.Bounds.Left <= clusters[^1].Bounds.Right + mergeGap)
            {
                var c = clusters[^1];
                c.Strokes.Add(work);
                c.Bounds = c.Bounds.Union(work.Bounds);
                c.HasBodyStroke = true;
            }
            else
            {
                clusters.Add(new GlyphCluster
                {
                    Bounds = work.Bounds,
                    HasBodyStroke = true,
                });
                clusters[^1].Strokes.Add(work);
            }
        }

        // Attach micro strokes (dots, punctuation) to their nearest body cluster so they move rigidly together.
        foreach (var micro in micros)
        {
            if (clusters.Count == 0)
            {
                var standalone = new GlyphCluster { Bounds = micro.Bounds, HasBodyStroke = false };
                standalone.Strokes.Add(micro);
                clusters.Add(standalone);
                continue;
            }
            float mx = micro.Bounds.Center.X;
            int nearest = 0;
            float bestDist = float.MaxValue;
            for (int i = 0; i < clusters.Count; i++)
            {
                var b = clusters[i].Bounds;
                float dist = mx < b.Left ? b.Left - mx : mx > b.Right ? mx - b.Right : 0f;
                if (dist < bestDist)
                {
                    bestDist = dist;
                    nearest = i;
                }
            }
            clusters[nearest].Strokes.Add(micro);
            clusters[nearest].Bounds = clusters[nearest].Bounds.Union(micro.Bounds);
        }

        foreach (var cluster in clusters)
            UpdateClusterMetrics(cluster);
        return clusters;
    }

    private static void UpdateClusterMetrics(GlyphCluster cluster)
    {
        var bounds = Rect.Empty;
        var ys = new List<float>();
        foreach (var work in cluster.Strokes)
        {
            bounds = bounds.Union(work.Bounds);
            if (!work.IsMicro || !cluster.HasBodyStroke)
            {
                foreach (var p in work.Positions) ys.Add(p.Y);
            }
        }
        cluster.Bounds = bounds;
        if (ys.Count == 0)
        {
            cluster.BaselineY = bounds.Bottom;
            return;
        }
        ys.Sort();
        int idx = Math.Clamp((int)MathF.Floor((ys.Count - 1) * 0.92f), 0, ys.Count - 1);
        cluster.BaselineY = ys[idx];
    }

    private static bool TryFitTrimmedLine(List<Vector2> samples, out float slope, out float intercept)
    {
        slope = 0f;
        intercept = 0f;
        if (samples.Count < 2) return false;
        if (!TryLeastSquares(samples, out slope, out intercept)) return false;
        if (samples.Count < 5) return true;

        // Trim the 20% largest residuals once to ignore ascenders/descenders/punctuation outliers.
        float fittedSlope = slope, fittedIntercept = intercept;
        var residuals = samples.Select(p => MathF.Abs(p.Y - (fittedSlope * p.X + fittedIntercept))).OrderBy(r => r).ToList();
        float cutoff = MathF.Max(4f, residuals[(int)(residuals.Count * 0.8f)]);
        var inliers = samples.Where(p => MathF.Abs(p.Y - (fittedSlope * p.X + fittedIntercept)) <= cutoff).ToList();
        return inliers.Count >= 2 ? TryLeastSquares(inliers, out slope, out intercept) : true;
    }

    private static bool TryLeastSquares(List<Vector2> samples, out float slope, out float intercept)
    {
        double sx = 0, sy = 0, sxx = 0, sxy = 0;
        int n = samples.Count;
        foreach (var p in samples)
        {
            sx += p.X;
            sy += p.Y;
            sxx += (double)p.X * p.X;
            sxy += (double)p.X * p.Y;
        }
        double denom = n * sxx - sx * sx;
        if (Math.Abs(denom) < 1e-6)
        {
            slope = 0f;
            intercept = (float)(sy / n);
            return false;
        }
        slope = (float)((n * sxy - sx * sy) / denom);
        intercept = (float)((sy - slope * sx) / n);
        return float.IsFinite(slope) && float.IsFinite(intercept);
    }

    private static bool EstimateClusterSlant(GlyphCluster cluster, out float angle, out float totalWeight)
    {
        var weighted = new List<(float Angle, float Weight)>();
        totalWeight = 0f;
        foreach (var work in cluster.Strokes)
        {
            if (work.IsMicro) continue;
            var pts = work.Positions;
            for (int i = 1; i < pts.Length; i++)
            {
                var d = pts[i] - pts[i - 1];
                float len = d.Length();
                if (len < 2f) continue;
                // Measure slant relative to vertical axis (positive = leaning right).
                if (d.Y < 0f) d = -d;
                float a = MathF.Atan2(d.X, d.Y);
                if (MathF.Abs(a) <= MaxSlantAngleRad)
                {
                    weighted.Add((a, len));
                    totalWeight += len;
                }
            }
        }
        if (weighted.Count == 0 || totalWeight < 6f)
        {
            angle = 0f;
            return false;
        }
        angle = WeightedMedian(weighted);
        return true;
    }

    private static float WeightedMedian(List<(float Angle, float Weight)> items)
    {
        items.Sort((a, b) => a.Angle.CompareTo(b.Angle));
        float total = 0f;
        foreach (var item in items) total += item.Weight;
        float half = total * 0.5f;
        float acc = 0f;
        foreach (var item in items)
        {
            acc += item.Weight;
            if (acc >= half) return item.Angle;
        }
        return items[^1].Angle;
    }

    private static void ApplyLineTransform(List<GlyphCluster> clusters, Matrix3x2 transform)
    {
        foreach (var cluster in clusters)
            ApplyClusterTransform(cluster, transform);
    }

    private static void ApplyClusterTransform(GlyphCluster cluster, Matrix3x2 transform)
    {
        foreach (var work in cluster.Strokes)
        {
            var pts = work.Positions;
            for (int i = 0; i < pts.Length; i++)
                pts[i] = Vector2.Transform(pts[i], transform);
            work.Bounds = ComputeBounds(pts, work.Source.Attributes.BaseWidth);
            work.Changed = true;
        }
        UpdateClusterMetrics(cluster);
    }

    private static InkStroke RebuildStroke(InkStroke source, Vector2[] refinedPositions, float strength)
    {
        var copy = new InkStroke(source.Attributes.Clone())
        {
            Id = source.Id,
            InkLayerIndex = source.InkLayerIndex,
            LayerOrder = source.LayerOrder,
            IsRecognizedShape = source.IsRecognizedShape,
            ShapeSource = source.ShapeSource,
        };

        int n = source.Count;
        var points = new InkPoint[n];
        bool modulateSpeed = !source.UsesHardwarePressure && source.Attributes.TaperKind != TaperKind.None
            && source.Attributes.PressureCurve != PressureCurve.Const && n >= 4;
        float[] speedScale = modulateSpeed ? ComputeSpeedWidthScale(refinedPositions, strength) : null;

        for (int i = 0; i < n; i++)
        {
            var orig = source.Points[i];
            var pos = refinedPositions[i];
            float width = speedScale is not null ? MathF.Max(0.25f, orig.Width * speedScale[i]) : orig.Width;
            points[i] = new InkPoint(pos.X, pos.Y, orig.Pressure, width, orig.TimeMs, orig.HasPressure, orig.TiltX, orig.TiltY);
        }
        copy.RestorePoints(points);
        copy.Complete();
        return copy;
    }

    private static float[] ComputeSpeedWidthScale(Vector2[] points, float strength)
    {
        // Inspired by longhand Ribbon/Polish: subtle thinning on fast segments, pooling on slow corners.
        int n = points.Length;
        var segLen = new float[n];
        for (int i = 0; i < n; i++)
        {
            var a = points[i == 0 ? 0 : i - 1];
            var b = points[i == 0 ? 1 : i];
            segLen[i] = Vector2.Distance(a, b);
        }
        var sorted = segLen.Where(l => l > 0.1f).OrderBy(l => l).ToArray();
        if (sorted.Length == 0) return null;
        float refSpeed = MathF.Max(0.5f, sorted[sorted.Length / 2]);

        var scale = new float[n];
        float factor = 0.18f * strength;
        for (int i = 0; i < n; i++)
        {
            int start = Math.Max(0, i - 2);
            int end = Math.Min(n - 1, i + 2);
            float sum = 0f;
            for (int j = start; j <= end; j++) sum += segLen[j];
            float avg = sum / (end - start + 1);
            float norm = Math.Clamp((refSpeed - avg) / (refSpeed * 1.5f), -1f, 1f);
            scale[i] = 1f + norm * factor;
        }
        return scale;
    }

    private static Vector2[] ExtractPositions(InkStroke stroke)
    {
        int n = stroke.Count;
        var pts = new Vector2[n];
        for (int i = 0; i < n; i++) pts[i] = stroke.Points[i].Position;
        return pts;
    }

    private static float[] CumulativeLengths(IReadOnlyList<Vector2> pts)
    {
        var cum = new float[pts.Count];
        for (int i = 1; i < pts.Count; i++)
            cum[i] = cum[i - 1] + Vector2.Distance(pts[i - 1], pts[i]);
        return cum;
    }

    private static Rect ComputeBounds(Vector2[] pts, float baseWidth)
    {
        if (pts.Length == 0) return Rect.Empty;
        float minX = pts[0].X, maxX = pts[0].X, minY = pts[0].Y, maxY = pts[0].Y;
        for (int i = 1; i < pts.Length; i++)
        {
            var p = pts[i];
            if (p.X < minX) minX = p.X;
            if (p.X > maxX) maxX = p.X;
            if (p.Y < minY) minY = p.Y;
            if (p.Y > maxY) maxY = p.Y;
        }
        float pad = MathF.Max(0.5f, baseWidth * 0.5f);
        return Rect.FromLTRB(minX - pad, minY - pad, maxX + pad, maxY + pad);
    }

    private static bool HasMeaningfulDelta(Vector2[] raw, Vector2[] refined)
    {
        if (raw.Length != refined.Length) return true;
        for (int i = 0; i < raw.Length; i++)
            if (Vector2.DistanceSquared(raw[i], refined[i]) > ChangeThresholdSq)
                return true;
        return false;
    }
}
