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

/// <summary>Font-inspired calligraphic beautification styles for Smart Script handwriting.</summary>
public enum SmartScriptStyle
{
    Natural = 0,
    Print = 1,
    Running = 2,
    SoftBrush = 3,
    Rounded = 4,
}

public readonly record struct SmartScriptOptions(
    float Strength,
    bool LevelBaseline,
    bool HarmonizeSlant,
    bool HarmonizeHeight,
    bool HarmonizeSpacing,
    float CharacterSpacing = 1f,
    float LineSpacing = 1f,
    bool StraightenStrokes = true,
    bool OptimizeCjk = true,
    SmartScriptStyle Style = SmartScriptStyle.Natural)
{
    public static SmartScriptOptions FromMode(SmartScriptMode mode) => mode switch
    {
        SmartScriptMode.Subtle => new(0.40f, LevelBaseline: true, HarmonizeSlant: false, HarmonizeHeight: false, HarmonizeSpacing: false),
        SmartScriptMode.Balanced => new(0.68f, LevelBaseline: true, HarmonizeSlant: true, HarmonizeHeight: true, HarmonizeSpacing: true),
        SmartScriptMode.Strong => new(0.90f, LevelBaseline: true, HarmonizeSlant: true, HarmonizeHeight: true, HarmonizeSpacing: true),
        _ => new(0f, false, false, false, false),
    };

    public static SmartScriptOptions FromSettings(
        SmartScriptMode mode,
        float characterSpacing,
        float lineSpacing,
        bool straightenStrokes,
        bool alignLines,
        bool optimizeCjk = true,
        SmartScriptStyle style = SmartScriptStyle.Natural)
    {
        var baseOptions = FromMode(mode);
        float cs = float.IsFinite(characterSpacing) ? Math.Clamp(characterSpacing, 0.6f, 1.8f) : 1f;
        float ls = float.IsFinite(lineSpacing) ? Math.Clamp(lineSpacing, 0.8f, 2.0f) : 1f;
        return baseOptions with
        {
            LevelBaseline = baseOptions.LevelBaseline && alignLines,
            CharacterSpacing = cs,
            LineSpacing = ls,
            StraightenStrokes = straightenStrokes,
            OptimizeCjk = optimizeCjk,
            Style = Enum.IsDefined(style) ? style : SmartScriptStyle.Natural,
        };
    }
}

/// <summary>
/// Pure C# online vector handwriting beautification engine (inspired by Apple Smart Script),
/// combining:
/// <list type="bullet">
/// <item>7-point cubic Savitzky-Golay denoising and speed-based width polish from <c>tmarkovski/longhand</c>.</item>
/// <item>Sharp-corner-preserving RDP + Chaikin subdivision from <c>qiyangdev/PenGPTSwift</c>.</item>
/// <item>Centripetal Catmull-Rom resampling and core-band/baseline leveling from <c>greydanus/pengpt</c>.</item>
/// <item>CJK square-character centering, left-right radical clustering, right-angle corner protection,
/// horizontal/vertical straightening, and fine character/line spacing controls.</item>
/// </list>
/// </summary>
public static class SmartScriptEngine
{
    private static readonly float[] SavGolKernel = [-2f / 21f, 3f / 21f, 6f / 21f, 7f / 21f, 6f / 21f, 3f / 21f, -2f / 21f];
    private const int SavGolHalf = 3;
    private const float MaxBaselineAngleRad = 15f * MathF.PI / 180f;
    private const float MaxSlantAngleRad = 32f * MathF.PI / 180f;
    private const float MaxSlantCorrectionRad = 12f * MathF.PI / 180f;
    private const float AxisStraightenAngleRad = 12f * MathF.PI / 180f;
    private const float DegToRad = MathF.PI / 180f;
    private const float ChangeThresholdSq = 0.04f; // 0.2 DIP squared
    private const float NeighborChangeThresholdSq = 0.36f; // 0.6 DIP squared

    private enum CalligraphyStrokeKind
    {
        Horizontal,
        Vertical,
        PieSweep,
        NaPress,
        Fold,
        Curved,
    }

    private readonly record struct StyleProfile(
        float HorizontalLiftRad,
        float? TargetLatinSlantRad,
        bool RoundCorners,
        float SquareAspectPull,
        float TightenCenter,
        float ParallelStrokeAlign,
        float RadicalBalancePull,
        float SpacingMultiplier,
        float BaselineGain,
        float HeightHarmonizeGain,
        bool UseCustomWidth,
        float EntryWeight,
        float CornerWeight,
        float MidWeight,
        float ExitTaper,
        float VerticalBoost,
        float HorizontalSlim,
        float UniformPull,
        float MinScale,
        float MaxScale);

    private static StyleProfile GetStyleProfile(SmartScriptStyle style) => style switch
    {
        SmartScriptStyle.Print => new(
            HorizontalLiftRad: -2.8f * DegToRad,
            TargetLatinSlantRad: 0f,
            RoundCorners: false,
            SquareAspectPull: 0.38f,
            TightenCenter: 0f,
            ParallelStrokeAlign: 0.72f,
            RadicalBalancePull: 0.45f,
            SpacingMultiplier: 1.02f,
            BaselineGain: 0.82f,
            HeightHarmonizeGain: 0.72f,
            UseCustomWidth: true,
            EntryWeight: 0.14f,
            CornerWeight: 0.22f,
            MidWeight: -0.05f,
            ExitTaper: -0.28f,
            VerticalBoost: 0.10f,
            HorizontalSlim: -0.07f,
            UniformPull: 0f,
            MinScale: 0.72f,
            MaxScale: 1.24f),
        SmartScriptStyle.Running => new(
            HorizontalLiftRad: -4.5f * DegToRad,
            TargetLatinSlantRad: 5.5f * DegToRad,
            RoundCorners: false,
            SquareAspectPull: 0.18f,
            TightenCenter: 0f,
            ParallelStrokeAlign: 0.45f,
            RadicalBalancePull: 0.28f,
            SpacingMultiplier: 0.94f,
            BaselineGain: 0.58f,
            HeightHarmonizeGain: 0.55f,
            UseCustomWidth: true,
            EntryWeight: 0.10f,
            CornerWeight: 0.20f,
            MidWeight: -0.08f,
            ExitTaper: -0.38f,
            VerticalBoost: 0.12f,
            HorizontalSlim: -0.09f,
            UniformPull: 0f,
            MinScale: 0.62f,
            MaxScale: 1.28f),
        SmartScriptStyle.SoftBrush => new(
            HorizontalLiftRad: -3.5f * DegToRad,
            TargetLatinSlantRad: null,
            RoundCorners: false,
            SquareAspectPull: 0.22f,
            TightenCenter: 0.10f,
            ParallelStrokeAlign: 0.55f,
            RadicalBalancePull: 0.38f,
            SpacingMultiplier: 1.04f,
            BaselineGain: 0.62f,
            HeightHarmonizeGain: 0.58f,
            UseCustomWidth: true,
            EntryWeight: 0.24f,
            CornerWeight: 0.32f,
            MidWeight: -0.10f,
            ExitTaper: -0.46f,
            VerticalBoost: 0.22f,
            HorizontalSlim: -0.12f,
            UniformPull: 0f,
            MinScale: 0.54f,
            MaxScale: 1.38f),
        SmartScriptStyle.Rounded => new(
            HorizontalLiftRad: 0f,
            TargetLatinSlantRad: 0f,
            RoundCorners: true,
            SquareAspectPull: 0.32f,
            TightenCenter: 0f,
            ParallelStrokeAlign: 0.35f,
            RadicalBalancePull: 0.35f,
            SpacingMultiplier: 1.07f,
            BaselineGain: 0.78f,
            HeightHarmonizeGain: 0.68f,
            UseCustomWidth: true,
            EntryWeight: 0.03f,
            CornerWeight: 0.02f,
            MidWeight: 0f,
            ExitTaper: -0.06f,
            VerticalBoost: 0f,
            HorizontalSlim: 0f,
            UniformPull: 0.72f,
            MinScale: 0.88f,
            MaxScale: 1.08f),
        _ => new(
            HorizontalLiftRad: 0f,
            TargetLatinSlantRad: null,
            RoundCorners: false,
            SquareAspectPull: 0f,
            TightenCenter: 0f,
            ParallelStrokeAlign: 0f,
            RadicalBalancePull: 0f,
            SpacingMultiplier: 1f,
            BaselineGain: 0.65f,
            HeightHarmonizeGain: 0.50f,
            UseCustomWidth: false,
            EntryWeight: 0f,
            CornerWeight: 0f,
            MidWeight: 0f,
            ExitTaper: 0f,
            VerticalBoost: 0f,
            HorizontalSlim: 0f,
            UniformPull: 0f,
            MinScale: 0.74f,
            MaxScale: 1.18f),
    };

    private sealed class StrokeWork
    {
        public required InkStroke Source { get; init; }
        public required Vector2[] Positions { get; set; }
        public required Rect Bounds { get; set; }
        public required bool IsMicro { get; init; }
        public required float ArcLength { get; init; }
        public bool Changed { get; set; }
    }

    private enum ClusterScript
    {
        Latin,
        Cjk,
        Punctuation,
    }

    private sealed class GlyphCluster
    {
        public List<StrokeWork> Strokes { get; } = [];
        public Rect Bounds { get; set; } = Rect.Empty;
        public float BaselineY { get; set; }
        public float InkCentroidY { get; set; }
        public float HvRatio { get; set; }
        public ClusterScript Script { get; set; } = ClusterScript.Latin;
        public bool HasBodyStroke { get; set; }
        public bool IsFlatHorizontal { get; set; }
        public bool IsNarrowVertical { get; set; }
        public bool IsNarrowStem { get; set; }
        public bool IsAscender { get; set; }
        public bool IsDescender { get; set; }
        public bool IsCjkCluster { get; set; }
    }

    private sealed class LineLayout
    {
        public List<StrokeWork> Strokes { get; }
        public List<GlyphCluster> Clusters { get; set; } = [];
        public List<GlyphCluster> BodyClusters { get; set; } = [];
        public List<GlyphCluster> LayoutClusters { get; set; } = [];
        public Rect Bounds { get; set; } = Rect.Empty;
        public float CellSize { get; set; }
        public float MedianHeight { get; set; }
        public float XHeight { get; set; }
        public float BaselineY { get; set; }
        public float VisualCenterY { get; set; }
        public bool HasCjk { get; set; }
        public bool IsCjk { get; set; }

        public LineLayout(List<StrokeWork> strokes) => Strokes = strokes;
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

    public static List<InkStroke> RefineStrokes(IReadOnlyList<InkStroke> strokes, SmartScriptOptions options)
    {
        if (strokes is null || strokes.Count == 0 || options.Strength <= 0f) return null;
        var result = BuildRefined(strokes, options, out bool anyChanged);
        return anyChanged ? result : null;
    }

    /// <summary>
    /// Adjusts only character and/or line spacing on the supplied handwriting strokes without
    /// altering individual stroke geometry or re-smoothing points.
    /// </summary>
    public static List<InkStroke> AdjustSpacing(
        IReadOnlyList<InkStroke> strokes,
        float? characterSpacingMultiplier = null,
        float? lineSpacingMultiplier = null,
        bool optimizeCjk = true)
    {
        if (strokes is null || strokes.Count == 0) return null;
        if (!characterSpacingMultiplier.HasValue && !lineSpacingMultiplier.HasValue) return null;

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
            workIndexByOutput[i] = works.Count;
            works.Add(new StrokeWork
            {
                Source = stroke,
                Positions = raw,
                Bounds = ComputeBounds(raw, stroke.Attributes.BaseWidth),
                IsMicro = isMicro,
                ArcLength = stroke.ArcLength(),
            });
        }

        if (works.Count < 2) return null;

        var lines = GroupLines(works, optimizeCjk);
        foreach (var line in lines)
        {
            ComputeLineMetrics(line, optimizeCjk);
            PopulateLineClusters(line, optimizeCjk);
            UpdateLineBounds(line);
        }

        if (characterSpacingMultiplier is float charMult && float.IsFinite(charMult))
        {
            float clamped = Math.Clamp(charMult, 0.6f, 1.8f);
            foreach (var line in lines)
                ApplySpacingAdjustmentToLine(line, clamped);
        }

        if (lineSpacingMultiplier is float lineMult && float.IsFinite(lineMult) && lines.Count >= 2)
        {
            float clamped = Math.Clamp(lineMult, 0.8f, 2.0f);
            bool resetToStandard = MathF.Abs(clamped - 1f) < 0.005f;
            ApplyLineSpacingAdjustment(lines, clamped, resetToStandard);
        }

        bool anyChanged = false;
        for (int i = 0; i < strokes.Count; i++)
        {
            int wi = workIndexByOutput[i];
            if (wi < 0) continue;
            var work = works[wi];
            if (!work.Changed) continue;
            output[i] = RebuildStroke(work.Source, work.Positions, strength: 0f, preserveOriginalWidths: true);
            anyChanged = true;
        }
        return anyChanged ? output : null;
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
        if (mode == SmartScriptMode.Off) return null;
        return RefineOnline(latest, recentLineCandidates, SmartScriptOptions.FromMode(mode));
    }

