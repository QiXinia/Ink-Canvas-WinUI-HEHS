using System.Diagnostics;
using System.Numerics;
using InkCanvas.Core.Ink;
using InkCanvas.Ink;
using Xunit;

namespace InkCanvas.Core.Tests;

public sealed class SmartScriptTests
{
    [Fact]
    public void RefineStrokeGeometrySmoothsJitterAndPreservesSharpCorner()
    {
        // Build an L-shape with jitter along both legs and a crisp 90-degree corner at (100, 20).
        var raw = new List<Vector2>();
        for (int i = 0; i <= 10; i++)
        {
            float y = 20f + (i is > 0 and < 10 ? (i % 2 == 0 ? 3.5f : -3.5f) : 0f);
            raw.Add(new Vector2(i * 10f, y));
        }
        for (int i = 1; i <= 10; i++)
        {
            float x = 100f + (i < 10 ? (i % 2 == 0 ? 3.5f : -3.5f) : 0f);
            raw.Add(new Vector2(x, 20f + i * 10f));
        }

        var refined = SmartScriptEngine.RefineStrokeGeometry(raw, baseWidth: 3f, strength: 0.9f);
        Assert.Equal(raw.Count, refined.Length);
        Assert.Equal(raw[0], refined[0]);
        Assert.Equal(raw[^1], refined[^1]);

        // Horizontal leg jitter should be substantially reduced.
        float rawJitter = 0f, refinedJitter = 0f;
        for (int i = 1; i < 10; i++)
        {
            rawJitter += MathF.Abs(raw[i].Y - 20f);
            refinedJitter += MathF.Abs(refined[i].Y - 20f);
        }
        Assert.True(refinedJitter < rawJitter * 0.65f,
            $"Expected refined jitter ({refinedJitter}) < 65% of raw ({rawJitter})");

        // The 90-degree corner stays close to (100, 20).
        Assert.True(Vector2.Distance(refined[10], new Vector2(100f, 20f)) < 5f);
    }

    [Fact]
    public void RefineStrokesLevelsTiltedLineAndIgnoresNonHandwriting()
    {
        // Four glyphs along an upward-tilted line (slope ~ -0.18, ~ -10.2 deg).
        var line = new List<InkStroke>();
        for (int g = 0; g < 4; g++)
        {
            float baseX = 40f + g * 55f;
            float baseY = 200f - g * 10f;
            line.Add(MakeGlyphStroke(baseX, baseY, 26f, 34f));
        }

        var highlighter = new InkStroke(new StrokeAttributes { BaseWidth = 14f, IsHighlighter = true, TaperKind = TaperKind.None });
        for (int i = 0; i < 8; i++) highlighter.AddPoint(40f + i * 20f, 180f, 0.5f, i * 10f);
        highlighter.Complete();

        var longLine = new InkStroke(new StrokeAttributes { BaseWidth = 3f, TaperKind = TaperKind.None });
        for (int i = 0; i < 10; i++) longLine.AddPoint(i * 40f, 300f, 0.5f, i * 10f);
        longLine.Complete();

        var input = new List<InkStroke>(line) { highlighter, longLine };
        var refined = SmartScriptEngine.RefineStrokes(input, SmartScriptMode.Strong);
        Assert.NotNull(refined);

        // Highlighter and long divider line must remain untouched.
        Assert.Same(highlighter, refined[4]);
        Assert.Same(longLine, refined[5]);

        // Vertical spread of glyph bottoms should decrease significantly after leveling.
        float rawSpread = BottomSpread(line);
        float refinedSpread = BottomSpread(refined.Take(4).ToArray());
        Assert.True(refinedSpread < rawSpread * 0.45f,
            $"Expected refined baseline spread ({refinedSpread}) < 45% of raw ({rawSpread})");
    }

    [Fact]
    public void OnlineRefinementIsFast()
    {
        var strokes = new List<InkStroke>(20);
        for (int i = 0; i < 20; i++)
            strokes.Add(MakeGlyphStroke(20f + i * 38f, 160f + MathF.Sin(i) * 6f, 22f, 28f));

        // Warmup JIT
        _ = SmartScriptEngine.RefineStrokes(strokes, SmartScriptMode.Balanced);

        var sw = Stopwatch.StartNew();
        var refined = SmartScriptEngine.RefineStrokes(strokes, SmartScriptMode.Balanced);
        sw.Stop();

        Assert.NotNull(refined);
        Assert.True(sw.ElapsedMilliseconds < 50, $"Smart Script took {sw.ElapsedMilliseconds}ms for 20 strokes");
    }

