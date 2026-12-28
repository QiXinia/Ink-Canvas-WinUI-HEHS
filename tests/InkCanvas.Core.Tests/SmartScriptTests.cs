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