    public static Dictionary<InkStroke, InkStroke> RefineOnline(
        InkStroke latest,
        IReadOnlyList<InkStroke> recentLineCandidates,
        SmartScriptOptions options)
    {
        if (latest is null || options.Strength <= 0f || !IsHandwritingStroke(latest, out _))
            return null;

        var scope = new List<InkStroke>(Math.Min(recentLineCandidates?.Count ?? 0, 36) + 1);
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

        var onlineOptions = scope.Count <= 2
            ? options with { LevelBaseline = false, HarmonizeSlant = false, HarmonizeHeight = false, HarmonizeSpacing = false }
            : options;

        var refined = BuildRefined(scope, onlineOptions, out bool anyChanged);
        if (!anyChanged) return null;

        Dictionary<InkStroke, InkStroke> updates = null;
        for (int i = 0; i < scope.Count; i++)
        {
            if (ReferenceEquals(scope[i], refined[i])) continue;
            bool isLatest = ReferenceEquals(scope[i], latest);
            if (!isLatest && !HasShiftAbove(scope[i], refined[i], NeighborChangeThresholdSq)) continue;
            updates ??= new Dictionary<InkStroke, InkStroke>();
            updates[scope[i]] = refined[i];
        }
        return updates;
    }

    private static List<InkStroke> BuildRefined(IReadOnlyList<InkStroke> strokes, SmartScriptOptions options, out bool anyChanged)
    {
        anyChanged = false;
        float strength = Math.Clamp(options.Strength, 0f, 1f);
        var profile = GetStyleProfile(options.Style);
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
            var refinedPos = isMicro
                ? raw
                : RefineStrokeGeometry(raw, stroke.Attributes.BaseWidth, strength, options.StraightenStrokes, options.OptimizeCjk, options.Style);
            bool widthBeautify = profile.UseCustomWidth && !isMicro && stroke.Attributes.PressureCurve != PressureCurve.Const;
            bool changed = !isMicro && (widthBeautify || HasMeaningfulDelta(raw, refinedPos));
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

        bool needLinePass = options.LevelBaseline || options.HarmonizeSlant || options.HarmonizeHeight
            || options.HarmonizeSpacing || options.Style != SmartScriptStyle.Natural
            || MathF.Abs(options.CharacterSpacing - 1f) > 0.01f
            || MathF.Abs(options.LineSpacing - 1f) > 0.01f;

        if (works.Count >= 2 && needLinePass)
        {
            var lines = GroupLines(works, options.OptimizeCjk);
            foreach (var line in lines)
                HarmonizeLine(line, options, strength);
            if (lines.Count >= 2 && (options.LevelBaseline || MathF.Abs(options.LineSpacing - 1f) > 0.01f))
                HarmonizeParagraphs(lines, options, strength);
        }

        for (int i = 0; i < strokes.Count; i++)
        {
            int wi = workIndexByOutput[i];
            if (wi < 0) continue;
            var work = works[wi];
            if (!work.Changed) continue;
            output[i] = RebuildStroke(work.Source, work.Positions, strength, preserveOriginalWidths: false, profile);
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

    public static Vector2[] RefineStrokeGeometry(IReadOnlyList<Vector2> raw, float baseWidth, float strength) =>
        RefineStrokeGeometry(raw, baseWidth, strength, straightenStrokes: true, optimizeCjk: true);

    /// <summary>
    /// Refines a single polyline using:
    /// 1) 7-pt cubic Savitzky-Golay filter (longhand),
    /// 2) tiered sharp-corner and CJK right-angle fold protection + RDP + Chaikin (PenGPTSwift),
    /// 3) optional horizontal/vertical straightening for crisp CJK strokes,
    /// 4) centripetal Catmull-Rom resampling (pengpt),
    /// blended back toward the original curve by <paramref name="strength"/>.
    /// </summary>
    public static Vector2[] RefineStrokeGeometry(
        IReadOnlyList<Vector2> raw,
        float baseWidth,
        float strength,
        bool straightenStrokes,
        bool optimizeCjk) =>
        RefineStrokeGeometry(raw, baseWidth, strength, straightenStrokes, optimizeCjk, SmartScriptStyle.Natural);

    public static Vector2[] RefineStrokeGeometry(
        IReadOnlyList<Vector2> raw,
        float baseWidth,
        float strength,
        bool straightenStrokes,
        bool optimizeCjk,
        SmartScriptStyle style)
    {
        int n = raw.Count;
        if (n < 4 || strength <= 0f)
        {
            var copy = new Vector2[n];
            for (int i = 0; i < n; i++) copy[i] = raw[i];
            return copy;
        }

        var profile = GetStyleProfile(style);
        bool roundCorners = profile.RoundCorners;
        bool useFoldProtection = optimizeCjk && !roundCorners;
        int chaikinRounds = roundCorners ? 4 : 3;

        // 1. Corner-preserving Savitzky-Golay denoising (Rounded skips 90° fold pinning to soften turns).
        var sg = ApplySavGol(raw, baseWidth, useFoldProtection, roundCorners);

        // 2. Deduplicate adjacent coinciding points.
        var unique = new List<Vector2>(n) { sg[0] };
        for (int i = 1; i < n; i++)
        {
            if (Vector2.DistanceSquared(sg[i], unique[^1]) > 1e-4f)
                unique.Add(sg[i]);
        }
        if (unique.Count < 3)
            return sg;

        // 3. Adaptive RDP corner detection.
        var bounds = ComputeBounds(sg, baseWidth);
        float scale = MathF.Max(bounds.Width, bounds.Height);
        float tolerance = Math.Clamp(scale * 0.045f, 0.8f, 3.2f);
        var corners = ReduceCorners(unique, tolerance);
        if (corners.Count < 3)
        {
            // A clean pen stroke often reduces to just its endpoints. Test the
            // full trace so a backtrack cannot masquerade as a straight line.
            if (corners.Count == 2 && straightenStrokes && !roundCorners &&
                TryStraightenPiece(sg, baseWidth, strength, pinEndpoints: false, out var line, endpointsOnly: true,
                    targetHorizontalAngleRad: profile.HorizontalLiftRad))
            {
                var aligned = BlendByArcLength(raw, line, strength);
                // Blend the free ends as well to avoid kinks at the pen tips.
                aligned[0] = Vector2.Lerp(raw[0], line[0], strength);
                aligned[^1] = Vector2.Lerp(raw[^1], line[^1], strength);
                return aligned;
            }
            return BlendByArcLength(raw, sg, strength);
        }

        // 4. Two-tier corner detection: sharp turns + CJK ~90° fold corners (横折/竖折/口/日/国).
        float minFoldLeg = MathF.Max(6f, baseWidth * 2.2f);
        var cuts = new List<int> { 0 };
        for (int i = 1; i < corners.Count - 1; i++)
        {
            var incoming = corners[i] - corners[i - 1];
            var outgoing = corners[i + 1] - corners[i];
            if (IsSharpTurn(incoming, outgoing, roundCorners)
                || (useFoldProtection && IsCjkFoldCorner(incoming, outgoing, minFoldLeg)))
            {
                cuts.Add(i);
            }
        }
        int lastIdx = corners.Count - 1;
        cuts.Add(lastIdx);

        bool closed = corners.Count > 4 && cuts.Count == 2
            && Vector2.Distance(corners[lastIdx], corners[0]) < tolerance * 2.5f
            && !IsSharpTurn(corners[0] - corners[lastIdx - 1], corners[1] - corners[0], roundCorners);

        var pieces = new List<Vector2[]>(cuts.Count);
        var pieceStraight = new List<bool>(cuts.Count);
        if (closed)
        {
            var ring = new Vector2[corners.Count - 1];
            for (int i = 0; i < ring.Length; i++) ring[i] = corners[i];
            pieces.Add(Chaikin(ring, closed: true, rounds: chaikinRounds));
            pieceStraight.Add(false);
        }
        else
        {
            int pieceCount = cuts.Count - 1;
            for (int c = 0; c < pieceCount; c++)
            {
                int start = cuts[c];
                int end = cuts[c + 1];
                int len = end - start + 1;
                var piece = new Vector2[len];
                for (int i = 0; i < len; i++) piece[i] = corners[start + i];

                if (straightenStrokes && !roundCorners && TryStraightenPiece(
                        piece, baseWidth, strength, pinEndpoints: pieceCount > 1, out var straightened,
                        targetHorizontalAngleRad: profile.HorizontalLiftRad))
                {
                    pieces.Add(straightened);
                    pieceStraight.Add(true);
                }
                else
                {
                    pieces.Add(Chaikin(piece, closed: false, rounds: chaikinRounds));
                    pieceStraight.Add(false);
                }
            }
        }

        // 5. Flatten pieces, applying centripetal Catmull-Rom polish only to curved pieces
        // so straightened horizontal/vertical strokes and CJK fold corners stay razor crisp.
        var smooth = new List<Vector2>(n * 2);
        for (int p = 0; p < pieces.Count; p++)
        {
            var segment = pieceStraight[p] ? pieces[p] : CentripetalCatmullRom(pieces[p], samplesPerSegment: 3);
            for (int i = p == 0 ? 0 : 1; i < segment.Length; i++)
                smooth.Add(segment[i]);
        }

        return BlendByArcLength(raw, smooth, strength);
    }

    private static bool TryStraightenPiece(Vector2[] piece, float baseWidth, float strength,
        bool pinEndpoints, out Vector2[] result, bool endpointsOnly = false, float targetHorizontalAngleRad = 0f)
    {
        result = null;
        if (piece.Length < 2) return false;
        float arc = 0f;
        for (int i = 1; i < piece.Length; i++)
            arc += Vector2.Distance(piece[i - 1], piece[i]);

        var p0 = piece[0];
        var p1 = piece[^1];
        float chord = Vector2.Distance(p0, p1);
        if (arc < 1e-4f || chord < MathF.Max(10f, baseWidth * 3f) || chord / arc < 0.93f)
            return false;

        var delta = p1 - p0;
        float angle = MathF.Atan2(delta.Y, delta.X);
        float absAngle = MathF.Abs(angle);
        bool nearHorizontal = absAngle <= AxisStraightenAngleRad || absAngle >= MathF.PI - AxisStraightenAngleRad;
        bool nearVertical = MathF.Abs(absAngle - MathF.PI * 0.5f) <= AxisStraightenAngleRad;
        if (!nearHorizontal && !nearVertical) return false;

        var startOut = p0;
        var endOut = p1;
        if (!pinEndpoints)
        {
            var mid = (p0 + p1) * 0.5f;
            float alignWeight = 0.65f * strength;
            if (nearHorizontal)
            {
                float halfSpan = MathF.Abs(p1.X - p0.X) * 0.5f;
                float lift = delta.X >= 0f && targetHorizontalAngleRad != 0f
                    ? halfSpan * MathF.Tan(targetHorizontalAngleRad)
                    : 0f;
                float targetY0 = delta.X >= 0f ? mid.Y - lift : mid.Y + lift;
                float targetY1 = delta.X >= 0f ? mid.Y + lift : mid.Y - lift;
                startOut = new Vector2(p0.X, p0.Y + (targetY0 - p0.Y) * alignWeight);
                endOut = new Vector2(p1.X, p1.Y + (targetY1 - p1.Y) * alignWeight);
            }
            else
            {
                float targetX = mid.X;
                startOut = new Vector2(p0.X + (targetX - p0.X) * alignWeight, p0.Y);
                endOut = new Vector2(p1.X + (targetX - p1.X) * alignWeight, p1.Y);
            }
        }

        // The single-segment path blends its whole chord by arc length.
        // Keeping partly unaligned interior points here would bend its tips.
        if (endpointsOnly)
        {
            result = [startOut, endOut];
            return true;
        }

        // Preserve interior parameterization projected onto the crisp chord.
        var straightened = new Vector2[piece.Length];
        straightened[0] = startOut;
        straightened[^1] = endOut;
        float cum = 0f;
        for (int i = 1; i < piece.Length - 1; i++)
        {
            cum += Vector2.Distance(piece[i - 1], piece[i]);
            float t = Math.Clamp(cum / arc, 0f, 1f);
            var onLine = Vector2.Lerp(startOut, endOut, t);
            straightened[i] = Vector2.Lerp(piece[i], onLine, 0.72f * strength);
        }
        result = straightened;
        return true;
    }

    private static bool IsSharpTurn(Vector2 a, Vector2 b, bool roundCorners)
    {
        float denom = a.Length() * b.Length();
        if (denom < 1e-6f) return false;
        // Rounded style keeps only extreme reversals (>= ~135°) sharp so 90° folds curve smoothly.
        return Vector2.Dot(a, b) <= (roundCorners ? -0.71f : -0.35f) * denom;
    }

    private static bool IsCjkFoldCorner(Vector2 a, Vector2 b, float minLegLength)
    {
        float la = a.Length();
        float lb = b.Length();
        if (la < minLegLength || lb < minLegLength) return false;
        return Vector2.Dot(a, b) <= 0.25f * la * lb; // >= ~75 deg turn (protects 90° 横折/竖折)
    }

    private static Vector2[] ApplySavGol(IReadOnlyList<Vector2> raw, float baseWidth, bool optimizeCjk, bool roundCorners = false)
    {
        int n = raw.Count;
        var outPts = new Vector2[n];
        if (n < 5)
        {
            for (int i = 0; i < n; i++) outPts[i] = raw[i];
            return outPts;
        }

        // Detect raw corner vertices so smoothing never bleeds across sharp turns or 90° CJK folds.
        var pinned = new bool[n];
        pinned[0] = true;
        pinned[n - 1] = true;
        int span = Math.Clamp(n / 6, 2, 4);
        float minLeg = MathF.Max(6f, baseWidth * 2.2f);
        for (int i = span; i < n - span; i++)
        {
            var incoming = raw[i] - raw[i - span];
            var outgoing = raw[i + span] - raw[i];
            if (IsSharpTurn(incoming, outgoing, roundCorners) || (optimizeCjk && IsCjkFoldCorner(incoming, outgoing, minLeg)))
            {
                // Pick the sharpest vertex in the local neighborhood [i-1..i+1].
                float dotHere = Vector2.Dot(incoming, outgoing) / MathF.Max(1e-6f, incoming.Length() * outgoing.Length());
                bool isLocalMin = true;
                for (int off = -1; off <= 1; off += 2)
                {
                    int j = i + off;
                    if (j < span || j >= n - span) continue;
                    var a = raw[j] - raw[j - span];
                    var b = raw[j + span] - raw[j];
                    float d = Vector2.Dot(a, b) / MathF.Max(1e-6f, a.Length() * b.Length());
                    if (d < dotHere) { isLocalMin = false; break; }
                }
                if (isLocalMin) pinned[i] = true;
            }
        }

        int segStart = 0;
        for (int i = 1; i < n; i++)
        {
            if (!pinned[i]) continue;
            outPts[segStart] = raw[segStart];
            outPts[i] = raw[i];
            for (int idx = segStart + 1; idx < i; idx++)
            {
                Vector2 sum = Vector2.Zero;
                for (int k = -SavGolHalf; k <= SavGolHalf; k++)
                {
                    int sampleIdx = Math.Clamp(idx + k, segStart, i);
                    sum += raw[sampleIdx] * SavGolKernel[k + SavGolHalf];
                }
                outPts[idx] = sum;
            }
            segStart = i;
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
                outPts.Add(LerpSafe(b1, b2, t1, t2, t));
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

    // An end bar can lie outside a short line's median band. Require the
    // same pen and a vertical stem ending inside the bar, not just nearby ink.
    private static bool JoinsBar(StrokeWork stem, StrokeWork bar)
    {
        var a = stem.Bounds;
        var b = bar.Bounds;
        if (stem.IsMicro || bar.IsMicro || a.Width > .40f * a.Height || b.Height > .35f * b.Width
            || b.Width < .35f * a.Height || b.Width > 1.25f * a.Height
            || stem.Source.InkLayerIndex != bar.Source.InkLayerIndex
            || stem.Source.Attributes.EffectiveColor != bar.Source.Attributes.EffectiveColor)
            return false;
        bool OnBar(Vector2 pt) => pt.X >= b.Left && pt.X <= b.Right
            && MathF.Abs(pt.Y - b.Center.Y) <= .5f * (b.Height + stem.Source.Attributes.BaseWidth);
        return OnBar(stem.Positions[0]) || OnBar(stem.Positions[^1]);
    }

    private static List<LineLayout> GroupLines(List<StrokeWork> works, bool optimizeCjk)
    {
        var nonFlatHeights = works.Where(w => !w.IsMicro && w.Bounds.Height > 2f
                && !(optimizeCjk && IsFlatStroke(w.Bounds)))
            .Select(w => w.Bounds.Height).OrderBy(h => h).ToList();
        var fallbackHeights = works.Where(w => !w.IsMicro && w.Bounds.Height > 2f)
            .Select(w => w.Bounds.Height).OrderBy(h => h).ToList();
        var pool = nonFlatHeights.Count > 0 ? nonFlatHeights : fallbackHeights;
        float medianHeight = pool.Count > 0 ? pool[pool.Count / 2] : 28f;
        float lineBand = MathF.Max(18f, medianHeight * 0.72f);

        // Process non-flat strokes first so flat horizontal strokes (e.g. "一") attach to existing lines cleanly.
        var sorted = works.OrderBy(w => IsFlatStroke(w.Bounds) ? 1 : 0)
            .ThenBy(w => w.Bounds.Center.Y)
            .ThenBy(w => w.Bounds.Left)
            .ToList();
        var lines = new List<LineLayout>();
        var lineCenters = new List<float>();
        var lineCoreCounts = new List<int>();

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
            if (bestLine < 0 && IsFlatStroke(work.Bounds))
            {
                float nearest = medianHeight * 1.25f;
                for (int i = 0; i < lines.Count; i++)
                {
                    float diff = MathF.Abs(cy - lineCenters[i]);
                    if (diff >= nearest || !lines[i].Strokes.Any(stem => JoinsBar(stem, work))) continue;
                    bestLine = i;
                    nearest = diff;
                }
            }
            if (bestLine < 0)
            {
                lines.Add(new LineLayout([work]));
                lineCenters.Add(cy);
                lineCoreCounts.Add(IsFlatStroke(work.Bounds) ? 0 : 1);
            }
            else
            {
                lines[bestLine].Strokes.Add(work);
                if (!IsFlatStroke(work.Bounds))
                {
                    int c = lineCoreCounts[bestLine] + 1;
                    lineCoreCounts[bestLine] = c;
                    lineCenters[bestLine] = lineCenters[bestLine] * ((c - 1f) / c) + cy / c;
                }
            }
        }

        foreach (var line in lines)
            line.Strokes.Sort((a, b) => a.Bounds.Left.CompareTo(b.Bounds.Left));
        lines.Sort((a, b) => a.Strokes.Average(s => s.Bounds.Center.Y).CompareTo(b.Strokes.Average(s => s.Bounds.Center.Y)));
        return lines;
    }

    private static void ComputeLineMetrics(LineLayout line, bool optimizeCjk)
    {
        var nonMicro = line.Strokes.Where(w => !w.IsMicro && w.Bounds.Height > 2f).ToList();
        var nonFlat = nonMicro.Where(w => !IsFlatStroke(w.Bounds)).ToList();
        var heightPool = (nonFlat.Count > 0 ? nonFlat : nonMicro).Select(w => w.Bounds.Height).OrderBy(h => h).ToList();
        float cellSize = heightPool.Count > 0 ? heightPool[heightPool.Count / 2] : 28f;
        line.CellSize = MathF.Max(12f, cellSize);
        line.MedianHeight = line.CellSize;
        line.IsCjk = optimizeCjk && DetectCjkLine(line.Strokes, line.CellSize);
    }

    private static bool DetectCjkLine(List<StrokeWork> strokes, float cellSize)
    {
        var body = strokes.Where(w => !w.IsMicro).ToList();
        if (body.Count < 2) return false;

        int overlapPairs = 0;
        int totalNeighbors = 0;
        for (int i = 0; i < body.Count; i++)
        {
            for (int j = i + 1; j < body.Count; j++)
            {
                if (body[j].Bounds.Left > body[i].Bounds.Right + cellSize * 0.25f) break;
                totalNeighbors++;
                float overlap = MathF.Min(body[i].Bounds.Right, body[j].Bounds.Right)
                    - MathF.Max(body[i].Bounds.Left, body[j].Bounds.Left);
                if (overlap > 0f) overlapPairs++;
            }
        }

        // Measure ratio of horizontal / vertical segment length (CJK characters are predominantly H/V).
        float hvLength = 0f, totalLength = 0f;
        foreach (var w in body)
        {
            var pts = w.Positions;
            for (int i = 1; i < pts.Length; i++)
            {
                var d = pts[i] - pts[i - 1];
                float len = d.Length();
                if (len < 1f) continue;
                totalLength += len;
                float a = MathF.Abs(MathF.Atan2(MathF.Abs(d.Y), MathF.Abs(d.X)));
                if (a <= 15f * MathF.PI / 180f || a >= 75f * MathF.PI / 180f)
                    hvLength += len;
            }
        }
        float hvRatio = totalLength > 0f ? hvLength / totalLength : 0f;
        float overlapRatio = totalNeighbors > 0 ? (float)overlapPairs / totalNeighbors : 0f;

        // Also check square-like density via quick grouping.
        bool hasMultiStrokeSquare = false;
        int start = 0;
        while (start < body.Count)
        {
            var box = body[start].Bounds;
            int end = start + 1;
            while (end < body.Count && body[end].Bounds.Left <= box.Right + cellSize * 0.12f
                && MathF.Max(box.Right, body[end].Bounds.Right) - box.Left <= cellSize * 1.25f)
            {
                box = box.Union(body[end].Bounds);
                end++;
            }
            if (end - start >= 2 && box.Height > 4f)
            {
                float aspect = box.Width / box.Height;
                if (aspect is >= 0.45f and <= 1.85f) { hasMultiStrokeSquare = true; break; }
            }
            start = end;
        }

        return overlapRatio >= 0.25f || (hvRatio >= 0.55f && hasMultiStrokeSquare) || hvRatio >= 0.72f;
    }

    private static void PopulateLineClusters(LineLayout line, bool optimizeCjk)
    {
        line.Clusters = ClusterGlyphs(line.Strokes, line.CellSize, line.IsCjk, optimizeCjk);
        line.BodyClusters = line.Clusters.Where(c => c.HasBodyStroke).OrderBy(c => c.Bounds.Left).ToList();
        line.LayoutClusters = line.Clusters
            .Where(c => c.HasBodyStroke || c.Script == ClusterScript.Punctuation)
            .OrderBy(c => c.Bounds.Left)
            .ToList();
        int cjkCount = line.BodyClusters.Count(c => c.Script == ClusterScript.Cjk);
        line.HasCjk = cjkCount > 0;
        line.IsCjk = line.BodyClusters.Count > 0 && cjkCount * 2 >= line.BodyClusters.Count;
    }

    private static float GetCjkVisualCenterY(GlyphCluster c) =>
        c.Bounds.Center.Y * 0.60f + c.InkCentroidY * 0.40f;

    private static void AnalyzeLatinZones(LineLayout line)
    {
        var latin = line.BodyClusters.Where(c => c.Script == ClusterScript.Latin).ToList();
        if (latin.Count == 0)
        {
            line.XHeight = MathF.Max(8f, line.CellSize * 0.72f);
            line.BaselineY = line.Bounds.IsEmpty ? 0f : line.Bounds.Bottom;
            return;
        }

        var coreHeights = latin
            .Where(c => c.Bounds.Height > 4f && c.Bounds.Width >= 0.33f * c.Bounds.Height)
            .Select(c => c.Bounds.Height)
            .OrderBy(h => h)
            .ToList();
        if (coreHeights.Count == 0)
            coreHeights = latin.Where(c => c.Bounds.Height > 4f).Select(c => c.Bounds.Height).OrderBy(h => h).ToList();

        float xHeight;
        if (coreHeights.Count >= 4)
            xHeight = coreHeights[(int)(coreHeights.Count * 0.40f)];
        else if (coreHeights.Count > 0)
            xHeight = coreHeights[coreHeights.Count / 2];
        else
            xHeight = line.CellSize * 0.72f;
        xHeight = MathF.Max(8f, xHeight);
        line.XHeight = xHeight;

        var rawBaselines = latin.Select(c => c.BaselineY).OrderBy(y => y).ToList();
        float medianBase = rawBaselines[rawBaselines.Count / 2];

        var nonDescBaselines = latin
            .Where(c => !(c.Bounds.Bottom > medianBase + 0.25f * xHeight
                && c.Bounds.Height > 1.15f * xHeight
                && c.Bounds.Top >= medianBase - 1.25f * xHeight))
            .Select(c => c.BaselineY)
            .OrderBy(y => y)
            .ToList();
        float latinBase = nonDescBaselines.Count > 0 ? nonDescBaselines[nonDescBaselines.Count / 2] : medianBase;
        line.BaselineY = latinBase;

        foreach (var c in latin)
        {
            c.IsNarrowStem = c.Bounds.Height > 4f && c.Bounds.Width < 0.33f * c.Bounds.Height;
            c.IsDescender = c.Bounds.Bottom > latinBase + 0.25f * xHeight
                && c.Bounds.Height > 1.15f * xHeight
                && c.Bounds.Top >= latinBase - 1.25f * xHeight;
            c.IsAscender = !c.IsDescender
                && c.Bounds.Height > 1.32f * xHeight
                && MathF.Abs(c.BaselineY - latinBase) <= 0.35f * xHeight;
        }
    }

    private static void HarmonizeLine(LineLayout line, SmartScriptOptions options, float strength)
    {
        if (line.Strokes.Count < 2) return;
        ComputeLineMetrics(line, options.OptimizeCjk);
        if (line.CellSize < 6f) return;

        PopulateLineClusters(line, options.OptimizeCjk);
        if (line.BodyClusters.Count == 0) return;

        // Refine cellSize using non-flat, non-narrow cluster heights on CJK lines.
        if (line.IsCjk)
        {
            var squareHeights = line.BodyClusters
                .Where(c => !c.IsFlatHorizontal && !c.IsNarrowVertical && c.Bounds.Height > 4f)
                .Select(c => c.Bounds.Height).OrderBy(h => h).ToList();
            if (squareHeights.Count > 0)
            {
                line.CellSize = MathF.Max(line.CellSize, squareHeights[squareHeights.Count / 2]);
                foreach (var c in line.BodyClusters)
                    ClassifyClusterShape(c, line.CellSize);
            }
        }

        UpdateLineBounds(line);
        AnalyzeLatinZones(line);
        var profile = GetStyleProfile(options.Style);
        var linePivot = line.Bounds.Center;

        // 0. Intra-character structural beautification (parallel H/V, radical balance, tight core, square proportion).
        if (options.Style != SmartScriptStyle.Natural)
        {
            foreach (var cluster in line.BodyClusters)
                BeautifyClusterStructure(cluster, line, profile, strength, options.StraightenStrokes);
            UpdateLineBounds(line);
            AnalyzeLatinZones(line);
            linePivot = line.Bounds.Center;
        }

        // 1. Robust trimmed least-squares leveling (CJK uses optical center, Latin protects descenders).
        if (options.LevelBaseline && (line.BodyClusters.Count >= 3 || line.Bounds.Width > line.CellSize * 2.2f))
        {
            var samples = line.BodyClusters
                .Select(c =>
                {
                    float y = c.Script == ClusterScript.Cjk && line.IsCjk
                        ? GetCjkVisualCenterY(c)
                        : c.IsDescender
                            ? c.Bounds.Top + line.XHeight
                            : c.BaselineY;
                    return new Vector2(c.Bounds.Center.X, y);
                })
                .ToList();
            if (TryFitTrimmedLine(samples, out float slope, out _))
            {
                float angle = MathF.Atan(slope);
                if (MathF.Abs(angle) > 0.008f && MathF.Abs(angle) <= MaxBaselineAngleRad)
                {
                    var rot = Matrix3x2.CreateRotation(-angle * strength, linePivot);
                    foreach (var cluster in line.Clusters)
                        ApplyClusterTransform(cluster, rot);
                    UpdateLineBounds(line);
                    AnalyzeLatinZones(line);
                }
            }
        }

        // 2. Word-run Latin slant harmonization (adapted from Panache flow.rs; runs on pure-Latin & mixed lines).
        if (options.HarmonizeSlant)
        {
            var allLatinWeighted = new List<(float Angle, float Weight)>();
            var slantByCluster = new Dictionary<GlyphCluster, (float Angle, float Weight)>();
            foreach (var c in line.BodyClusters)
            {
                if (c.Script != ClusterScript.Latin) continue;
                if (EstimateClusterSlant(c, out float angle, out float weight))
                {
                    allLatinWeighted.Add((angle, weight));
                    slantByCluster[c] = (angle, weight);
                }
            }

            if (allLatinWeighted.Count >= 2)
            {
                float globalLatinSlant = WeightedMedian(allLatinWeighted);
                float wordGapThreshold = MathF.Max(line.XHeight, line.CellSize * 0.7f) * 0.55f;

                int idx = 0;
                while (idx < line.BodyClusters.Count)
                {
                    if (line.BodyClusters[idx].Script != ClusterScript.Latin)
                    {
                        idx++;
                        continue;
                    }
                    int end = idx + 1;
                    while (end < line.BodyClusters.Count
                        && line.BodyClusters[end].Script == ClusterScript.Latin
                        && (line.BodyClusters[end].Bounds.Left - line.BodyClusters[end - 1].Bounds.Right) <= wordGapThreshold)
                    {
                        end++;
                    }

                    var wordWeighted = new List<(float Angle, float Weight)>(end - idx);
                    for (int k = idx; k < end; k++)
                    {
                        if (slantByCluster.TryGetValue(line.BodyClusters[k], out var s))
                            wordWeighted.Add(s);
                    }
                    float targetSlant;
                    if (profile.TargetLatinSlantRad is float styleSlant)
                    {
                        float wordSlant = wordWeighted.Count >= 2 ? WeightedMedian(wordWeighted) : globalLatinSlant;
                        targetSlant = styleSlant * 0.62f + wordSlant * 0.38f;
                    }
                    else
                    {
                        targetSlant = wordWeighted.Count >= 2
                            ? WeightedMedian(wordWeighted) * 0.65f + globalLatinSlant * 0.35f
                            : globalLatinSlant;
                    }

                    for (int k = idx; k < end; k++)
                    {
                        var cluster = line.BodyClusters[k];
                        if (!slantByCluster.TryGetValue(cluster, out var s)) continue;
                        float stemFactor = cluster.IsNarrowStem ? 0.5f : 1.0f;
                        float delta = Math.Clamp((targetSlant - s.Angle) * 0.65f * strength * stemFactor,
                            -MaxSlantCorrectionRad * strength * stemFactor, MaxSlantCorrectionRad * strength * stemFactor);
                        if (MathF.Abs(delta) < 0.025f) continue;
                        float shearX = -MathF.Tan(delta);
                        var pivot = new Vector2(cluster.Bounds.Center.X, cluster.BaselineY);
                        var shear = Matrix3x2.CreateTranslation(-pivot)
                            * new Matrix3x2(1f, 0f, shearX, 1f, 0f, 0f)
                            * Matrix3x2.CreateTranslation(pivot);
                        ApplyClusterTransform(cluster, shear);
                    }

                    idx = end;
                }
            }
        }

        // 3. Per-script vertical alignment & zone-safe height harmonization.
        var cjkAnchors = line.BodyClusters
            .Where(c => c.Script == ClusterScript.Cjk && !c.IsFlatHorizontal)
            .Select(GetCjkVisualCenterY)
            .OrderBy(y => y).ToList();
        if (cjkAnchors.Count == 0)
        {
            cjkAnchors = line.BodyClusters
                .Where(c => !c.IsFlatHorizontal)
                .Select(c => line.IsCjk ? GetCjkVisualCenterY(c) : c.BaselineY)
                .OrderBy(y => y).ToList();
        }
        if (cjkAnchors.Count == 0)
            cjkAnchors = line.BodyClusters.Select(c => line.IsCjk ? GetCjkVisualCenterY(c) : c.BaselineY).OrderBy(y => y).ToList();
        float targetCjkCenterY = cjkAnchors[cjkAnchors.Count / 2];
        line.VisualCenterY = targetCjkCenterY;

        var latinClusters = line.BodyClusters.Where(c => c.Script == ClusterScript.Latin).ToList();
        float targetLatinBaselineY;
        if (latinClusters.Count >= 2)
        {
            var nonDescBases = latinClusters.Where(c => !c.IsDescender).Select(c => c.BaselineY).OrderBy(y => y).ToList();
            targetLatinBaselineY = nonDescBases.Count > 0 ? nonDescBases[nonDescBases.Count / 2] : line.BaselineY;
            if (line.HasCjk)
            {
                targetLatinBaselineY = Math.Clamp(
                    targetLatinBaselineY,
                    targetCjkCenterY + 0.18f * line.CellSize,
                    targetCjkCenterY + 0.48f * line.CellSize);
            }
        }
        else if (latinClusters.Count == 1 && !line.HasCjk)
        {
            targetLatinBaselineY = latinClusters[0].BaselineY;
        }
        else
        {
            targetLatinBaselineY = targetCjkCenterY + 0.32f * line.CellSize;
        }

        foreach (var cluster in line.LayoutClusters)
        {
            float dy = 0f;
            float scale = 1f;

            if (cluster.Script == ClusterScript.Punctuation)
            {
                if (options.LevelBaseline)
                {
                    float targetP = line.IsCjk ? targetCjkCenterY + 0.28f * line.CellSize : targetLatinBaselineY;
                    if (cluster.Bounds.Bottom < targetP - 0.15f * line.CellSize
                        || cluster.Bounds.Bottom > targetP + 0.35f * line.CellSize)
                    {
                        float offset = targetP - cluster.Bounds.Bottom;
                        if (MathF.Abs(offset) <= line.CellSize * 0.85f)
                            dy = offset * 0.55f * strength;
                    }
                }
            }
            else if (cluster.Script == ClusterScript.Cjk)
            {
                if (options.LevelBaseline)
                {
                    float offset = targetCjkCenterY - GetCjkVisualCenterY(cluster);
                    if (MathF.Abs(offset) > 0.5f && MathF.Abs(offset) <= line.CellSize * 0.65f)
                        dy = offset * profile.BaselineGain * strength;
                }

                bool protectScale = cluster.IsFlatHorizontal || cluster.IsNarrowVertical;
                if (options.HarmonizeHeight && !protectScale && line.BodyClusters.Count >= 3 && cluster.Bounds.Height > 4f)
                {
                    float ratio = cluster.Bounds.Height / line.CellSize;
                    if (ratio < 0.75f || ratio > 1.25f)
                    {
                        float desired = Math.Clamp(MathF.Pow(1f / ratio, profile.HeightHarmonizeGain * strength), 0.82f, 1.22f);
                        if (MathF.Abs(desired - 1f) > 0.03f) scale = desired;
                    }
                }
            }
            else
            {
                if (options.LevelBaseline)
                {
                    float offset = cluster.IsDescender
                        ? (targetLatinBaselineY - line.XHeight) - cluster.Bounds.Top
                        : targetLatinBaselineY - cluster.BaselineY;
                    if (MathF.Abs(offset) > 0.5f && MathF.Abs(offset) <= line.CellSize * 0.65f)
                        dy = offset * profile.BaselineGain * strength;
                }

                bool protectScale = cluster.IsAscender || cluster.IsDescender || cluster.IsNarrowStem;
                if (options.HarmonizeHeight && !protectScale && latinClusters.Count >= 3 && cluster.Bounds.Height > 4f)
                {
                    float ratio = cluster.Bounds.Height / line.XHeight;
                    if (ratio < 0.72f || ratio > 1.30f)
                    {
                        float desired = Math.Clamp(MathF.Pow(1f / ratio, profile.HeightHarmonizeGain * strength), 0.82f, 1.22f);
                        if (MathF.Abs(desired - 1f) > 0.03f) scale = desired;
                    }
                }
            }

            if (dy != 0f || scale != 1f)
            {
                float pivotY = cluster.Script == ClusterScript.Cjk
                    ? GetCjkVisualCenterY(cluster)
                    : cluster.Script == ClusterScript.Punctuation
                        ? cluster.Bounds.Bottom
                        : cluster.BaselineY;
                var pivot = new Vector2(cluster.Bounds.Center.X, pivotY);
                var transform = Matrix3x2.CreateTranslation(-pivot)
                    * Matrix3x2.CreateScale(scale)
                    * Matrix3x2.CreateTranslation(pivot.X, pivot.Y + dy);
                ApplyClusterTransform(cluster, transform);
            }
        }

        // 4. Contour-aware optical spacing & script-pair / punctuation kerning.
        float effectiveSpacing = Math.Clamp(options.CharacterSpacing * profile.SpacingMultiplier, 0.6f, 1.8f);
        bool explicitSpacing = MathF.Abs(effectiveSpacing - 1f) > 0.01f;
        if ((options.HarmonizeSpacing || explicitSpacing) && line.LayoutClusters.Count >= 2)
        {
            ApplyCharacterSpacing(line, effectiveSpacing, options.HarmonizeSpacing ? 0.60f * strength : 0f, MathF.Max(0.82f, strength));
        }

        UpdateLineBounds(line);
    }

    private static void BeautifyClusterStructure(
        GlyphCluster cluster,
        LineLayout line,
        StyleProfile profile,
        float strength,
        bool straightenStrokes)
    {
        if (cluster.Script != ClusterScript.Cjk) return;
        float cellSize = line.CellSize;
        if (cellSize < 8f) return;

        // 1. Parallel horizontal/vertical alignment with calligraphic shoulder lift (抗肩).
        if (profile.ParallelStrokeAlign > 0f && straightenStrokes && !profile.RoundCorners)
        {
            float maxTiltRad = 14f * DegToRad;
            float maxRotateRad = 10f * DegToRad;
            foreach (var work in cluster.Strokes)
            {
                if (work.IsMicro || work.Positions.Length < 2) continue;
                var pts = work.Positions;
                var p0 = pts[0];
                var p1 = pts[^1];
                float chord = Vector2.Distance(p0, p1);
                float arc = 0f;
                for (int i = 1; i < pts.Length; i++) arc += Vector2.Distance(pts[i - 1], pts[i]);
                if (chord < cellSize * 0.22f || arc < 1e-4f || chord / arc < 0.90f) continue;

                var d = p1 - p0;
                float angle = MathF.Atan2(d.Y, d.X);
                float delta = 0f;
                if (d.X > 0f && MathF.Abs(angle) <= maxTiltRad)
                    delta = profile.HorizontalLiftRad - angle;
                else if (MathF.Abs(MathF.Abs(angle) - MathF.PI * 0.5f) <= maxTiltRad)
                {
                    float target = angle >= 0f ? MathF.PI * 0.5f : -MathF.PI * 0.5f;
                    delta = target - angle;
                }
                else continue;

                delta = Math.Clamp(delta * profile.ParallelStrokeAlign * strength, -maxRotateRad, maxRotateRad);
                if (MathF.Abs(delta) < 0.008f) continue;
                var pivot = (p0 + p1) * 0.5f;
                ApplyStrokeTransform(work, Matrix3x2.CreateRotation(delta, pivot));
            }
            UpdateClusterMetrics(cluster);
        }

        // 2. Left-right radical vertical balancing (左右偏旁重心对齐).
        if (profile.RadicalBalancePull > 0f && cluster.Strokes.Count >= 2)
        {
            float midX = cluster.Bounds.Center.X;
            var left = new List<StrokeWork>();
            var right = new List<StrokeWork>();
            foreach (var work in cluster.Strokes)
            {
                if (work.Bounds.Center.X < midX) left.Add(work);
                else right.Add(work);
            }
            if (left.Count > 0 && right.Count > 0)
            {
                float leftMaxRight = left.Max(w => w.Bounds.Right);
                float rightMinLeft = right.Min(w => w.Bounds.Left);
                if (leftMaxRight <= rightMinLeft + cellSize * 0.08f)
                {
                    float leftY = (left.Min(w => w.Bounds.Top) + left.Max(w => w.Bounds.Bottom)) * 0.5f;
                    float rightY = (right.Min(w => w.Bounds.Top) + right.Max(w => w.Bounds.Bottom)) * 0.5f;
                    float meanY = (leftY + rightY) * 0.5f;
                    float maxShift = cellSize * 0.14f;
                    float dl = Math.Clamp((meanY - leftY) * profile.RadicalBalancePull * strength, -maxShift, maxShift);
                    float dr = Math.Clamp((meanY - rightY) * profile.RadicalBalancePull * strength, -maxShift, maxShift);
                    if (MathF.Abs(dl) >= 0.4f)
                    {
                        var tl = Matrix3x2.CreateTranslation(0f, dl);
                        foreach (var w in left) ApplyStrokeTransform(w, tl);
                    }
                    if (MathF.Abs(dr) >= 0.4f)
                    {
                        var tr = Matrix3x2.CreateTranslation(0f, dr);
                        foreach (var w in right) ApplyStrokeTransform(w, tr);
                    }
                    if (MathF.Abs(dl) >= 0.4f || MathF.Abs(dr) >= 0.4f)
                        UpdateClusterMetrics(cluster);
                }
            }
        }

        // 3. 中宫收紧: gently draw short interior strokes toward visual center.
        if (profile.TightenCenter > 0f && cluster.Strokes.Count >= 3)
        {
            var center = new Vector2(cluster.Bounds.Center.X, GetCjkVisualCenterY(cluster));
            float pull = profile.TightenCenter * strength;
            bool moved = false;
            foreach (var work in cluster.Strokes)
            {
                if (work.IsMicro || work.ArcLength >= cellSize * 0.55f) continue;
                var offset = (center - work.Bounds.Center) * pull;
                if (offset.LengthSquared() < 0.09f) continue;
                ApplyStrokeTransform(work, Matrix3x2.CreateTranslation(offset));
                moved = true;
            }
            if (moved) UpdateClusterMetrics(cluster);
        }

        // 4. Square-cell proportion regularization (方格比例规整).
        if (profile.SquareAspectPull > 0f && !cluster.IsFlatHorizontal && !cluster.IsNarrowVertical
            && cluster.Bounds.Height > 4f && cluster.Bounds.Width > 4f)
        {
            float aspect = cluster.Bounds.Width / cluster.Bounds.Height;
            if (aspect < 0.72f || aspect > 1.24f)
            {
                float targetAspect = Math.Clamp(aspect, 0.82f, 1.14f);
                float ratio = MathF.Sqrt(targetAspect / aspect);
                float rawScaleX = Math.Clamp(ratio, 0.86f, 1.16f);
                float rawScaleY = Math.Clamp(1f / ratio, 0.86f, 1.16f);
                float blend = profile.SquareAspectPull * strength;
                float scaleX = 1f + (rawScaleX - 1f) * blend;
                float scaleY = 1f + (rawScaleY - 1f) * blend;
                if (MathF.Abs(scaleX - 1f) > 0.015f || MathF.Abs(scaleY - 1f) > 0.015f)
                {
                    var pivot = new Vector2(cluster.Bounds.Center.X, GetCjkVisualCenterY(cluster));
                    var transform = Matrix3x2.CreateTranslation(-pivot)
                        * Matrix3x2.CreateScale(scaleX, scaleY)
                        * Matrix3x2.CreateTranslation(pivot);
                    ApplyClusterTransform(cluster, transform);
                }
            }
        }
    }

    private static void ApplyStrokeTransform(StrokeWork work, Matrix3x2 transform)
    {
        var pts = work.Positions;
        for (int i = 0; i < pts.Length; i++)
            pts[i] = Vector2.Transform(pts[i], transform);
        work.Bounds = ComputeBounds(pts, work.Source.Attributes.BaseWidth);
        work.Changed = true;
    }

    private static float ComputeOpticalInset(GlyphCluster a, GlyphCluster b, float refSize, bool bothCjk)
    {
        const int Bands = 12;
        float top = MathF.Min(a.Bounds.Top, b.Bounds.Top);
        float bottom = MathF.Max(a.Bounds.Bottom, b.Bounds.Bottom);
        float span = bottom - top;
        if (span < 1f) return 0f;

        float bandH = span / Bands;
        Span<float> maxA = stackalloc float[Bands];
        Span<float> minB = stackalloc float[Bands];
        for (int k = 0; k < Bands; k++)
        {
            maxA[k] = float.NegativeInfinity;
            minB[k] = float.PositiveInfinity;
        }

        AccumulateClusterEdge(a, top, bandH, maxA, takeMax: true);
        AccumulateClusterEdge(b, top, bandH, minB, takeMax: false);

        float limit = refSize * 0.38f;
        float depth = 0f;
        int shared = 0;
        for (int k = 0; k < Bands; k++)
        {
            if (maxA[k] > float.NegativeInfinity && minB[k] < float.PositiveInfinity)
            {
                float da = MathF.Max(0f, a.Bounds.Right - maxA[k]);
                float db = MathF.Max(0f, minB[k] - b.Bounds.Left);
                depth += MathF.Min(da + db, limit);
                shared++;
            }
        }

        if (bothCjk)
        {
            float expectedBands = 0.72f * Bands;
            float missing = MathF.Max(0f, expectedBands - shared);
            return (depth + missing * limit) / MathF.Max(1f, shared + missing);
        }
        return shared > 0 ? depth / shared : 0f;
    }

    private static void AccumulateClusterEdge(GlyphCluster cluster, float top, float bandH, Span<float> edge, bool takeMax)
    {
        int lastBand = edge.Length - 1;
        foreach (var work in cluster.Strokes)
        {
            var pts = work.Positions;
            if (pts.Length == 0) continue;
            float halfW = MathF.Max(0.5f, work.Source.Attributes.BaseWidth * 0.5f);
            if (pts.Length == 1)
            {
                int b = Math.Clamp((int)MathF.Floor((pts[0].Y - top) / bandH), 0, lastBand);
                float candidate = takeMax ? pts[0].X + halfW : pts[0].X - halfW;
                if (takeMax ? candidate > edge[b] : candidate < edge[b]) edge[b] = candidate;
                continue;
            }

            for (int i = 1; i < pts.Length; i++)
            {
                var p0 = pts[i - 1];
                var p1 = pts[i];
                float segMinY = MathF.Min(p0.Y, p1.Y) - halfW;
                float segMaxY = MathF.Max(p0.Y, p1.Y) + halfW;
                int b0 = Math.Clamp((int)MathF.Floor((segMinY - top) / bandH), 0, lastBand);
                int b1 = Math.Clamp((int)MathF.Floor((segMaxY - top) / bandH), 0, lastBand);
                float dy = p1.Y - p0.Y;
                for (int b = b0; b <= b1; b++)
                {
                    float yLo = top + b * bandH - halfW;
                    float yHi = top + (b + 1) * bandH + halfW;
                    float xMin, xMax;
                    if (MathF.Abs(dy) < 1e-4f)
                    {
                        xMin = MathF.Min(p0.X, p1.X);
                        xMax = MathF.Max(p0.X, p1.X);
                    }
                    else
                    {
                        float tA = Math.Clamp((yLo - p0.Y) / dy, 0f, 1f);
                        float tB = Math.Clamp((yHi - p0.Y) / dy, 0f, 1f);
                        float xA = p0.X + (p1.X - p0.X) * tA;
                        float xB = p0.X + (p1.X - p0.X) * tB;
                        xMin = MathF.Min(xA, xB);
                        xMax = MathF.Max(xA, xB);
                    }
                    if (takeMax)
                    {
                        float v = xMax + halfW;
                        if (v > edge[b]) edge[b] = v;
                    }
                    else
                    {
                        float v = xMin - halfW;
                        if (v < edge[b]) edge[b] = v;
                    }
                }
            }
        }
    }

    private static float ComputePairTargetGap(
        GlyphCluster prev,
        GlyphCluster curr,
        float rawGap,
        float refSize,
        float latinRef,
        float clampedSpacing,
        bool useOpticalInset,
        out float minSafeGap)
    {
        bool bothCjk = prev.Script == ClusterScript.Cjk && curr.Script == ClusterScript.Cjk;
        bool bothLatin = prev.Script == ClusterScript.Latin && curr.Script == ClusterScript.Latin;
        bool mixedCjkLatin = (prev.Script == ClusterScript.Cjk && curr.Script == ClusterScript.Latin)
            || (prev.Script == ClusterScript.Latin && curr.Script == ClusterScript.Cjk);
        float wordSpaceThreshold = bothLatin ? latinRef * 0.55f : refSize * 0.85f;
        minSafeGap = MathF.Max(1.5f, refSize * (bothLatin ? 0.045f : 0.06f));

        if (curr.Script == ClusterScript.Punctuation)
            return MathF.Max(minSafeGap, refSize * 0.08f * clampedSpacing);
        if (prev.Script == ClusterScript.Punctuation)
            return MathF.Max(minSafeGap * 2f, refSize * 0.26f * clampedSpacing);
        if (rawGap > wordSpaceThreshold)
        {
            return bothLatin
                ? MathF.Max(refSize * 0.30f * clampedSpacing, latinRef * 0.52f * clampedSpacing)
                : MathF.Max(refSize * 0.36f * clampedSpacing, refSize * 0.62f * clampedSpacing);
        }
        if (mixedCjkLatin)
        {
            float inset = useOpticalInset ? ComputeOpticalInset(prev, curr, refSize, bothCjk: false) : 0f;
            return MathF.Max(refSize * 0.18f * clampedSpacing, (refSize * 0.27f - inset * 0.18f) * clampedSpacing);
        }
        if (bothCjk)
        {
            float inset = useOpticalInset ? ComputeOpticalInset(prev, curr, refSize, bothCjk: true) : 0f;
            return MathF.Max(MathF.Max(minSafeGap, refSize * 0.08f * clampedSpacing), (refSize * 0.24f - inset * 0.42f) * clampedSpacing);
        }
        float latinInset = useOpticalInset ? ComputeOpticalInset(prev, curr, refSize, bothCjk: false) : 0f;
        return MathF.Max(minSafeGap, (latinRef * 0.15f - latinInset * 0.35f) * clampedSpacing);
    }

    private static void ApplyCharacterSpacing(LineLayout line, float characterSpacing, float opticalWeight, float adjustmentWeight)
    {
        var clusters = line.LayoutClusters;
        if (clusters.Count < 2) return;
        clusters.Sort((a, b) => a.Bounds.Left.CompareTo(b.Bounds.Left));

        float refSize = line.CellSize;
        float latinRef = MathF.Max(line.XHeight, refSize * 0.70f);
        float clampedSpacing = Math.Clamp(characterSpacing, 0.6f, 1.8f);
        float columnThreshold = refSize * 3.2f;

        var originalLefts = clusters.Select(c => c.Bounds.Left).ToArray();
        var originalRights = clusters.Select(c => c.Bounds.Right).ToArray();
        float cumulativeShift = 0f;

        for (int i = 1; i < clusters.Count; i++)
        {
            float rawGap = originalLefts[i] - originalRights[i - 1];
            if (rawGap > columnThreshold)
            {
                // Preserve independent columns without cascading shifts across them.
                cumulativeShift = 0f;
                continue;
            }

            // Use one optical baseline across the slider. Changing the optical
            // weight at 100% can make an increase in spacing narrow a wide gap.
            float targetGap = ComputePairTargetGap(
                clusters[i - 1], clusters[i], rawGap, refSize, latinRef, 1f, useOpticalInset: true, out float minSafeGap);
            float natural = rawGap + (targetGap - rawGap) * opticalWeight;
            float step = MathF.Max(natural, refSize * 0.12f);
            float newGap = natural + (clampedSpacing - 1f) * step * adjustmentWeight;
            if (clampedSpacing >= 0.95f && newGap < minSafeGap)
                newGap = minSafeGap;

            float gapDelta = newGap - rawGap;
            cumulativeShift += gapDelta;
            if (MathF.Abs(cumulativeShift) > 0.0001f)
                ApplyClusterTransform(clusters[i], Matrix3x2.CreateTranslation(cumulativeShift, 0f));
        }
    }

    // Strong overlap in a single cell is not a negative word space.
    // Preserve the previous translation if the mark has no unique owner.
    private static bool SharesSpacingCell(Rect a, Rect b, float cell, float overlap)
    {
        return overlap > MathF.Max(2f, .22f * MathF.Min(a.Width, b.Width))
            && MathF.Max(b.Top - a.Bottom, a.Top - b.Bottom) <= cell * .16f
            && MathF.Abs(a.Center.Y - b.Center.Y) <= cell * .64f;
    }

    private static void ApplySpacingAdjustmentToLine(LineLayout line, float multiplier)
    {
        var clusters = line.LayoutClusters;
        if (clusters.Count < 2) return;
        float refSize = line.CellSize;
        float latinRef = MathF.Max(line.XHeight > 0f ? line.XHeight : refSize * 0.72f, refSize * 0.70f);
        float columnThreshold = refSize * 3.2f;

        var originalLefts = clusters.Select(c => c.Bounds.Left).ToArray();
        var originalRights = clusters.Select(c => c.Bounds.Right).ToArray();
        float cumulativeShift = 0f;

        for (int i = 1; i < clusters.Count; i++)
        {
            float rawGap = originalLefts[i] - originalRights[i - 1];
            if (rawGap > columnThreshold)
            {
                cumulativeShift = 0f;
                continue;
            }

            if (rawGap < 0f && SharesSpacingCell(clusters[i - 1].Bounds, clusters[i].Bounds, refSize, -rawGap))
            {
                if (MathF.Abs(cumulativeShift) > 0.0001f)
                    ApplyClusterTransform(clusters[i], Matrix3x2.CreateTranslation(cumulativeShift, 0f));
                continue;
            }

            float baseGap = MathF.Max(refSize * 0.12f, rawGap);
            float targetGap = baseGap * multiplier;
            // Keep the optical reset between the adjacent compact and loose
            // presets, fading its correction smoothly over each 15% interval.
            float blend = 1f - MathF.Abs(multiplier - 1f) / .15f;
            if (blend > 0f)
            {
                float optical = ComputePairTargetGap(
                    clusters[i - 1], clusters[i], rawGap, refSize, latinRef, clampedSpacing: 1f, useOpticalInset: true, out _);
                targetGap += blend * Math.Clamp(optical - baseGap, -0.1f * baseGap, 0.1f * baseGap);
            }
            targetGap = MathF.Max(1.5f, targetGap);

            cumulativeShift += targetGap - rawGap;
            if (MathF.Abs(cumulativeShift) > 0.0001f)
                ApplyClusterTransform(clusters[i], Matrix3x2.CreateTranslation(cumulativeShift, 0f));
        }
        UpdateLineBounds(line);
    }

    private static void HarmonizeParagraphs(List<LineLayout> lines, SmartScriptOptions options, float strength)
    {
        var paragraphs = GroupParagraphs(lines);
        bool explicitLineSpacing = MathF.Abs(options.LineSpacing - 1f) > 0.01f;
        float lineSpacing = Math.Clamp(options.LineSpacing, 0.8f, 2.0f);

        foreach (var para in paragraphs)
        {
            if (para.Count < 2) continue;
            para.Sort((a, b) => a.Bounds.Center.Y.CompareTo(b.Bounds.Center.Y));
            float medianLineH = para.Select(l => MathF.Max(l.CellSize, l.Bounds.Height)).OrderBy(h => h).ElementAt(para.Count / 2);

            var naturalPitches = new List<float>();
            for (int i = 1; i < para.Count; i++)
            {
                float pitch = para[i].Bounds.Center.Y - para[i - 1].Bounds.Center.Y;
                if (pitch > medianLineH * 0.5f) naturalPitches.Add(pitch);
            }
            naturalPitches.Sort();
            float medianPitch = naturalPitches.Count > 0 ? naturalPitches[naturalPitches.Count / 2] : medianLineH * 1.45f;
            float basePitch = MathF.Max(medianLineH * 1.45f, medianPitch);
            float targetPitch = basePitch * lineSpacing;

            float anchorY = para[0].Bounds.Center.Y;
            float yWeight = explicitLineSpacing ? MathF.Max(0.85f, strength) : 0.50f * strength;

            for (int i = 1; i < para.Count; i++)
            {
                float currentY = para[i].Bounds.Center.Y;
                float desiredY = anchorY + i * targetPitch;
                float dy = (desiredY - currentY) * yWeight;
                if (MathF.Abs(dy) >= 0.4f)
                    ApplyLineTranslation(para[i], 0f, dy);
            }

            if (options.LevelBaseline)
            {
                var lefts = para.Select(l => l.Bounds.Left).OrderBy(x => x).ToList();
                if (lefts[^1] - lefts[0] <= medianLineH * 0.85f)
                {
                    float targetLeft = lefts[lefts.Count / 2];
                    foreach (var line in para)
                    {
                        float dx = (targetLeft - line.Bounds.Left) * 0.50f * strength;
                        if (MathF.Abs(dx) >= 0.4f)
                            ApplyLineTranslation(line, dx, 0f);
                    }
                }
            }
        }
    }

    private static void ApplyLineSpacingAdjustment(List<LineLayout> lines, float multiplier, bool resetToStandard)
    {
        var paragraphs = GroupParagraphs(lines);
        foreach (var para in paragraphs)
        {
            if (para.Count < 2) continue;
            para.Sort((a, b) => a.Bounds.Center.Y.CompareTo(b.Bounds.Center.Y));
            float medianLineH = para.Select(l => MathF.Max(l.CellSize, l.Bounds.Height)).OrderBy(h => h).ElementAt(para.Count / 2);

            var naturalPitches = new List<float>();
            for (int i = 1; i < para.Count; i++)
            {
                float pitch = para[i].Bounds.Center.Y - para[i - 1].Bounds.Center.Y;
                if (pitch > 0f) naturalPitches.Add(pitch);
            }
            naturalPitches.Sort();
            float medianPitch = naturalPitches.Count > 0 ? naturalPitches[naturalPitches.Count / 2] : medianLineH * 1.45f;
            float targetPitch = resetToStandard
                ? medianLineH * 1.45f
                : MathF.Max(medianLineH * 1.05f, medianPitch * multiplier);

            float anchorY = para[0].Bounds.Center.Y;
            for (int i = 1; i < para.Count; i++)
            {
                float dy = (anchorY + i * targetPitch) - para[i].Bounds.Center.Y;
                if (MathF.Abs(dy) >= 0.4f)
                    ApplyLineTranslation(para[i], 0f, dy);
            }
        }
    }

    private static List<List<LineLayout>> GroupParagraphs(List<LineLayout> lines)
    {
        var sorted = lines.Where(l => !l.Bounds.IsEmpty).OrderBy(l => l.Bounds.Center.Y).ToList();
        var paragraphs = new List<List<LineLayout>>();
        foreach (var line in sorted)
        {
            float lineH = MathF.Max(line.CellSize, line.Bounds.Height);
            List<LineLayout> match = null;
            foreach (var para in paragraphs)
            {
                var prev = para[^1];
                float refH = MathF.Max(lineH, MathF.Max(prev.CellSize, prev.Bounds.Height));
                float dy = line.Bounds.Center.Y - prev.Bounds.Center.Y;
                bool xOverlap = line.Bounds.Left <= prev.Bounds.Right + refH * 2f
                    && prev.Bounds.Left <= line.Bounds.Right + refH * 2f;
                if (dy > 0f && dy <= refH * 3.5f && xOverlap)
                    match = para;
            }
            if (match is null) paragraphs.Add([line]);
            else match.Add(line);
        }
        return paragraphs;
    }

    // A short pen-up gap between the stem and one crossbar is common in 工.
    // Resolve layout ownership before spacing. Never close the gap or lock
    // extra pen samples. Both axes must be straight and the far end must
    // already touch a bar of the same color, layer and similar width.
    private readonly record struct WritingAxis(Vector2 Start, Vector2 End, float Span)
    {
        public static bool TryCreate(StrokeWork work, bool vertical, out WritingAxis axis)
        {
            axis = default;
            if (work.IsMicro || work.Positions.Length < 3) return false;
            var first = work.Positions[0];
            var last = work.Positions[^1];
            var d = last - first;
            float length = vertical ? d.Y : d.X;
            float span = MathF.Abs(length);
            if (span < 8f || MathF.Abs(vertical ? d.X : d.Y) > span * .25f || d.Length() < .9f * work.ArcLength)
                return false;
            axis = length > 0f ? new(first, last, span) : new(last, first, span);
            return true;
        }

        public float GapTo(WritingAxis bar, bool top)
        {
            if (bar.Span < .35f * Span || bar.Span > 1.5f * Span) return float.PositiveInfinity;
            var tip = top ? Start : End;
            float t = (tip.X - bar.Start.X) / bar.Span;
            if (t is < .20f or > .80f) return float.PositiveInfinity;
            float y = bar.Start.Y + t * (bar.End.Y - bar.Start.Y);
            return top ? tip.Y - y : y - tip.Y;
        }

        public bool Aligned(WritingAxis other)
        {
            float shorter = MathF.Min(Span, other.Span);
            float overlap = MathF.Min(End.X, other.End.X) - MathF.Max(Start.X, other.Start.X);
            return shorter >= .55f * MathF.Max(Span, other.Span) && overlap >= shorter * .60f;
        }
    }

    private static void AttachLooseBars(List<GlyphCluster> clusters)
    {
        if (clusters.Count < 2) return;
        var bars = new List<(GlyphCluster Group, WritingAxis Bar)>();
        foreach (var group in clusters)
            if (group.Strokes.Count == 1 && WritingAxis.TryCreate(group.Strokes[0], false, out var bar))
                bars.Add((group, bar));
        if (bars.Count == 0) return;

        // Require unique matches in both directions. A bar between two
        // equally plausible stems must not bind according to stroke order.
        const float tolerance = .75f;
        var offers = new List<(GlyphCluster Bar, GlyphCluster Body, float Gap)>();
        int checks = 200_000;
        foreach (var body in clusters)
        {
            if (body.Strokes.Count < 2) continue;
            foreach (var work in body.Strokes)
            {
                if (!WritingAxis.TryCreate(work, true, out var stem)) continue;
                bool? top = null;
                WritingAxis opposite = default;
                foreach (var candidate in body.Strokes)
                {
                    if (--checks < 0) return;
                    if (!JoinsBar(work, candidate) || !WritingAxis.TryCreate(candidate, false, out var cross)) continue;
                    bool atTop = candidate.Bounds.Center.Y < work.Bounds.Center.Y;
                    float gap = stem.GapTo(cross, atTop);
                    if (gap < -.075f * stem.Span || gap > .22f * stem.Span) continue;
                    if (top.HasValue) { top = null; break; }
                    top = atTop;
                    opposite = cross;
                }
                if (!top.HasValue) continue;
                GlyphCluster choice = null;
                float best = float.PositiveInfinity, runnerUp = float.PositiveInfinity;
                foreach (var (loose, bar) in bars)
                {
                    if (--checks < 0) return;
                    var stroke = loose.Strokes[0].Source;
                    if (stroke.InkLayerIndex != work.Source.InkLayerIndex ||
                        stroke.Attributes.EffectiveColor != work.Source.Attributes.EffectiveColor ||
                        !opposite.Aligned(bar)) continue;
                    float gap = stem.GapTo(bar, !top.Value);
                    if (!(gap > 0f && gap <= Math.Clamp(.22f * stem.Span, 2.5f, 24f))) continue;
                    if (gap < best) { runnerUp = best; best = gap; choice = loose; }
                    else runnerUp = MathF.Min(runnerUp, gap);
                }
                if (choice != null && runnerUp - best > tolerance) offers.Add((choice, body, best));
            }
        }

        foreach (var candidates in offers.GroupBy(o => o.Bar))
        {
            var winner = candidates.MinBy(o => o.Gap);
            if (candidates.Count(o => o.Gap <= winner.Gap + tolerance) != 1) continue;
            winner.Body.Strokes.Add(winner.Bar.Strokes[0]);
            winner.Body.Bounds = winner.Body.Bounds.Union(winner.Bar.Bounds);
            clusters.Remove(winner.Bar);
        }
    }

    private static List<GlyphCluster> ClusterGlyphs(List<StrokeWork> line, float cellSize, bool isCjkLine, bool optimizeCjk)
    {
        var ordered = line.OrderBy(w => w.Bounds.Left).ToList();
        var clusters = new List<GlyphCluster>();
        var micros = new List<StrokeWork>();

        // Pass 1: Overlapping strokes & tightly stacked vertical components.
        foreach (var work in ordered)
        {
            if (work.IsMicro)
            {
                micros.Add(work);
                continue;
            }

            int mergeTarget = -1;
            for (int i = clusters.Count - 1; i >= 0; i--)
            {
                var c = clusters[i];
                float xOverlap = MathF.Min(work.Bounds.Right, c.Bounds.Right) - MathF.Max(work.Bounds.Left, c.Bounds.Left);
                float minW = MathF.Min(work.Bounds.Width, c.Bounds.Width);
                float gap = work.Bounds.Left - c.Bounds.Right;
                float mergedWidth = MathF.Max(c.Bounds.Right, work.Bounds.Right) - MathF.Min(c.Bounds.Left, work.Bounds.Left);
                float yDist = MathF.Max(0f, MathF.Max(work.Bounds.Top - c.Bounds.Bottom, c.Bounds.Top - work.Bounds.Bottom));

                bool overlapMerge = minW > 0f && xOverlap >= 0.25f * minW && yDist <= cellSize * 0.75f;
                bool tightMerge = gap <= 0.08f * cellSize
                    && (!isCjkLine || (mergedWidth <= 1.15f * cellSize && yDist <= cellSize * 0.65f));
                if (overlapMerge || tightMerge)
                {
                    mergeTarget = i;
                    break;
                }
            }

            if (mergeTarget >= 0)
            {
                var c = clusters[mergeTarget];
                c.Strokes.Add(work);
                c.Bounds = c.Bounds.Union(work.Bounds);
                c.HasBodyStroke = true;
                // A stem may be sorted after both of its end bars. If so,
                // joining only the last bar creates a spurious spacing gap.
                if (work.Bounds.Width <= .40f * work.Bounds.Height)
                {
                    for (int j = mergeTarget - 1; j >= 0; j--)
                    {
                        var other = clusters[j];
                        if (other.Strokes.Count != 1 || !JoinsBar(work, other.Strokes[0])) continue;
                        c.Strokes.Add(other.Strokes[0]);
                        c.Bounds = c.Bounds.Union(other.Bounds);
                        clusters.RemoveAt(j);
                    }
                }
            }
            else
            {
                var c = new GlyphCluster { Bounds = work.Bounds, HasBodyStroke = true };
                c.Strokes.Add(work);
                clusters.Add(c);
            }
        }

        if (optimizeCjk) AttachLooseBars(clusters);

        // Pass 2: Attach diacritics/dots (Panache MotionMap shared motion); keep trailing punctuation standalone.
        int bodyClusterCount = clusters.Count;
        float lineMidY = 0f;
        if (bodyClusterCount > 0)
        {
            var mids = clusters.Select(c => c.Bounds.Center.Y).OrderBy(y => y).ToList();
            lineMidY = mids[mids.Count / 2];
        }

        foreach (var micro in micros)
        {
            if (bodyClusterCount == 0)
            {
                var standalone = new GlyphCluster
                {
                    Bounds = micro.Bounds,
                    HasBodyStroke = false,
                    Script = ClusterScript.Punctuation,
                };
                standalone.Strokes.Add(micro);
                clusters.Add(standalone);
                continue;
            }
            float mx = micro.Bounds.Center.X;
            int nearest = 0;
            float bestDist = float.MaxValue;
            for (int i = 0; i < bodyClusterCount; i++)
            {
                var b = clusters[i].Bounds;
                float dist = mx < b.Left ? b.Left - mx : mx > b.Right ? mx - b.Right : 0f;
                if (dist < bestDist)
                {
                    bestDist = dist;
                    nearest = i;
                }
            }

            bool attach = bestDist <= 0.14f * cellSize
                || (bestDist <= 0.24f * cellSize && micro.Bounds.Center.Y < lineMidY);
            if (attach)
            {
                clusters[nearest].Strokes.Add(micro);
                clusters[nearest].Bounds = clusters[nearest].Bounds.Union(micro.Bounds);
            }
            else
            {
                var punct = new GlyphCluster
                {
                    Bounds = micro.Bounds,
                    HasBodyStroke = false,
                    Script = ClusterScript.Punctuation,
                };
                punct.Strokes.Add(micro);
                clusters.Add(punct);
            }
        }

        clusters.Sort((a, b) => a.Bounds.Left.CompareTo(b.Bounds.Left));

        foreach (var cluster in clusters)
        {
            if (cluster.HasBodyStroke)
                cluster.HvRatio = ComputeClusterHvRatio(cluster);
        }

        // Pass 3: CJK left-right radical merging (e.g. 明 = 日+月, 好 = 女+子) across pure & mixed lines.
        if (optimizeCjk && clusters.Count >= 2)
        {
            int i = 0;
            while (i < clusters.Count - 1)
            {
                var a = clusters[i];
                var b = clusters[i + 1];
                if (!a.HasBodyStroke || !b.HasBodyStroke || !ShouldMergeRadicals(a, b, cellSize, isCjkLine))
                {
                    i++;
                    continue;
                }

                // Lookahead: if B pairs significantly more tightly with C, do not steal B into A.
                if (i + 2 < clusters.Count)
                {
                    var c = clusters[i + 2];
                    if (c.HasBodyStroke && ShouldMergeRadicals(b, c, cellSize, isCjkLine))
                    {
                        float gapAB = b.Bounds.Left - a.Bounds.Right;
                        float gapBC = c.Bounds.Left - b.Bounds.Right;
                        float widthAB = MathF.Max(a.Bounds.Right, b.Bounds.Right) - MathF.Min(a.Bounds.Left, b.Bounds.Left);
                        float widthBC = MathF.Max(b.Bounds.Right, c.Bounds.Right) - MathF.Min(b.Bounds.Left, c.Bounds.Left);
                        if (gapBC + 0.04f * cellSize < gapAB && widthBC <= widthAB + 0.12f * cellSize)
                        {
                            i++;
                            continue;
                        }
                    }
                }

                a.Strokes.AddRange(b.Strokes);
                a.Bounds = a.Bounds.Union(b.Bounds);
                a.HvRatio = ComputeClusterHvRatio(a);
                clusters.RemoveAt(i + 1);
            }
        }

        foreach (var cluster in clusters)
        {
            UpdateClusterMetrics(cluster);
            ClassifyClusterShape(cluster, cellSize);
            if (cluster.HasBodyStroke)
                cluster.HvRatio = ComputeClusterHvRatio(cluster);
        }

        ClassifyClusterScripts(clusters, cellSize, isCjkLine, optimizeCjk);
        return clusters;
    }

    private static float ComputeClusterHvRatio(GlyphCluster c)
    {
        float hvLength = 0f, totalLength = 0f;
        foreach (var w in c.Strokes)
        {
            if (w.IsMicro) continue;
            var pts = w.Positions;
            for (int i = 1; i < pts.Length; i++)
            {
                var d = pts[i] - pts[i - 1];
                float len = d.Length();
                if (len < 1f) continue;
                totalLength += len;
                float a = MathF.Abs(MathF.Atan2(MathF.Abs(d.Y), MathF.Abs(d.X)));
                if (a <= 15f * MathF.PI / 180f || a >= 75f * MathF.PI / 180f)
                    hvLength += len;
            }
        }
        return totalLength > 0f ? hvLength / totalLength : 0f;
    }

    private static void ClassifyClusterScripts(List<GlyphCluster> clusters, float cellSize, bool isCjkLine, bool optimizeCjk)
    {
        foreach (var c in clusters)
        {
            if (!c.HasBodyStroke)
            {
                c.Script = ClusterScript.Punctuation;
                c.IsCjkCluster = false;
                continue;
            }
            if (!optimizeCjk)
            {
                c.Script = ClusterScript.Latin;
                c.IsCjkCluster = false;
                continue;
            }

            float aspect = c.Bounds.Height > 4f ? c.Bounds.Width / c.Bounds.Height : 0f;
            bool isCjk = (c.Strokes.Count >= 2 && (c.HvRatio >= 0.48f || (aspect is >= 0.52f and <= 1.85f && c.HvRatio >= 0.35f)))
                || (c.HvRatio >= 0.65f && (c.Bounds.Width >= 0.42f * cellSize || c.IsFlatHorizontal))
                || (isCjkLine && c.IsFlatHorizontal);
            c.Script = isCjk ? ClusterScript.Cjk : ClusterScript.Latin;
        }

        // Single-pass context smoothing for ambiguous glyphs sandwiched by same-script neighbors.
        if (optimizeCjk)
        {
            var body = clusters.Where(c => c.HasBodyStroke).ToList();
            if (body.Count >= 3)
            {
                var snapshot = body.Select(c => c.Script).ToArray();
                for (int i = 1; i < body.Count - 1; i++)
                {
                    var prev = body[i - 1];
                    var curr = body[i];
                    var next = body[i + 1];
                    float gapL = curr.Bounds.Left - prev.Bounds.Right;
                    float gapR = next.Bounds.Left - curr.Bounds.Right;

                    if (snapshot[i - 1] == ClusterScript.Cjk && snapshot[i + 1] == ClusterScript.Cjk
                        && gapL < 0.65f * cellSize && gapR < 0.65f * cellSize)
                    {
                        curr.Script = ClusterScript.Cjk;
                    }
                    else if (snapshot[i - 1] == ClusterScript.Latin && snapshot[i + 1] == ClusterScript.Latin
                        && curr.Bounds.Width < 0.45f * cellSize
                        && gapL < 0.48f * cellSize && gapR < 0.48f * cellSize)
                    {
                        curr.Script = ClusterScript.Latin;
                    }
                }
            }
        }

        foreach (var c in clusters)
            c.IsCjkCluster = c.Script == ClusterScript.Cjk;
    }

    private static bool IsSideComponent(GlyphCluster side, GlyphCluster body)
    {
        var points = side.Strokes[0].Positions;
        return body.Strokes.Count >= 2 && IsSideComponent(side.Bounds, points[0], points[^1],
            side.Strokes.Count > 1, body.Bounds);
    }

    // A detached hook can be wider than the median stroke-based cell permits.
    // Use the tall body's height to judge the footprint of the complete glyph.
    internal static bool IsSideComponent(Rect a, Vector2 first, Vector2 last, bool multiple, Rect b)
    {
        float height = b.Height;
        float gap = MathF.Max(a.Left - b.Right, b.Left - a.Right);
        float width = MathF.Max(a.Right, b.Right) - MathF.Min(a.Left, b.Left);
        if (height <= 0f || gap > height * 0.08f
            || width < height * 0.66f || width > height * 1.24f
            || b.Width > height * 0.88f || a.Width > height * 0.60f
            || a.Height < height * 0.32f || a.Height > height * 0.77f
            || a.Top < b.Top - height * 0.04f || a.Bottom > b.Bottom + height * 0.04f)
            return false;

        if (multiple) return true;
        // Reject stems, punctuation and the usual single-pass Latin arches.
        if (a.Width < height * 0.22f) return false;
        float turn = MathF.Min(first.X, last.X) - a.Left;
        float other = a.Right - MathF.Max(first.X, last.X);
        return MathF.Max(turn, other) > a.Width * 0.58f && MathF.Abs(first.Y - last.Y) > a.Height * 0.58f;
    }

    private static bool ShouldMergeRadicals(GlyphCluster a, GlyphCluster b, float cellSize, bool isCjkLine)
    {
        float gap = b.Bounds.Left - a.Bounds.Right;
        if (gap >= 0.36f * cellSize) return false;

        float mergedWidth = MathF.Max(a.Bounds.Right, b.Bounds.Right) - MathF.Min(a.Bounds.Left, b.Bounds.Left);
        if (isCjkLine && (IsSideComponent(a, b) || IsSideComponent(b, a)))
            return true;
        if (mergedWidth > 1.28f * cellSize) return false;

        // Avoid merging two already-full-width square characters (allow a 3rd narrow radical).
        bool bothWide = a.Bounds.Width >= 0.58f * cellSize && b.Bounds.Width >= 0.58f * cellSize;
        bool allowThirdNarrowRadical = a.Strokes.Count >= 2
            && a.Bounds.Width < 0.85f * cellSize
            && b.Bounds.Width < 0.45f * cellSize
            && gap < 0.28f * cellSize;
        if (bothWide && !allowThirdNarrowRadical)
            return false;

        // Do not accidentally attach a standalone flat horizontal stroke ("一") unless overlapping vertically.
        bool aFlat = a.Bounds.Height < 0.30f * cellSize && a.Bounds.Width > 0.50f * cellSize;
        bool bFlat = b.Bounds.Height < 0.30f * cellSize && b.Bounds.Width > 0.50f * cellSize;
        if (aFlat || bFlat) return false;

        // CJK signature guard so English letter pairs (ll, ti, ab, he) never fuse into one glyph.
        bool aCjkLike = a.HvRatio >= 0.68f || a.Strokes.Count >= 2;
        bool bCjkLike = b.HvRatio >= 0.68f || b.Strokes.Count >= 2;
        if (!(aCjkLike && bCjkLike))
            return false;

        float yOverlap = MathF.Min(a.Bounds.Bottom, b.Bounds.Bottom) - MathF.Max(a.Bounds.Top, b.Bounds.Top);
        float minH = MathF.Min(a.Bounds.Height, b.Bounds.Height);
        float centerDiff = MathF.Abs(a.Bounds.Center.Y - b.Bounds.Center.Y);
        return (minH > 0f && yOverlap >= 0.35f * minH) || centerDiff <= 0.35f * cellSize;
    }

    private static void ClassifyClusterShape(GlyphCluster cluster, float cellSize)
    {
        float w = cluster.Bounds.Width;
        float h = cluster.Bounds.Height;
        cluster.IsFlatHorizontal = h < 0.45f * cellSize && w > 1.5f * h;
        cluster.IsNarrowVertical = w < 0.30f * cellSize && h >= 0.65f * cellSize;
    }

    private static bool IsFlatStroke(Rect bounds) =>
        bounds.Height < 0.35f * bounds.Width && bounds.Width >= 18f;

    private static void UpdateClusterMetrics(GlyphCluster cluster)
    {
        var bounds = Rect.Empty;
        var ys = new List<float>();
        float weightedY = 0f;
        float totalLen = 0f;
        foreach (var work in cluster.Strokes)
        {
            bounds = bounds.Union(work.Bounds);
            if (!work.IsMicro || !cluster.HasBodyStroke)
            {
                var pts = work.Positions;
                for (int i = 0; i < pts.Length; i++) ys.Add(pts[i].Y);
                for (int i = 1; i < pts.Length; i++)
                {
                    float len = Vector2.Distance(pts[i - 1], pts[i]);
                    if (len > 0f)
                    {
                        weightedY += (pts[i - 1].Y + pts[i].Y) * 0.5f * len;
                        totalLen += len;
                    }
                }
            }
        }
        cluster.Bounds = bounds;
        cluster.InkCentroidY = totalLen > 1e-4f ? weightedY / totalLen : (bounds.IsEmpty ? 0f : bounds.Center.Y);
        if (ys.Count == 0)
        {
            cluster.BaselineY = bounds.Bottom;
            return;
        }
        ys.Sort();
        int idx = Math.Clamp((int)MathF.Floor((ys.Count - 1) * 0.92f), 0, ys.Count - 1);
        cluster.BaselineY = ys[idx];
    }

    private static void UpdateLineBounds(LineLayout line)
    {
        var b = Rect.Empty;
        foreach (var c in line.Clusters)
            b = b.Union(c.Bounds);
        line.Bounds = b;
    }

    private static bool TryFitTrimmedLine(List<Vector2> samples, out float slope, out float intercept)
    {
        slope = 0f;
        intercept = 0f;
        if (samples.Count < 2) return false;
        if (!TryLeastSquares(samples, out slope, out intercept)) return false;
        if (samples.Count < 5) return true;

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

    private static void ApplyLineTranslation(LineLayout line, float dx, float dy)
    {
        var t = Matrix3x2.CreateTranslation(dx, dy);
        foreach (var cluster in line.Clusters)
            ApplyClusterTransform(cluster, t);
        UpdateLineBounds(line);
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

    private static InkStroke RebuildStroke(
        InkStroke source,
        Vector2[] refinedPositions,
        float strength,
        bool preserveOriginalWidths,
        StyleProfile profile = default)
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
        bool hasHardwarePressure = source.UsesHardwarePressure;
        if (!hasHardwarePressure)
        {
            for (int i = 0; i < n; i++)
                if (source.Points[i].HasPressure) { hasHardwarePressure = true; break; }
        }

        float[] styledWidths = null;
        float[] hardwareWidths = null;
        float[] speedScale = null;
        if (profile.UseCustomWidth && !preserveOriginalWidths && source.Attributes.PressureCurve != PressureCurve.Const && n >= 3)
        {
            styledWidths = ComputeStyleWidthProfile(source, refinedPositions, profile, strength, hasHardwarePressure);
        }
        else
        {
            bool smoothHardware = hasHardwarePressure && !preserveOriginalWidths
                && source.Attributes.PressureCurve != PressureCurve.Const && n >= 5;
            bool modulateSpeed = !preserveOriginalWidths && !hasHardwarePressure
                && source.Attributes.TaperKind != TaperKind.None
                && source.Attributes.PressureCurve != PressureCurve.Const && n >= 4;
            hardwareWidths = smoothHardware ? SmoothHardwareWidths(source, strength) : null;
            speedScale = modulateSpeed ? ComputeSpeedWidthScale(refinedPositions, source.Attributes.BaseWidth, strength) : null;
        }

        for (int i = 0; i < n; i++)
        {
            var orig = source.Points[i];
            var pos = refinedPositions[i];
            float width = styledWidths is not null
                ? styledWidths[i]
                : hardwareWidths is not null
                    ? hardwareWidths[i]
                    : speedScale is not null ? MathF.Max(0.25f, orig.Width * speedScale[i]) : orig.Width;
            points[i] = new InkPoint(pos.X, pos.Y, orig.Pressure, width, orig.TimeMs, orig.HasPressure, orig.TiltX, orig.TiltY);
        }
        copy.RestorePoints(points);
        copy.Complete();
        return copy;
    }

    private static CalligraphyStrokeKind ClassifyCalligraphyStroke(Vector2[] pts, float baseWidth)
    {
        if (pts.Length < 3) return CalligraphyStrokeKind.Curved;
        var delta = pts[^1] - pts[0];
        float chord = delta.Length();
        float arc = 0f;
        for (int i = 1; i < pts.Length; i++) arc += Vector2.Distance(pts[i - 1], pts[i]);
        if (arc < MathF.Max(8f, baseWidth * 2.5f) || chord < 1e-3f)
            return CalligraphyStrokeKind.Curved;

        if (chord / arc < 0.80f)
        {
            float minLeg = MathF.Max(6f, baseWidth * 2f);
            int mid = pts.Length / 2;
            var incoming = pts[mid] - pts[0];
            var outgoing = pts[^1] - pts[mid];
            if (IsCjkFoldCorner(incoming, outgoing, minLeg))
                return CalligraphyStrokeKind.Fold;
            return CalligraphyStrokeKind.Curved;
        }

        float angle = MathF.Atan2(delta.Y, delta.X) * (180f / MathF.PI);
        float abs = MathF.Abs(angle);
        if (abs <= 22f || abs >= 158f) return CalligraphyStrokeKind.Horizontal;
        if (MathF.Abs(abs - 90f) <= 22f) return CalligraphyStrokeKind.Vertical;
        if (angle is > 112f and < 158f) return CalligraphyStrokeKind.PieSweep;
        if (angle is > 22f and < 68f) return CalligraphyStrokeKind.NaPress;
        return CalligraphyStrokeKind.Curved;
    }

    private static float[] ComputeStyleWidthProfile(
        InkStroke source,
        Vector2[] refinedPositions,
        StyleProfile profile,
        float strength,
        bool hasHardwarePressure)
    {
        int n = refinedPositions.Length;
        float baseWidth = MathF.Max(0.5f, source.Attributes.BaseWidth);
        var widths = new float[n];

        if (profile.UniformPull > 0f)
        {
            // Rounded style: plump, consistent marker-like width with softly rounded ends.
            float target = baseWidth * 1.02f;
            float pull = Math.Clamp(profile.UniformPull * strength, 0f, 0.90f);
            for (int i = 0; i < n; i++)
            {
                float origW = source.Points[i].Width > 0.1f ? source.Points[i].Width : baseWidth;
                float blended = origW + (target - origW) * pull;
                float endFactor = (i == 0 || i == n - 1) ? 1f - 0.06f * strength : 1f;
                widths[i] = MathF.Max(0.25f, Math.Clamp(blended * endFactor, baseWidth * profile.MinScale, baseWidth * profile.MaxScale));
            }
            return widths;
        }

        var cum = CumulativeLengths(refinedPositions);
        float totalLen = cum[^1];
        if (totalLen <= baseWidth * 2f)
        {
            for (int i = 0; i < n; i++) widths[i] = MathF.Max(0.25f, source.Points[i].Width);
            return widths;
        }

        var kind = ClassifyCalligraphyStroke(refinedPositions, baseWidth);
        float reach = MathF.Min(baseWidth * 2.8f, totalLen * 0.24f);
        float ramp = Smoothstep((totalLen / baseWidth - 2.5f) / 4.5f);
        float[] baseWidths = hasHardwarePressure && n >= 5 ? SmoothHardwareWidths(source, strength) : null;
        int back = 0;
        int ahead = 0;

        for (int i = 0; i < n; i++)
        {
            float s = cum[i];
            float frac = s / totalLen;
            var a = SampleAtArc(refinedPositions, cum, MathF.Max(0f, s - reach), ref back);
            var b = SampleAtArc(refinedPositions, cum, MathF.Min(totalLen, s + reach), ref ahead);
            var vIn = refinedPositions[i] - a;
            var vOut = b - refinedPositions[i];
            float norm = vIn.Length() * vOut.Length();
            float turn = norm > 1e-3f ? Math.Clamp(1f - Vector2.Dot(vIn, vOut) / norm, 0f, 1f) : 0f;

            var chord = b - a;
            float chordLen = chord.Length();
            float dirX = chordLen > 1e-3f ? chord.X / chordLen : 1f;
            float dirY = chordLen > 1e-3f ? chord.Y / chordLen : 0f;
            float dirLoad = profile.VerticalBoost * (dirY * dirY) + profile.HorizontalSlim * (dirX * dirX);

            float entry = Smoothstep(s / MathF.Max(1f, 1.5f * reach));
            float exitWindow = kind == CalligraphyStrokeKind.PieSweep
                ? MathF.Max(reach, totalLen * 0.38f)
                : MathF.Max(1f, 2.2f * reach);
            float exit = Smoothstep((totalLen - s) / exitWindow);
            float speed = entry * exit * (1f - turn);

            float strokeAccent = 0f;
            if (kind == CalligraphyStrokeKind.NaPress)
            {
                float d = (frac - 0.72f) / 0.16f;
                strokeAccent = 0.16f * MathF.Exp(-d * d);
            }

            float load = profile.EntryWeight * (1f - entry)
                + profile.CornerWeight * turn
                + profile.MidWeight * speed
                + profile.ExitTaper * (1f - exit)
                + dirLoad
                + strokeAccent;
            float styleScale = Math.Clamp(1f + strength * ramp * load, profile.MinScale, profile.MaxScale);

            if (hasHardwarePressure)
            {
                float hw = baseWidths is not null ? baseWidths[i] : source.Points[i].Width;
                widths[i] = MathF.Max(0.25f, hw * (1f + (styleScale - 1f) * 0.48f));
            }
            else
            {
                float refW = source.Attributes.TaperKind == TaperKind.None
                    ? baseWidth
                    : MathF.Max(baseWidth * 0.5f, source.Points[i].Width > 0.1f ? source.Points[i].Width * 0.35f + baseWidth * 0.65f : baseWidth);
                widths[i] = MathF.Max(0.25f, refW * styleScale);
            }
        }
        return widths;
    }

    private static float[] SmoothHardwareWidths(InkStroke source, float strength)
    {
        int n = source.Count;
        var smoothed = new float[n];
        smoothed[0] = source.Points[0].Width;
        smoothed[n - 1] = source.Points[n - 1].Width;
        float blend = Math.Clamp(0.38f * strength, 0f, 0.45f);
        for (int i = 1; i < n - 1; i++)
        {
            float w0 = source.Points[Math.Max(0, i - 2)].Width;
            float w1 = source.Points[i - 1].Width;
            float w2 = source.Points[i].Width;
            float w3 = source.Points[i + 1].Width;
            float w4 = source.Points[Math.Min(n - 1, i + 2)].Width;
            float gauss = (w0 + 4f * w1 + 6f * w2 + 4f * w3 + w4) / 16f;
            smoothed[i] = MathF.Max(0.25f, w2 + (gauss - w2) * blend);
        }
        return smoothed;
    }

    private static bool HasShiftAbove(InkStroke original, InkStroke updated, float thresholdSq)
    {
        if (original.Count != updated.Count) return true;
        for (int i = 0; i < original.Count; i++)
            if (Vector2.DistanceSquared(original.Points[i].Position, updated.Points[i].Position) > thresholdSq)
                return true;
        return false;
    }

    private static float[] ComputeSpeedWidthScale(Vector2[] points, float baseWidth, float strength)
    {
        int n = points.Length;
        if (n < 3 || baseWidth <= 1.35f) return null;

        var cum = CumulativeLengths(points);
        float totalLen = cum[^1];
        if (totalLen <= baseWidth * 3f) return null;

        float reach = MathF.Min(baseWidth * 2.8f, totalLen * 0.24f);
        float ramp = Smoothstep((totalLen / MathF.Max(1f, baseWidth) - 3f) / 5f);
        var scale = new float[n];
        int back = 0;
        int ahead = 0;

        for (int i = 0; i < n; i++)
        {
            float s = cum[i];
            var a = SampleAtArc(points, cum, MathF.Max(0f, s - reach), ref back);
            var b = SampleAtArc(points, cum, MathF.Min(totalLen, s + reach), ref ahead);
            var vIn = points[i] - a;
            var vOut = b - points[i];
            float norm = vIn.Length() * vOut.Length();
            float turn = norm > 1e-3f ? Math.Clamp(1f - Vector2.Dot(vIn, vOut) / norm, 0f, 1f) : 0f;
            float entry = Smoothstep(s / (1.6f * reach));
            float exit = Smoothstep((totalLen - s) / (2.0f * reach));
            float speed = entry * exit * (1f - turn);
            float load = 0.07f * (1f - entry) + 0.10f * turn - 0.06f * speed - 0.24f * (1f - exit);
            scale[i] = Math.Clamp(1f + strength * ramp * load, 0.74f, 1.18f);
        }
        return scale;
    }

    private static Vector2 SampleAtArc(Vector2[] points, float[] cum, float s, ref int cursor)
    {
        int last = points.Length - 1;
        while (cursor < last - 1 && cum[cursor + 1] <= s)
            cursor++;
        if (cursor >= last) return points[last];
        float span = cum[cursor + 1] - cum[cursor];
        if (span <= 1e-6f) return points[cursor];
        float t = Math.Clamp((s - cum[cursor]) / span, 0f, 1f);
        return Vector2.Lerp(points[cursor], points[cursor + 1], t);
    }

    private static float Smoothstep(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return t * t * (3f - 2f * t);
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