    [Fact]
    public void InkControllerSelectionSmartScriptSupportsUndoAndRedo()
    {
        var controller = new InkController();
        var s1 = MakeGlyphStroke(40f, 200f, 24f, 30f);
        var s2 = MakeGlyphStroke(95f, 192f, 24f, 30f);
        var s3 = MakeGlyphStroke(150f, 184f, 24f, 30f);
        controller.Document.AddRange(new[] { s1, s2, s3 });
        controller.Selection.AddRange(new[] { s1, s2, s3 });

        Assert.True(controller.HasHandwritingSelection);
        Assert.True(controller.RefineSelectionWithSmartScript(SmartScriptMode.Strong));

        var afterRefine = controller.Document.Strokes.ToArray();
        Assert.Equal(3, afterRefine.Length);
        Assert.True(BottomSpread(afterRefine) < BottomSpread(new[] { s1, s2, s3 }));

        // Undo restores exact original stroke instances.
        controller.History.Undo();
        Assert.Contains(s1, controller.Document.Strokes);
        Assert.Contains(s2, controller.Document.Strokes);
        Assert.Contains(s3, controller.Document.Strokes);

        // Redo reapplies refined strokes.
        controller.History.Redo();
        Assert.DoesNotContain(s1, controller.Document.Strokes);
        Assert.Equal(3, controller.Document.Strokes.Count);
    }

    [Fact]
    public void CjkLeftRightRadicalStaysGroupedWhileSeparateCharactersStayDistinct()
    {
        // Construct two left-right Chinese characters:
        // Char 1 "明" around X=[40..84], Y=[100..146]: left radical "日" [40..57], right radical "月" [66..84] (gap=9, cell~46).
        // Char 2 "好" around X=[114..158], Y=[102..148]: left radical "女" [114..131], right radical "子" [140..158] (gap=9).
        // Inter-character gap between 明 and 好 is 30 (> 0.36 * 46 = 16.5).
        var ri = MakeBoxCharStroke(40, 100, 17, 46);
        var yue = MakeBoxCharStroke(66, 100, 18, 46);
        var nv = MakeBoxCharStroke(114, 102, 17, 46);
        var zi = MakeBoxCharStroke(140, 102, 18, 46);

        var options = SmartScriptOptions.FromSettings(
            SmartScriptMode.Strong,
            characterSpacing: 1.4f,
            lineSpacing: 1.0f,
            straightenStrokes: true,
            alignLines: true);

        var refined = SmartScriptEngine.RefineStrokes(new[] { ri, yue, nv, zi }, options);
        Assert.NotNull(refined);

        // Radicals within "明" and "好" must stay grouped (preserving their raw internal Bounds gap).
        float rawMingGap = yue.Bounds.Left - ri.Bounds.Right;
        float rawHaoGap = zi.Bounds.Left - nv.Bounds.Right;
        float mingInternalGap = refined[1].Bounds.Left - refined[0].Bounds.Right;
        float haoInternalGap = refined[3].Bounds.Left - refined[2].Bounds.Right;
        float interCharGap = refined[2].Bounds.Left - refined[1].Bounds.Right;

        Assert.InRange(mingInternalGap, rawMingGap - 2f, rawMingGap + 2f);
        Assert.InRange(haoInternalGap, rawHaoGap - 2f, rawHaoGap + 2f);
        // Meanwhile inter-character gap between 明 and 好 expands noticeably beyond the internal radical gap.
        Assert.True(interCharGap > 10f, $"Expected distinct inter-character gap, got {interCharGap}");
        Assert.True(interCharGap > mingInternalGap * 1.4f, $"Expected interCharGap ({interCharGap}) > 1.4 * mingInternalGap ({mingInternalGap})");
    }

    [Fact]
    public void CjkHorizontalStrokeAndRightAngleCornerAreStraightenedAndPreserved()
    {
        // Jittered 横折 (┐): horizontal (20,40)->(80,40) then vertical (80,40)->(80,100).
        var fold = new List<Vector2>();
        for (int i = 0; i <= 8; i++)
        {
            float y = 40f + (i is > 0 and < 8 ? (i % 2 == 0 ? 2.5f : -2.5f) : 0f);
            fold.Add(new Vector2(20f + i * 7.5f, y));
        }
        for (int i = 1; i <= 8; i++)
        {
            float x = 80f + (i < 8 ? (i % 2 == 0 ? 2.5f : -2.5f) : 0f);
            fold.Add(new Vector2(x, 40f + i * 7.5f));
        }

        var refinedFold = SmartScriptEngine.RefineStrokeGeometry(fold, baseWidth: 3f, strength: 0.9f, straightenStrokes: true, optimizeCjk: true);
        Assert.True(Vector2.Distance(refinedFold[8], new Vector2(80f, 40f)) < 4f);
        float rawLegErr = Enumerable.Range(1, 7).Sum(i => MathF.Abs(fold[i].Y - 40f));
        float refinedLegErr = Enumerable.Range(1, 7).Sum(i => MathF.Abs(refinedFold[i].Y - 40f));
        Assert.True(refinedLegErr < rawLegErr * 0.45f, $"Expected straightened horizontal leg: {refinedLegErr} vs {rawLegErr}");

        // Flat horizontal character "一" alongside two square characters must NOT be scaled vertically into a tall block.
        var c1 = MakeBoxCharStroke(30, 100, 42, 42);
        var yi = MakeJitteredHorizontalStroke(92, 126, 44, 3f);
        var c2 = MakeBoxCharStroke(156, 100, 42, 42);
        var refinedLine = SmartScriptEngine.RefineStrokes(new[] { c1, yi, c2 }, SmartScriptOptions.FromMode(SmartScriptMode.Strong));
        Assert.NotNull(refinedLine);

        // "一" stays flat (no vertical inflation) and moves closer to the square characters' vertical midline.
        Assert.True(refinedLine[1].Bounds.Height <= yi.Bounds.Height + 2f);
        float rawMidDiff = MathF.Abs(yi.Bounds.Center.Y - c1.Bounds.Center.Y);
        float refinedMidDiff = MathF.Abs(refinedLine[1].Bounds.Center.Y - refinedLine[0].Bounds.Center.Y);
        Assert.True(refinedMidDiff < rawMidDiff, $"Expected flat '一' to align closer to midline: {refinedMidDiff} vs {rawMidDiff}");
    }

