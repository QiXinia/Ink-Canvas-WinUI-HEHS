using System.Text.Json;
using InkCanvas.Core.Ink;
using Xunit;

namespace InkCanvas.Core.Tests;

public class SmartScriptDetachedTests
{
    private sealed record Layout(string Sample, float[] Scales, int[] Modes, float[] CharacterSpacing,
        float BaseWidth, int[][] WithinGlyph, int[][] BetweenGlyphs, float MaxInternalDrift, float MinSpacingResponse,
        Contest Contest);

    private sealed record Contest(float[][] Strokes, int Hook, float[] ProposalDx, ShiftCase[] Cases);
    private sealed record ShiftCase(float Shift, float ExpectedDx);

    private sealed record Sample(float[][] Strokes);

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

    // Shift a copy without changing its pen samples so only layout is tested.
    private static InkStroke Translate(InkStroke source, float dx)
    {
        var result = source.Clone();
        result.RestorePoints(source.Points.Select(p => { p.X += dx; return p; }).ToArray());
        result.Complete();
        return result;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DetachedComponentsCannotBindToAnotherLayerOrColor(bool changeLayer)
    {
        var data = Read<Layout>("ink-detached.json");
        var original = Strokes(Read<Sample>(data.Sample).Strokes, 1f, data.BaseWidth);
        if (changeLayer) original[3].InkLayerIndex = 1;
        else original[3].Attributes.Color = InkColor.Red;
        var proposal = original.ToList();
        for (int i = 4; i < 7; i++) proposal[i] = Translate(original[i], 4f);
        var result = SmartScriptSession.PreserveContacts(original, proposal) ?? original.ToList();
        Assert.Same(original[3], result[3]);
    }

    public static IEnumerable<object[]> ContestCases()
    {
        var layout = Read<Layout>("ink-detached.json");
        foreach (var test in layout.Contest.Cases)
        foreach (var scale in layout.Scales)
            yield return new object[] { test.Shift, test.ExpectedDx, scale };
    }

    [Theory]
    [MemberData(nameof(ContestCases))]
    public void AHookBetweenTwoBodiesUsesTheNearestOrRemainsIndependent(float shift, float expected, float scale)
    {
        var layout = Read<Layout>("ink-detached.json");
        var test = layout.Contest;
        var original = Strokes(test.Strokes, scale, layout.BaseWidth);
        int hook = test.Hook;
        original[hook] = Translate(original[hook], scale * shift);
        var proposal = original.Select((s, i) => test.ProposalDx[i] == 0f ? s :
            Translate(s, test.ProposalDx[i] * scale)).ToList();
        for (int i = 0; i < 2; i++)
        {
            var result = SmartScriptSession.PreserveContacts(original, proposal);
            Assert.NotNull(result);
            float moved = (result[hook].Bounds.Center.X - original[hook].Bounds.Center.X) / scale;
            Assert.Equal(expected, moved, 2);
            Array.Reverse(original);
            proposal.Reverse();
            hook = original.Length - 1 - hook;
        }
    }

    [Fact]
    public void ADetachedHookKeepsItsClearanceFromThePreviousGlyph()
    {
        var data = Read<Layout>("ink-detached.json");
        var original = Strokes(Read<Sample>(data.Sample).Strokes, 1f, data.BaseWidth);
        // Place the preceding character close to the hook, away from the body.
        for (int i = 0; i < 3; i++) original[i] = Translate(original[i], 12f);
        float room = original[3].Bounds.Left - original[2].Bounds.Right;
        Assert.True(room > 0f);
        var proposal = original.Select((s, i) => i is >= 3 and <= 6 ? Translate(s, -15f) : s).ToList();
        var result = SmartScriptSession.PreserveContacts(original, proposal) ?? original.ToList();
        Assert.True(result[3].Bounds.Left - result[2].Bounds.Right >= room * .6f);
        Assert.Equal(Distance(original, data.WithinGlyph[0]), Distance(result, data.WithinGlyph[0]), 2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ChangingLetterSpacingDoesNotPullDetachedComponentsOutOfAGlyph(bool spacingOnly)
    {
        var layout = Read<Layout>("ink-detached.json");
        var strokes = Read<Sample>(layout.Sample).Strokes;
        foreach (var scale in layout.Scales)
        foreach (var mode in layout.Modes.Select(i => (SmartScriptMode)i))
        {
            var original = Strokes(strokes, scale, layout.BaseWidth);
            var results = new List<List<InkStroke>>();
            var stops = Enumerable.Range(12, 25).Select(i => i / 20f).ToArray();
            Assert.All(layout.CharacterSpacing, gap => Assert.Contains(gap, stops));
            foreach (var gap in stops)
            {
                var options = SmartScriptOptions.FromSettings(mode, gap, 1, true, true);
                var proposal = spacingOnly ? SmartScriptEngine.AdjustSpacing(original, gap)
                    : SmartScriptEngine.RefineStrokes(original, options);
                var revised = SmartScriptSession.PreserveContacts(original, proposal, spacingOnly, gap != 1f)
                    ?? original.ToList();
                results.Add(revised);
                // The first letter of Ink sits at the start of the second line.
                // A detached top or bottom bar must not shift the whole row.
                Assert.InRange(MathF.Abs(revised[8].Bounds.Center.X - original[8].Bounds.Center.X) / scale, 0f, 3f);
                foreach (var pair in layout.WithinGlyph.Concat(new int[][] { [7, 8], [8, 9] }))
                {
                    float drift = (Distance(revised, pair) - Distance(original, pair)) / scale;
                    Assert.True(MathF.Abs(drift) <= layout.MaxInternalDrift,
                        $"{mode} scale {scale} gap {gap} changed {pair[0]}–{pair[1]} by {drift}");
                }
            }
            foreach (var pair in layout.BetweenGlyphs)
            {
                for (int i = 1; i < results.Count; i++)
                {
                    float change = (Distance(results[i], pair) - Distance(results[i - 1], pair)) / scale;
                    Assert.True(change >= -0.002f,
                        $"{mode} scale {scale} gap {stops[i]} reversed {pair[0]}–{pair[1]} by {change}");
                }
                float response = (Distance(results[^1], pair) - Distance(results[0], pair)) / scale;
                Assert.True(response >= layout.MinSpacingResponse,
                    $"{mode} scale {scale} spacing between {pair[0]} and {pair[1]} changed by only {response}");
            }
        }
    }
}
