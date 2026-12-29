using System.Numerics;
using InkCanvas.Core.Ink;
using Xunit;

namespace InkCanvas.Core.Tests;

public class SmartScriptAxisTests
{
    private static Vector2[] Trace(float dx, float dy, int count = 17) =>
        Enumerable.Range(0, count).Select(i => new Vector2(120, 130) +
            new Vector2(dx, dy) * (i / (count - 1f))).ToArray();

    [Theory]
    [InlineData(150, -26, 1f)]
    [InlineData(-136, 21, .9f)]
    [InlineData(-18, 119, .55f)]
    [InlineData(18, -119, 1f)]
    public void SingleStraightSegmentAlignsWithoutHooks(float dx, float dy, float strength)
    {
        var raw = Trace(dx, dy);
        var copy = raw.ToArray();
        var result = SmartScriptEngine.RefineStrokeGeometry(raw, 3, strength, true, true);
        Assert.Equal(copy, raw);
        Assert.Equal(raw.Length, result.Length);
        bool horizontal = MathF.Abs(dx) > MathF.Abs(dy);
        var mid = (raw[0] + raw[^1]) * .5f;
        // Axis alignment and blending both scale with the chosen strength.
        float k = .65f * strength * strength;
        for (int i = 0; i < raw.Length; ++i)
        {
            var point = raw[i];
            var projected = horizontal ? new Vector2(point.X, mid.Y) : new Vector2(mid.X, point.Y);
            var expected = Vector2.Lerp(point, projected, k);
            Assert.InRange(Vector2.Distance(expected, result[i]), 0, .01f);
        }
    }

    [Theory]
    [InlineData(150, -26, false)]
    [InlineData(8, 1, true)]
    [InlineData(110, -29, true)]
    public void DisabledShortAndDiagonalLinesKeepDirection(float dx, float dy, bool enabled)
    {
        var raw = Trace(dx, dy);
        var refined = SmartScriptEngine.RefineStrokeGeometry(raw, 3, 1, enabled, true);
        for (int i = 0; i < raw.Length; ++i)
            Assert.InRange(Vector2.Distance(raw[i], refined[i]), 0f, .01f);
    }

    [Fact]
    public void RetracedPathCannotPassStraightnessTestOnItsEndpointsAlone()
    {
        float[] travel = [0, 10, 20, 30, 40, 50, 60, 50, 40, 30, 20, 30, 40, 50, 60, 70, 80, 90, 100];
        Vector2[] path = travel.Select(x => new Vector2(x, 80f + x * .125f)).ToArray();
        var filtered = SmartScriptEngine.RefineStrokeGeometry(path, 3, 1, false, true);
        var candidate = SmartScriptEngine.RefineStrokeGeometry(path, 3, 1, true, true);
        Assert.Equal(filtered, candidate);
        Assert.True(candidate[6].X > candidate[10].X);
    }
}