    [Fact]
    public void CharacterSpacingAdjustsGapWhilePreservingIntentionalSpaces()
    {
        // Four glyphs: [0..40], [50..90] (gap 10), [100..140] (gap 10), [210..250] (intentional word space = 70).
        var s1 = MakeBoxCharStroke(0, 100, 40, 40);
        var s2 = MakeBoxCharStroke(50, 100, 40, 40);
        var s3 = MakeBoxCharStroke(100, 100, 40, 40);
        var s4 = MakeBoxCharStroke(210, 100, 40, 40);
        var input = new[] { s1, s2, s3, s4 };

        var wider = SmartScriptEngine.AdjustSpacing(input, characterSpacingMultiplier: 1.4f);
        var tighter = SmartScriptEngine.AdjustSpacing(input, characterSpacingMultiplier: 0.75f);
        Assert.NotNull(wider);
        Assert.NotNull(tighter);

        float rawGap12 = s2.Bounds.Left - s1.Bounds.Right;
        float widerGap12 = wider[1].Bounds.Left - wider[0].Bounds.Right;
        float tighterGap12 = tighter[1].Bounds.Left - tighter[0].Bounds.Right;
        float widerWordSpace = wider[3].Bounds.Left - wider[2].Bounds.Right;

        Assert.True(widerGap12 > rawGap12 * 1.3f, $"Expected wider gap > {rawGap12 * 1.3f}, got {widerGap12}");
        Assert.True(tighterGap12 < rawGap12 * 0.85f, $"Expected tighter gap < {rawGap12 * 0.85f}, got {tighterGap12}");
        // Intentional large word space remains substantially larger than regular inter-char gap.
        Assert.True(widerWordSpace > widerGap12 * 3f, $"Expected intentional space preserved: word={widerWordSpace}, char={widerGap12}");
    }

    [Fact]
    public void MultiLineParagraphAdjustsLineSpacingAndAlignsLeftMargin()
    {
        // Three lines with slightly uneven left margins (40, 56, 36) and baseline pitches (64, 66).
        var l1a = MakeBoxCharStroke(40, 100, 38, 38);
        var l1b = MakeBoxCharStroke(92, 100, 38, 38);
        var l2a = MakeBoxCharStroke(56, 164, 38, 38);
        var l2b = MakeBoxCharStroke(108, 164, 38, 38);
        var l3a = MakeBoxCharStroke(36, 230, 38, 38);
        var l3b = MakeBoxCharStroke(88, 230, 38, 38);
        var all = new[] { l1a, l1b, l2a, l2b, l3a, l3b };

        var expanded = SmartScriptEngine.RefineStrokes(all, SmartScriptOptions.FromSettings(
            SmartScriptMode.Strong, characterSpacing: 1f, lineSpacing: 1.45f, straightenStrokes: true, alignLines: true));
        Assert.NotNull(expanded);

        float rawPitch = l3a.Bounds.Center.Y - l1a.Bounds.Center.Y;
        float expandedPitch = expanded[4].Bounds.Center.Y - expanded[0].Bounds.Center.Y;
        Assert.True(expandedPitch > rawPitch * 1.25f, $"Expected expanded paragraph pitch: {expandedPitch} vs {rawPitch}");

        float rawLeftSpread = new[] { l1a, l2a, l3a }.Max(s => s.Bounds.Left) - new[] { l1a, l2a, l3a }.Min(s => s.Bounds.Left);
        float refinedLeftSpread = new[] { expanded[0], expanded[2], expanded[4] }.Max(s => s.Bounds.Left)
            - new[] { expanded[0], expanded[2], expanded[4] }.Min(s => s.Bounds.Left);
        Assert.True(refinedLeftSpread < rawLeftSpread, $"Expected left margin aligned: {refinedLeftSpread} vs {rawLeftSpread}");
    }

    [Fact]
    public void InkControllerAdjustSelectionSpacingSupportsUndoAndRedo()
    {
        var controller = new InkController();
        var s1 = MakeBoxCharStroke(20, 100, 36, 36);
        var s2 = MakeBoxCharStroke(66, 100, 36, 36);
        var s3 = MakeBoxCharStroke(112, 100, 36, 36);
        controller.Document.AddRange(new[] { s1, s2, s3 });
        controller.Selection.AddRange(new[] { s1, s2, s3 });

        float beforeGap = s2.Bounds.Left - s1.Bounds.Right;
        Assert.True(controller.AdjustSelectionSpacing(characterSpacing: 1.35f));
        var expanded = controller.Selection.OrderBy(s => s.Bounds.Left).ToArray();
        float afterGap = expanded[1].Bounds.Left - expanded[0].Bounds.Right;
        Assert.True(afterGap > beforeGap + 2f);
        // Geometry count/shape preserved identically.
        Assert.Equal(s2.Count, expanded[1].Count);

        controller.History.Undo();
        Assert.Contains(s2, controller.Document.Strokes);
        controller.History.Redo();
        Assert.DoesNotContain(s2, controller.Document.Strokes);
    }

