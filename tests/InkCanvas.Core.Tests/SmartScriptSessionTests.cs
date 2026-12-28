using System.Numerics;
using System.Text.Json;
using InkCanvas.Core.Ink;
using Xunit;

namespace InkCanvas.Core.Tests;

public class SmartScriptSessionTests
{
    private sealed record Fixture(float[][] Segments, int[][] Contacts, int PointsPerSegment, float[] Scales, int[] Modes);

    private static Fixture ReadFixture() => JsonSerializer.Deserialize<Fixture>(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Shared", "ink-continuous.json")),
        new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

    private static InkStroke[] Create(Fixture fixture, float scale) =>
        fixture.Segments.Select(segment =>
        {
            var start = new Vector2(segment[0], segment[1]) * scale;
            var end = new Vector2(segment[2], segment[3]) * scale;
            var s = new InkStroke(new() { BaseWidth = 3, TaperKind = TaperKind.None });
            s.RestorePoints(Enumerable.Range(0, fixture.PointsPerSegment).Select(i =>
            {
                var point = Vector2.Lerp(start, end, (float)i / (fixture.PointsPerSegment - 1));
                return new InkPoint(point.X, point.Y, .3f + .1f * (i % 5), 2f + .5f * (i % 4), i * 9, true, -14, 6);
            }));
            s.Complete();
            return s;
        }).ToArray();

    [Fact]
    public void ConsecutiveStrokesAndBatchLayoutRetainEveryJunction()
    {
        var sample = ReadFixture();
        foreach (var scale in sample.Scales)
        foreach (var mode in sample.Modes.Select(m => (SmartScriptMode)m))
        {
            var original = Create(sample, scale);
            var session = new SmartScriptSession();
            var current = new List<InkStroke>();
            foreach (var stroke in original)
            {
                var updates = session.RefineOnline(stroke, current, raw => SmartScriptEngine.RefineOnline(stroke, raw, mode));
                current.Add(stroke);
                for (int i = 0; i < current.Count; i++)
                    if (updates.TryGetValue(current[i], out var replacement)) current[i] = replacement;
                Check(current, 3.001f);
            }
            var batch = SmartScriptSession.PreserveContacts(original, SmartScriptEngine.RefineStrokes(original, mode));
            Check(batch ?? original.ToList(), 12.751f);

            void Check(IReadOnlyList<InkStroke> corrected, float maxShift)
            {
                for (int i = 0; i < corrected.Count; i++)
                {
                    var a = original[i];
                    var b = corrected[i];
                    Assert.Equal(a.Id, b.Id);
                    Assert.Equal(a.Count, b.Count);
                    for (int j = 0; j < a.Count; j++)
                    {
                        var x = a.Points[j];
                        var y = b.Points[j];
                        Assert.InRange(Vector2.Distance(x.Position, y.Position), 0f, maxShift);
                        Assert.Equal((x.Pressure, x.TiltX, x.TiltY, x.HasPressure, x.TimeMs),
                            (y.Pressure, y.TiltX, y.TiltY, y.HasPressure, y.TimeMs));
                        if (j == 0 || j == a.Count - 1) Assert.Equal(x.Width, y.Width);
                    }
                }
                foreach (var pair in sample.Contacts)
                {
                    int i = pair[0], j = pair[1];
                    if (i >= corrected.Count || j >= corrected.Count) continue;
                    float before = Closest(original[i], original[j]);
                    float after = Closest(corrected[i], corrected[j]);
                    Assert.True(after <= before + .01f, $"{mode}, scale {scale}, {i}+{j}: {before} to {after}");
                }
            }
        }
    }

    [Fact]
    public void DeliberateSpacingTranslatesConnectedStrokesWithoutChangingWidthsOrGaps()
    {
        var fixture = ReadFixture();
        var original = Create(fixture, .25f);
        var proposed = original.Select((s, i) => Translate(s, new Vector2(20 + i * 5, i * 3))).ToList();
        var next = SmartScriptSession.PreserveContacts(original, proposed, spacingOnly: true);
        Assert.NotNull(next);
        foreach (var contact in fixture.Contacts)
        {
            int a = contact[0], b = contact[1];
            var u = next[a].Points[0].Position - original[a].Points[0].Position;
            var v = next[b].Points[0].Position - original[b].Points[0].Position;
            Assert.InRange(Vector2.Distance(u, v), 0f, .001f);
            Assert.True(u.X >= 20);
            for (int j = 0; j < original[a].Count; j++)
            {
                var p = original[a].Points[j];
                var q = next[a].Points[j];
                Assert.InRange(Vector2.Distance(p.Position + u, q.Position), 0f, .001f);
                Assert.Equal(p.Width, q.Width);
            }
        }
    }

    [Fact]
    public void NeverFeedsThePreviousCorrectionBackToTheEngine()
    {
        var original = Create(ReadFixture(), .25f)[0];
        var session = new SmartScriptSession();
        var first = session.RefineOnline(original, [], _ => new() { [original] = Translate(original, new Vector2(5, 0)) });
        var adjusted = first[original];
        var nearby = Translate(original, new Vector2(0, 40));
        session.RefineOnline(nearby, [adjusted], input => { Assert.Same(original, Assert.Single(input)); return []; });
        session.Clear();
        session.RefineOnline(nearby, [adjusted], input => { Assert.Same(adjusted, Assert.Single(input)); return []; });
    }

    [Fact]
    public void PathologicalOverlappingSelectionIsLeftIntact()
    {
        var s = Create(ReadFixture(), .25f)[0];
        var strokes = Enumerable.Repeat(s, 3000).ToArray();
        Assert.Null(SmartScriptSession.PreserveContacts(strokes, strokes.ToList()));
    }

    private static InkStroke Translate(InkStroke stroke, Vector2 translation)
    {
        var result = stroke.Clone();
        result.RestorePoints(stroke.Points.Select(p => { p.X += translation.X; p.Y += translation.Y; return p; }).ToArray());
        return result;
    }

    private static float Closest(InkStroke a, InkStroke b)
    {
        float best = float.MaxValue;
        foreach (var (p, q) in new[] { (a, b), (b, a) })
        for (int i = 0; i < p.Count; i++)
        for (int j = 1; j < q.Count; j++)
        {
            var start = q.Points[j - 1].Position;
            var edge = q.Points[j].Position - start;
            var offset = p.Points[i].Position - start;
            float along = Math.Clamp(Vector2.Dot(offset, edge) / Math.Max(.0001f, edge.LengthSquared()), 0f, 1f);
            best = Math.Min(best, (offset - along * edge).Length());
        }
        return best;
    }
}
