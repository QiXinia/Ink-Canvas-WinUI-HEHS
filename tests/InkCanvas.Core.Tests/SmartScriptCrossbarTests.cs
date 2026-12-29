#nullable enable
using System.Text.Json;
using InkCanvas.Core.Ink;
using Xunit;

namespace InkCanvas.Core.Tests;

public class SmartScriptCrossbarTests
{
    private sealed record Fixture(float BaseWidth, float[] Scales, float[] CharacterSpacing,
        int[][] WithinGlyph, int[][] BetweenGlyphs, float MaxInternalDrift, float MinSpacingResponse, float[][] Strokes, float[][] DeviceStrokes);

    private static T Read<T>(string name) => JsonSerializer.Deserialize<T>(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Shared", name)),
        new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

    private static InkStroke[] Strokes(float[][] rows, float scale, float width)
        => rows.Select(row =>
        {
            var stroke = new InkStroke(new() { BaseWidth = width * scale, TaperKind = TaperKind.None });
            stroke.RestorePoints(Enumerable.Range(0, row.Length / 2).Select(i =>
                new InkPoint(row[i * 2] * scale, row[i * 2 + 1] * scale, .5f, width * scale, i * 12, false)).ToArray());
            stroke.Complete();
            return stroke;
        }).ToArray();

    private static float Distance(IReadOnlyList<InkStroke> strokes, int[] pair)
        => strokes[pair[1]].Bounds.Center.X - strokes[pair[0]].Bounds.Center.X;


    [Fact]
    public void SpacingOnlyTranslatesInkAndKeepsThePenUpGap()
    {
        var fixture = Read<Fixture>("ink-crossbars.json");
        var original = Strokes(fixture.DeviceStrokes, 1f, fixture.BaseWidth);
        Assert.Equal(216, original.Sum(s => s.Count));
        foreach (var stroke in original)
        {
            var enriched = stroke.Points.Select((p, i) => new InkPoint(p.X, p.Y, (i + 1f) / stroke.Count,
                1.5f + .02f * i, 17 + i * 12, true, (i % 5) - 2, 3 - i % 7)).ToArray();
            stroke.RestorePoints(enriched);
            stroke.Complete();
        }
        var stable = original.Select(s => s.Points.ToArray()).ToArray();
        foreach (float spacing in fixture.CharacterSpacing)
        {
            var proposed = SmartScriptEngine.AdjustSpacing(original, spacing);
            var displayed = SmartScriptSession.PreserveContacts(original, proposed, spacingOnly: true);
            Assert.NotNull(displayed);
            float offset = displayed[3].Points[0].X - stable[3][0].X;
            for (int k = 2; k <= 4; k++)
            {
                var result = displayed[k];
                Assert.Equal(original[k].Id, result.Id);
                Assert.Equal(stable[k], original[k].Points.ToArray());
                Assert.Equal(stable[k].Length, result.Count);
                for (int i = 0; i < result.Count; i++)
                {
                    var before = stable[k][i];
                    var after = result.Points[i];
                    Assert.InRange(MathF.Abs(after.X - before.X - offset), 0, .001f);
                    after.X = before.X;
                    Assert.Equal(before, after);
                }
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DisplacedDownstrokeOrUnrelatedDashDoesNotOpenACharacterWideGap(bool differentLayer)
    {
        var fixture = Read<Fixture>("ink-crossbars.json");
        var rows = fixture.Strokes;
        var original = Strokes(rows, 1f, fixture.BaseWidth);
        if (differentLayer) original[4].InkLayerIndex = 1;
        else original[4].Attributes.Color = InkColor.Red;
        var wider = SmartScriptEngine.AdjustSpacing(original, 1.2f);
        Assert.NotNull(wider);
        Assert.True(wider[5].Bounds.Center.X > original[5].Bounds.Center.X);
        Assert.InRange(MathF.Abs(wider[3].Bounds.Center.X - original[3].Bounds.Center.X), 0f, 18f);
        Assert.Equal(original[4].InkLayerIndex, wider[4].InkLayerIndex);
        Assert.Equal(original[4].Attributes.Color, wider[4].Attributes.Color);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void DetachedBarTravelsWithStemAtEveryCharacterSpacing(bool reverse, bool flip)
    {
        var f = Read<Fixture>("ink-crossbars.json");
        foreach (var source in new[] { f.Strokes, f.DeviceStrokes })
        foreach (float scale in f.Scales)
        {
            var rows = source.Select(row => row.Select((v, i) => flip && i % 2 == 1 ? 90f - v : v).ToArray()).ToArray();
            var original = Strokes(rows, scale, f.BaseWidth);
            var input = reverse ? original.Reverse().ToArray() : original;
            float[]? previous = null, first = null;
            foreach (float spacing in f.CharacterSpacing)
            {
                IReadOnlyList<InkStroke> result = SmartScriptEngine.AdjustSpacing(input, spacing) ?? input.ToList();
                if (reverse) result = result.Reverse().ToArray();
                foreach (var pair in f.WithinGlyph)
                {
                    float drift = MathF.Abs(Distance(result, pair) - Distance(original, pair)) / scale;
                    Assert.True(drift <= f.MaxInternalDrift, $"s={scale}, spacing={spacing}, {pair[0]}-{pair[1]} drift {drift}");
                }
                var distances = f.BetweenGlyphs.Select(pair => Distance(result, pair) / scale).ToArray();
                first ??= distances;
                if (previous != null)
                {
                    for (int k = 0; k < distances.Length; k++)
                        Assert.True(distances[k] + .01f >= previous[k], $"Non-monotonic {k} at {scale}, {spacing}");
                }
                previous = distances;
            }
            for (int k = 0; k < f.BetweenGlyphs.Length; k++)
                Assert.True(previous![k] - first![k] >= f.MinSpacingResponse, $"Ignored spacing {k} at {scale}");
        }
    }
}