    [Fact]
    public void OpticalSpacingCompressesAiryCjkPairsMoreThanDenseSquarePairs()
    {
        // Dense pair "国田" (40x40 boxes, gap=14) vs airy pair "一二" (same X footprint & gap=14, no shared Y ink rows).
        var guo = MakeBoxCharStroke(20, 100, 40, 40);
        var tian = MakeBoxCharStroke(74, 100, 40, 40);
        var yi = MakeJitteredHorizontalStroke(220, 120, 40, 0.5f);
        var erTop = MakeJitteredHorizontalStroke(274, 108, 40, 0.5f);
        var erBot = MakeJitteredHorizontalStroke(274, 132, 40, 0.5f);

        var refined = SmartScriptEngine.RefineStrokes(
            new[] { guo, tian, yi, erTop, erBot },
            SmartScriptOptions.FromMode(SmartScriptMode.Strong));
        Assert.NotNull(refined);

        float denseGap = refined[1].Bounds.Left - refined[0].Bounds.Right;
        float airyGap = MathF.Min(refined[3].Bounds.Left, refined[4].Bounds.Left) - refined[2].Bounds.Right;
        Assert.True(airyGap > 2f, $"Airy CJK pair must not collide, got {airyGap}");
        Assert.True(airyGap < denseGap - 2f,
            $"Expected airy pair gap ({airyGap}) < dense pair gap ({denseGap}) - 2");
    }

    [Fact]
    public void MixedCjkAndLatinLineAddsScriptBoundaryBreathingRoomAndPreservesWords()
    {
        var zhong = MakeBoxCharStroke(20, 100, 40, 40);
        var a = MakeCurvedLatinGlyphStroke(68, 140, 18, 28);
        var b = MakeCurvedLatinGlyphStroke(94, 140, 18, 28);
        var wen = MakeBoxCharStroke(120, 100, 40, 40);

        var refined = SmartScriptEngine.RefineStrokes(
            new[] { zhong, a, b, wen },
            SmartScriptOptions.FromMode(SmartScriptMode.Strong));
        Assert.NotNull(refined);

        float cjkToLatinGap = refined[1].Bounds.Left - refined[0].Bounds.Right;
        float latinWordGap = refined[2].Bounds.Left - refined[1].Bounds.Right;
        float latinToCjkGap = refined[3].Bounds.Left - refined[2].Bounds.Right;

        Assert.True(latinWordGap > 0f, $"Latin letters must stay distinct, got {latinWordGap}");
        Assert.True(cjkToLatinGap > latinWordGap + 1.5f,
            $"Expected CJK->Latin gap ({cjkToLatinGap}) > intra-word gap ({latinWordGap}) + 1.5");
        Assert.True(latinToCjkGap > latinWordGap + 1.5f,
            $"Expected Latin->CJK gap ({latinToCjkGap}) > intra-word gap ({latinWordGap}) + 1.5");
    }

    [Fact]
    public void LatinAscendersAndDescendersPreserveTypographicZones()
    {
        // Baseline y=200, xHeight=28. 'h' is ascender (height 50); 'p' is descender (bottom 218).
        var a = MakeCurvedLatinGlyphStroke(20, 200, 22, 28);
        var h = MakeCurvedLatinGlyphStroke(50, 200, 22, 50);
        var e = MakeCurvedLatinGlyphStroke(80, 200, 22, 28);
        var pLoop = MakeCurvedLatinGlyphStroke(110, 200, 22, 28);
        var pTail = MakeVerticalStemStroke(112, 174, 218);
        var o = MakeCurvedLatinGlyphStroke(140, 200, 22, 28);

        var refined = SmartScriptEngine.RefineStrokes(
            new[] { a, h, e, pLoop, pTail, o },
            SmartScriptOptions.FromMode(SmartScriptMode.Strong));
        Assert.NotNull(refined);

        Assert.True(refined[1].Bounds.Height >= h.Bounds.Height * 0.88f,
            $"Ascender 'h' should not be squashed: {refined[1].Bounds.Height} vs raw {h.Bounds.Height}");

        var xBottoms = new[] { refined[0].Bounds.Bottom, refined[2].Bounds.Bottom, refined[5].Bounds.Bottom }
            .OrderBy(v => v).ToArray();
        float medianXBottom = xBottoms[1];
        float pBottom = MathF.Max(refined[3].Bounds.Bottom, refined[4].Bounds.Bottom);
        Assert.True(pBottom > medianXBottom + 8f,
            $"Descender 'p' bottom ({pBottom}) must hang below median x-height baseline ({medianXBottom})");
    }

    [Fact]
    public void StandalonePunctuationGetsTightLeadingGapAndGenerousTrailingPause()
    {
        var guo = MakeBoxCharStroke(20, 100, 42, 42);
        var comma = new InkStroke(new StrokeAttributes { BaseWidth = 3f, TaperKind = TaperKind.None });
        comma.AddPoint(76f, 132f, 0.5f, 0f);
        comma.AddPoint(79f, 137f, 0.5f, 8f);
        comma.Complete();
        var tian = MakeBoxCharStroke(92, 100, 42, 42);

        var refined = SmartScriptEngine.RefineStrokes(
            new[] { guo, comma, tian },
            SmartScriptOptions.FromMode(SmartScriptMode.Strong));
        Assert.NotNull(refined);

        float leadingGap = refined[1].Bounds.Left - refined[0].Bounds.Right;
        float trailingGap = refined[2].Bounds.Left - refined[1].Bounds.Right;
        Assert.True(leadingGap < trailingGap,
            $"Expected tight leading gap ({leadingGap}) < generous trailing pause ({trailingGap})");
        Assert.True(refined[1].Bounds.Height <= comma.Bounds.Height + 2f,
            $"Punctuation must not be vertically inflated: {refined[1].Bounds.Height} vs {comma.Bounds.Height}");
    }

    [Fact]
    public void GelPenWidthPolishTracksTurnsAndExitTaperIndependentlyOfSampleDensity()
    {
        static InkStroke MakeUniformLStroke(int horizSteps, bool duplicateMid)
        {
            var s = new InkStroke(new StrokeAttributes
            {
                BaseWidth = 4f,
                TaperKind = TaperKind.Tail,
                PressureCurve = PressureCurve.Linear,
            });
            var pts = new List<InkPoint>();
            float t = 0f;
            for (int i = 0; i <= horizSteps; i++)
            {
                float x = 20f + 80f * i / horizSteps;
                float y = 40f + (i > 0 && i < horizSteps ? MathF.Sin(i * 1.9f) * 1.2f : 0f);
                pts.Add(new InkPoint(x, y, 0.5f, 4f, t, hasPressure: false));
                if (duplicateMid && i == horizSteps / 2)
                    pts.Add(new InkPoint(x, y, 0.5f, 4f, t + 1f, hasPressure: false));
                t += 5f;
            }
            for (int i = 1; i <= 8; i++)
            {
                float x = 100f + (i < 8 ? MathF.Sin(i * 2.1f) * 1.2f : 0f);
                pts.Add(new InkPoint(x, 40f + i * 10f, 0.5f, 4f, t, hasPressure: false));
                t += 5f;
            }
            s.RestorePoints(pts);
            s.Complete();
            return s;
        }

        var normal = MakeUniformLStroke(horizSteps: 8, duplicateMid: false);
        var dense = MakeUniformLStroke(horizSteps: 24, duplicateMid: true);

        var rNormal = SmartScriptEngine.RefineStrokes(new[] { normal }, SmartScriptOptions.FromMode(SmartScriptMode.Strong));
        var rDense = SmartScriptEngine.RefineStrokes(new[] { dense }, SmartScriptOptions.FromMode(SmartScriptMode.Strong));
        Assert.NotNull(rNormal);
        Assert.NotNull(rDense);

        float midNormal = rNormal[0].Points[4].Width;
        float cornerNormal = rNormal[0].Points[8].Width;
        float exitNormal = rNormal[0].Points[^1].Width;
        float midDense = rDense[0].Points[12].Width;

        Assert.True(cornerNormal > midNormal, $"Expected turn settle ({cornerNormal}) > mid-straight ({midNormal})");
        Assert.True(exitNormal < midNormal, $"Expected exit taper ({exitNormal}) < mid-straight ({midNormal})");
        Assert.True(MathF.Abs(midNormal - midDense) < 0.15f,
            $"Expected density-invariant mid-straight width: normal={midNormal}, dense={midDense}");
    }

    [Fact]
    public void SmartScriptPreservesHardwarePressureAndSmoothsMicroRipple()
    {
        var stroke = new InkStroke(new StrokeAttributes
        {
            BaseWidth = 5f,
            TaperKind = TaperKind.None,
            PressureCurve = PressureCurve.Linear,
        });
        var pts = new List<InkPoint>();
        for (int i = 0; i <= 16; i++)
        {
            float t = i / 16f;
            float x = 20f + i * 10f;
            float y = 80f + (i is > 0 and < 16 ? MathF.Sin(i * 1.6f) * 2.5f : 0f);
            // Large pressure ramp (0.2 -> 0.9) with small high-frequency ripple.
            float p = Math.Clamp(0.2f + 0.7f * t + (i % 2 == 0 ? 0.05f : -0.05f), 0.1f, 0.95f);
            float w = 5f * (0.2f + 1.5f * p);
            pts.Add(new InkPoint(x, y, p, w, i * 10f, hasPressure: true));
        }
        stroke.RestorePoints(pts);
        stroke.Complete();

        var refined = SmartScriptEngine.RefineStrokes(new[] { stroke }, SmartScriptOptions.FromMode(SmartScriptMode.Strong));
        Assert.NotNull(refined);

        var r = refined[0];
        Assert.True(r.UsesHardwarePressure);
        Assert.True(r.Points[^1].Width > r.Points[0].Width * 2f);

        float RawRipple(IReadOnlyList<InkPoint> list) => Enumerable.Range(1, list.Count - 2)
            .Sum(i => MathF.Abs(list[i].Width - 0.5f * (list[i - 1].Width + list[i + 1].Width)));
        Assert.True(RawRipple(r.Points) < RawRipple(stroke.Points),
            $"Expected smoothed hardware width ripple: {RawRipple(r.Points)} vs {RawRipple(stroke.Points)}");
    }

    [Fact]
    public void SmartScriptSelectionAndOnlineRefinementAnimateSmoothMorphWithMidFlightRetargeting()
    {
        var controller = new InkController
        {
            RecognizeShapes = false,
            SmartScriptMode = SmartScriptMode.Strong,
        };

        // 1. Online commit enqueues a smooth morph animation.
        var g1 = MakeGlyphStroke(40f, 200f, 26f, 34f);
        var g2 = MakeGlyphStroke(95f, 192f, 26f, 34f);
        var g3 = MakeGlyphStroke(150f, 184f, 26f, 34f);
        controller.Document.AddRange(new[] { g1, g2, g3 });
        controller.Selection.AddRange(new[] { g1, g2, g3 });

        Assert.True(controller.RefineSelectionWithSmartScript(SmartScriptMode.Strong));
        Assert.NotEmpty(controller.MorphAnimations);

        var anim = controller.MorphAnimations[0];
        float startY = anim.Preview.Points[0].Y;
        float targetY = anim.Source.Points[0].Y;
        controller.AdvanceMorphAnimations(StrokeMorphAnimation.SelectionDurationMs * 0.4f);
        float midY = anim.Preview.Points[0].Y;
        Assert.InRange(midY, MathF.Min(startY, targetY) - 0.01f, MathF.Max(startY, targetY) + 0.01f);

        // 2. Retarget mid-flight before the first morph finishes.
        var midPoseY = anim.Preview.Points[0].Y;
        Assert.True(controller.AdjustSelectionSpacing(characterSpacing: 1.4f));
        var retargeted = controller.MorphAnimations.First(a => a.Source.Points[0].X > 0);
        // Should start smoothly from the mid-flight pose rather than snapping back to startY.
        Assert.True(MathF.Abs(retargeted.Preview.Points[0].Y - midPoseY) <= MathF.Abs(startY - targetY) + 0.5f);

        // 3. Advancing past duration clears all morph animations cleanly.
        controller.AdvanceMorphAnimations(StrokeMorphAnimation.SelectionDurationMs + 20f);
        Assert.Empty(controller.MorphAnimations);

        // 4. Undo/Redo still restores original strokes accurately.
        controller.History.Undo(); // undo spacing
        controller.History.Undo(); // undo refine
        Assert.Contains(g1, controller.Document.Strokes);
        controller.History.Redo();
        Assert.DoesNotContain(g1, controller.Document.Strokes);
    }

    [Fact]
    public void PrintStyleAppliesCalligraphicShoulderLiftAndParallelStrokeAlignment()
    {
        // Two slightly uneven left-to-right horizontal strokes inside a CJK-like character.
        var h1 = MakeJitteredHorizontalStroke(40f, 100f, 44f, 0.8f);
        var h2 = MakeJitteredHorizontalStroke(40f, 128f, 44f, 0.8f);
        var v = MakeVerticalStemStroke(62f, 94f, 140f);

        var options = SmartScriptOptions.FromSettings(
            SmartScriptMode.Strong, 1f, 1f, straightenStrokes: true, alignLines: true, style: SmartScriptStyle.Print);
        var refined = SmartScriptEngine.RefineStrokes(new[] { h1, h2, v }, options);
        Assert.NotNull(refined);

        // Calligraphic 抗肩: right endpoint rises slightly above left endpoint (Y decreases in screen coordinates).
        float slopeH1 = refined[0].Points[^1].Y - refined[0].Points[0].Y;
        float slopeH2 = refined[1].Points[^1].Y - refined[1].Points[0].Y;
        Assert.True(slopeH1 < -0.5f, $"Expected Print style shoulder lift on H1, got deltaY={slopeH1}");
        Assert.True(slopeH2 < -0.5f, $"Expected Print style shoulder lift on H2, got deltaY={slopeH2}");

        // Parallel alignment: slopes of H1 and H2 match closely.
        Assert.InRange(MathF.Abs(slopeH1 - slopeH2), 0f, 1.0f);
    }

    [Fact]
    public void SoftBrushStyleAppliesVerticalBoldHorizontalSlimAndSweepSculpting()
    {
        var horiz = MakeUniformStroke(new Vector2(30f, 100f), new Vector2(100f, 100f), 4f);
        var vert = MakeUniformStroke(new Vector2(140f, 70f), new Vector2(140f, 140f), 4f);
        // Pie sweep (撇): top-right to bottom-left diagonal.
        var pie = MakeUniformStroke(new Vector2(210f, 75f), new Vector2(170f, 138f), 4f);

        var options = SmartScriptOptions.FromSettings(
            SmartScriptMode.Strong, 1f, 1f, straightenStrokes: true, alignLines: true, style: SmartScriptStyle.SoftBrush);
        var refined = SmartScriptEngine.RefineStrokes(new[] { horiz, vert, pie }, options);
        Assert.NotNull(refined);

        float horizMidW = refined[0].Points[refined[0].Count / 2].Width;
        float vertMidW = refined[1].Points[refined[1].Count / 2].Width;
        float pieStartW = refined[2].Points[1].Width;
        float pieTipW = refined[2].Points[^1].Width;

        // 竖粗横细
        Assert.True(vertMidW > horizMidW + 0.25f, $"Expected vertical stroke ({vertMidW}) bolder than horizontal ({horizMidW})");
        // 撇出锋
        Assert.True(pieTipW < pieStartW * 0.72f, $"Expected sharp pie sweep exit taper: tip={pieTipW}, start={pieStartW}");
    }

    [Fact]
    public void RoundedStyleSoftensFoldCornersAndUniformizesWidth()
    {
        // Jittered 90° fold corner with uneven input widths.
        var fold = new InkStroke(new StrokeAttributes { BaseWidth = 4f, TaperKind = TaperKind.None });
        var pts = new List<InkPoint>();
        float t = 0f;
        for (int i = 0; i <= 8; i++)
        {
            pts.Add(new InkPoint(30f + i * 7.5f, 40f, 0.5f, i % 2 == 0 ? 2.5f : 5.5f, t, hasPressure: false));
            t += 6f;
        }
        for (int i = 1; i <= 8; i++)
        {
            pts.Add(new InkPoint(90f, 40f + i * 7.5f, 0.5f, i % 2 == 0 ? 2.5f : 5.5f, t, hasPressure: false));
            t += 6f;
        }
        fold.RestorePoints(pts);
        fold.Complete();

        var printRefined = SmartScriptEngine.RefineStrokes(new[] { fold }, SmartScriptOptions.FromSettings(
            SmartScriptMode.Strong, 1f, 1f, straightenStrokes: true, alignLines: true, style: SmartScriptStyle.Print));
        var roundRefined = SmartScriptEngine.RefineStrokes(new[] { fold }, SmartScriptOptions.FromSettings(
            SmartScriptMode.Strong, 1f, 1f, straightenStrokes: true, alignLines: true, style: SmartScriptStyle.Rounded));
        Assert.NotNull(printRefined);
        Assert.NotNull(roundRefined);

        // Rounded corner pulls inward from the sharp raw vertex (90, 40) more than crisp Print.
        float printCornerDist = Vector2.Distance(printRefined[0].Points[8].Position, new Vector2(90f, 40f));
        float roundCornerDist = Vector2.Distance(roundRefined[0].Points[8].Position, new Vector2(90f, 40f));
        Assert.True(roundCornerDist > printCornerDist + 1.0f,
            $"Expected Rounded corner ({roundCornerDist}) softer than Print ({printCornerDist})");

        // Width variance decreases sharply toward uniform plump marker feel.
        float RawSpread(IReadOnlyList<InkPoint> list) => list.Max(p => p.Width) - list.Min(p => p.Width);
        Assert.True(RawSpread(roundRefined[0].Points) < RawSpread(fold.Points) * 0.5f);
    }

    [Fact]
    public void RunningStyleAddsFlowingSlantAndCompactRhythm()
    {
        // Three upright curved Latin strokes spaced along a baseline.
        var l1 = MakeCurvedLatinGlyphStroke(30f, 160f, 20f, 30f);
        var l2 = MakeCurvedLatinGlyphStroke(66f, 160f, 20f, 30f);
        var l3 = MakeCurvedLatinGlyphStroke(102f, 160f, 20f, 30f);

        var print = SmartScriptEngine.RefineStrokes(new[] { l1, l2, l3 }, SmartScriptOptions.FromSettings(
            SmartScriptMode.Strong, 1f, 1f, straightenStrokes: true, alignLines: true, style: SmartScriptStyle.Print));
        var running = SmartScriptEngine.RefineStrokes(new[] { l1, l2, l3 }, SmartScriptOptions.FromSettings(
            SmartScriptMode.Strong, 1f, 1f, straightenStrokes: true, alignLines: true, style: SmartScriptStyle.Running));
        Assert.NotNull(print);
        Assert.NotNull(running);

        float printSpan = print[2].Bounds.Right - print[0].Bounds.Left;
        float runningSpan = running[2].Bounds.Right - running[0].Bounds.Left;
        Assert.True(runningSpan <= printSpan,
            $"Expected Running style ({runningSpan}) more compact than Print ({printSpan})");
    }

    [Fact]
    public void SelectionStyleAuditioningSwitchesCleanlyWithoutCompoundingAndSupportsUndo()
    {
        var controller = new InkController { RecognizeShapes = false };
        var h = MakeUniformStroke(new Vector2(30f, 120f), new Vector2(84f, 120f), 4f);
        var v = MakeUniformStroke(new Vector2(57f, 96f), new Vector2(57f, 148f), 4f);
        controller.Document.AddRange(new[] { h, v });
        controller.Selection.AddRange(new[] { h, v });

        Assert.True(controller.RefineSelectionWithSmartScript(styleOverride: SmartScriptStyle.Print));
        var printMidW = controller.Selection[1].Points[controller.Selection[1].Count / 2].Width;
        Assert.NotEmpty(controller.MorphAnimations);

        // Switching to SoftBrush transforms from original strokes (no compounding) and retargets morph.
        Assert.True(controller.RefineSelectionWithSmartScript(styleOverride: SmartScriptStyle.SoftBrush));
        var brushMidW = controller.Selection[1].Points[controller.Selection[1].Count / 2].Width;
        Assert.True(brushMidW > printMidW, $"Expected SoftBrush ({brushMidW}) bolder than Print ({printMidW})");

        // Switching to Rounded produces consistent uniform width.
        Assert.True(controller.RefineSelectionWithSmartScript(styleOverride: SmartScriptStyle.Rounded));
        var roundH = controller.Selection[0].Points[controller.Selection[0].Count / 2].Width;
        var roundV = controller.Selection[1].Points[controller.Selection[1].Count / 2].Width;
        Assert.InRange(MathF.Abs(roundH - roundV), 0f, 0.4f);

        // Three undos restore the exact original strokes.
        controller.History.Undo();
        controller.History.Undo();
        controller.History.Undo();
        Assert.Contains(h, controller.Document.Strokes);
        Assert.Contains(v, controller.Document.Strokes);
    }

    private static InkStroke MakeUniformStroke(Vector2 from, Vector2 to, float baseWidth, int steps = 12)
    {
        var stroke = new InkStroke(new StrokeAttributes { BaseWidth = baseWidth, TaperKind = TaperKind.None });
        var pts = new List<InkPoint>(steps + 1);
        for (int i = 0; i <= steps; i++)
        {
            var p = Vector2.Lerp(from, to, i / (float)steps);
            pts.Add(new InkPoint(p.X, p.Y, 0.5f, baseWidth, i * 8f, hasPressure: false));
        }
        stroke.RestorePoints(pts);
        stroke.Complete();
        return stroke;
    }

    private static InkStroke MakeCurvedLatinGlyphStroke(float x, float baselineY, float width, float height)
    {
        var stroke = new InkStroke(new StrokeAttributes { BaseWidth = 3f, TaperKind = TaperKind.None });
        int samples = 14;
        for (int i = 0; i <= samples; i++)
        {
            float t = i / (float)samples;
            float angle = t * MathF.PI;
            float px = x + width * (0.5f - 0.5f * MathF.Cos(angle));
            float py = baselineY - MathF.Sin(angle) * height;
            stroke.AddPoint(px, py, 0.5f, i * 8f);
        }
        stroke.Complete();
        return stroke;
    }

    private static InkStroke MakeVerticalStemStroke(float x, float topY, float bottomY)
    {
        var stroke = new InkStroke(new StrokeAttributes { BaseWidth = 3f, TaperKind = TaperKind.None });
        for (int i = 0; i <= 8; i++)
        {
            float t = i / 8f;
            stroke.AddPoint(x, topY + (bottomY - topY) * t, 0.5f, i * 8f);
        }
        stroke.Complete();
        return stroke;
    }

    private static InkStroke MakeBoxCharStroke(float x, float y, float width, float height)
    {
        var stroke = new InkStroke(new StrokeAttributes { BaseWidth = 3f, TaperKind = TaperKind.None });
        var corners = new Vector2[]
        {
            new(x, y),
            new(x + width, y),
            new(x + width, y + height),
            new(x, y + height),
            new(x, y + height * 0.5f),
            new(x + width, y + height * 0.5f),
        };
        float t = 0;
        for (int seg = 0; seg < corners.Length - 1; seg++)
        {
            for (int step = seg == 0 ? 0 : 1; step <= 4; step++)
            {
                var p = Vector2.Lerp(corners[seg], corners[seg + 1], step / 4f);
                stroke.AddPoint(p.X, p.Y, 0.5f, t);
                t += 5f;
            }
        }
        stroke.Complete();
        return stroke;
    }

    private static InkStroke MakeJitteredHorizontalStroke(float x, float y, float width, float jitter)
    {
        var stroke = new InkStroke(new StrokeAttributes { BaseWidth = 3f, TaperKind = TaperKind.None });
        for (int i = 0; i <= 10; i++)
        {
            float py = y + (i is > 0 and < 10 ? (i % 2 == 0 ? jitter : -jitter) : 0f);
            stroke.AddPoint(x + width * i / 10f, py, 0.5f, i * 10f);
        }
        stroke.Complete();
        return stroke;
    }

    private static InkStroke MakeGlyphStroke(float x, float y, float width, float height)
    {
        var stroke = new InkStroke(new StrokeAttributes { BaseWidth = 3f, TaperKind = TaperKind.Tail });
        int samples = 12;
        for (int i = 0; i <= samples; i++)
        {
            float t = i / (float)samples;
            float px = x + width * t;
            float py = y - MathF.Sin(t * MathF.PI) * height + (i % 2 == 0 ? 1.5f : -1.5f);
            stroke.AddPoint(px, py, 0.5f, i * 10f);
        }
        stroke.Complete();
        return stroke;
    }

    private static float BottomSpread(IReadOnlyList<InkStroke> strokes)
    {
        float min = float.MaxValue, max = float.MinValue;
        foreach (var s in strokes)
        {
            float bottom = s.Bounds.Bottom;
            if (bottom < min) min = bottom;
            if (bottom > max) max = bottom;
        }
        return max - min;
    }
}
