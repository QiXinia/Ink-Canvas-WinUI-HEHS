using System.Numerics;
using InkCanvas.Core.Ink;
using Xunit;

namespace InkCanvas.Core.Tests;

public sealed class RnoteStrokeOptimizationTests
{
    [Fact]
    public void PressureCurvesMatchRnoteOrderingAndBounds()
    {
        float p = 0.25f;
        Assert.Equal(0.5f, PressureCurveMath.Evaluate(PressureCurve.Const, p), 5);
        Assert.Equal(p, PressureCurveMath.Evaluate(PressureCurve.Linear, p), 5);
        Assert.Equal(0.5f, PressureCurveMath.Evaluate(PressureCurve.Sqrt, p), 5);
        Assert.Equal(MathF.Cbrt(p), PressureCurveMath.Evaluate(PressureCurve.Cbrt, p), 5);
        Assert.Equal(0.0625f, PressureCurveMath.Evaluate(PressureCurve.Pow2, p), 5);
        Assert.Equal(0.015625f, PressureCurveMath.Evaluate(PressureCurve.Pow3, p), 5);

        // Ordering at light pressure: Cbrt > Sqrt > Linear > Pow2 > Pow3.
        Assert.True(PressureCurveMath.Evaluate(PressureCurve.Cbrt, p) > PressureCurveMath.Evaluate(PressureCurve.Sqrt, p));
        Assert.True(PressureCurveMath.Evaluate(PressureCurve.Sqrt, p) > PressureCurveMath.Evaluate(PressureCurve.Linear, p));
        Assert.True(PressureCurveMath.Evaluate(PressureCurve.Linear, p) > PressureCurveMath.Evaluate(PressureCurve.Pow2, p));
        Assert.True(PressureCurveMath.Evaluate(PressureCurve.Pow2, p) > PressureCurveMath.Evaluate(PressureCurve.Pow3, p));

        // Clamping and non-finite guards.
        Assert.Equal(0f, PressureCurveMath.Evaluate(PressureCurve.Pow2, -1f));
        Assert.Equal(1f, PressureCurveMath.Evaluate(PressureCurve.Sqrt, 2f));
        Assert.Equal(0.5f, PressureCurveMath.Evaluate(PressureCurve.Linear, float.NaN));
    }

    [Fact]
    public void HardwarePressureProfileRespectsConstAndLightVsHeavyCurves()
    {
        var constStroke = MakePressureStroke(PressureCurve.Const, 4f, 0.2f);
        Assert.All(constStroke.Points, pt => Assert.Equal(4f, pt.Width, 3));

        var sqrtStroke = MakePressureStroke(PressureCurve.Sqrt, 4f, 0.2f);
        var linearStroke = MakePressureStroke(PressureCurve.Linear, 4f, 0.2f);
        var pow3Stroke = MakePressureStroke(PressureCurve.Pow3, 4f, 0.2f);

        Assert.True(sqrtStroke.Points[^1].Width > linearStroke.Points[^1].Width);
        Assert.True(linearStroke.Points[^1].Width > pow3Stroke.Points[^1].Width);
    }

    [Fact]
    public void SimulatedPressureTaperRespectsPressureCurve()
    {
        var constStroke = MakeVelocityStroke(PressureCurve.Const, 5f);
        Assert.All(constStroke.Points, pt => Assert.Equal(5f, pt.Width, 3));

        var sqrtStroke = MakeVelocityStroke(PressureCurve.Sqrt, 5f);
        var pow3Stroke = MakeVelocityStroke(PressureCurve.Pow3, 5f);
        Assert.True(sqrtStroke.Points[^1].Width > pow3Stroke.Points[^1].Width);
    }

    [Fact]
    public void CurvedAndModeledPathModesSmoothJitterAndReachEndpoints()
    {
        var simple = new InkStroke(new StrokeAttributes { BaseWidth = 3f, TaperKind = TaperKind.None, PathMode = StrokePathMode.Simple });
        var curved = new InkStroke(new StrokeAttributes { BaseWidth = 3f, TaperKind = TaperKind.None, PathMode = StrokePathMode.Curved });
        var modeled = new InkStroke(new StrokeAttributes { BaseWidth = 3f, TaperKind = TaperKind.None, PathMode = StrokePathMode.Modeled });

        Vector2 first = new(10f, 100f);
        Vector2 last = Vector2.Zero;
        for (int i = 0; i <= 24; i++)
        {
            float x = 10f + i * 8f;
            float y = 100f + (i % 2 == 0 ? 6f : -6f);
            if (i == 0) y = 100f;
            if (i == 24) y = 100f;
            last = new Vector2(x, y);
            float t = i * 8f;
            simple.AddPoint(x, y, 0.5f, t);
            curved.AddPoint(x, y, 0.5f, t);
            modeled.AddPoint(x, y, 0.5f, t);
        }
        simple.Complete();
        curved.Complete();
        modeled.Complete();

        Assert.True(curved.Count > simple.Count);
        Assert.True(modeled.Count >= simple.Count);

        // Both builders must start and end accurately at pen-down and pen-up.
        Assert.Equal(first, curved.Points[0].Position);
        Assert.True(Vector2.Distance(last, curved.Points[^1].Position) < 0.05f);
        Assert.Equal(first, modeled.Points[0].Position);
        Assert.True(Vector2.Distance(last, modeled.Points[^1].Position) < 0.25f);

        // Modeled spring-damper significantly reduces high-frequency Y jitter variance.
        float simpleVariance = MeanAbsYDeviation(simple, 100f);
        float modeledVariance = MeanAbsYDeviation(modeled, 100f);
        Assert.True(modeledVariance < simpleVariance * 0.7f,
            $"Expected modeled variance ({modeledVariance}) < 70% of simple ({simpleVariance})");
    }

    [Fact]
    public void ModeledPathModeHandlesDuplicateAndBackwardsTimestampsSafely()
    {
        var stroke = new InkStroke(new StrokeAttributes { BaseWidth = 3f, TaperKind = TaperKind.None, PathMode = StrokePathMode.Modeled });
        stroke.AddPoint(10, 20, 0.5f, 0);
        stroke.AddPoint(10, 20, 0.5f, 0);
        stroke.AddPoint(25, 25, 0.5f, -5); // backwards timestamp ignored
        stroke.AddPoint(40, 30, 0.5f, 16);
        stroke.AddPoint(200, 120, 0.5f, 1200); // large time gap restarts cleanly
        stroke.Complete();

        Assert.True(stroke.Count >= 3);
        Assert.All(stroke.Points, pt => Assert.True(float.IsFinite(pt.X) && float.IsFinite(pt.Y)));
        Assert.True(Vector2.Distance(new Vector2(200, 120), stroke.Points[^1].Position) < 0.1f);
    }

    [Fact]
    public void PressureCalibrationRemapsDeadzoneCeilingAndSensitivity()
    {
        // Default is exact identity.
        Assert.True(PressureCalibration.Default.IsDefault);
        Assert.Equal(0.37f, PressureCalibration.Default.Normalize(0.37f), 5);

        // Min floor zeroes light noise; max ceiling hits full pressure early.
        var floorCeil = new PressureCalibration(Min: 0.2f, Max: 0.8f, Sensitivity: 1f);
        Assert.Equal(0f, floorCeil.Normalize(0.15f), 5);
        Assert.Equal(0.5f, floorCeil.Normalize(0.5f), 5);
        Assert.Equal(1f, floorCeil.Normalize(0.85f), 5);

        // Higher sensitivity boosts light pressure; lower sensitivity firms it up.
        var soft = new PressureCalibration(0f, 1f, Sensitivity: 1.8f);
        var firm = new PressureCalibration(0f, 1f, Sensitivity: 0.6f);
        Assert.True(soft.Normalize(0.3f) > 0.3f);
        Assert.True(firm.Normalize(0.3f) < 0.3f);

        // End-to-end InkStroke width honors PressureCalibration.
        var softStroke = new InkStroke(new StrokeAttributes { BaseWidth = 6f, TaperKind = TaperKind.None, PressureCalibration = soft });
        var firmStroke = new InkStroke(new StrokeAttributes { BaseWidth = 6f, TaperKind = TaperKind.None, PressureCalibration = firm });
        for (int i = 0; i < 6; i++)
        {
            softStroke.AddPoint(i * 10f, 40f, 0.3f, i * 8f, hasPressure: true);
            firmStroke.AddPoint(i * 10f, 40f, 0.3f, i * 8f, hasPressure: true);
        }
        Assert.True(softStroke.Points[^1].Width > firmStroke.Points[^1].Width * 1.4f);
    }

    [Fact]
    public void InkStrokePreservesUsesHardwarePressureAcrossRestoreAndClone()
    {
        var original = MakePressureStroke(PressureCurve.Linear, 5f, 0.6f);
        Assert.True(original.UsesHardwarePressure);

        var cloned = original.Clone();
        Assert.True(cloned.UsesHardwarePressure);

        var restored = new InkStroke(original.Attributes.Clone());
        Assert.False(restored.UsesHardwarePressure);
        restored.RestorePoints(original.Points);
        Assert.True(restored.UsesHardwarePressure);
    }

    [Fact]
    public void ModeledPathModeTracksHardwarePressureWithoutDoubleLag()
    {
        var stroke = new InkStroke(new StrokeAttributes
        {
            BaseWidth = 6f,
            TaperKind = TaperKind.None,
            PathMode = StrokePathMode.Modeled,
        });
        for (int i = 0; i <= 15; i++)
        {
            float p = i / 15f;
            stroke.AddPoint(i * 10f, 50f, p, i * 10f, hasPressure: true);
        }
        stroke.Complete();

        Assert.True(stroke.Points[^1].Pressure >= 0.99f,
            $"Expected modeled pressure to converge to 1.0 on lift, got {stroke.Points[^1].Pressure}");
        Assert.True(stroke.Points[^1].Width > stroke.Points[0].Width * 4f);
    }

    [Fact]
    public void CurvedPathModeAvoidsOvershootOnSharpCorner()
    {
        var stroke = new InkStroke(new StrokeAttributes
        {
            BaseWidth = 3f,
            TaperKind = TaperKind.None,
            PathMode = StrokePathMode.Curved,
        });
        // Uneven segment lengths entering a sharp 90-degree corner at (100, 50).
        stroke.AddPoint(0f, 50f, 0.5f, 0f);
        stroke.AddPoint(92f, 50f, 0.5f, 20f);
        stroke.AddPoint(100f, 50f, 0.5f, 25f);
        stroke.AddPoint(100f, 58f, 0.5f, 30f);
        stroke.AddPoint(100f, 150f, 0.5f, 50f);
        stroke.Complete();

        // Centripetal Catmull-Rom must not overshoot wildly past the corner bounding box.
        Assert.All(stroke.Points, pt =>
        {
            Assert.InRange(pt.X, -2f, 108f);
            Assert.InRange(pt.Y, 42f, 152f);
        });
    }

    private static InkStroke MakePressureStroke(PressureCurve curve, float baseWidth, float pressure)
    {
        var stroke = new InkStroke(new StrokeAttributes
        {
            BaseWidth = baseWidth,
            TaperKind = TaperKind.Tail,
            PressureCurve = curve,
        });
        for (int i = 0; i < 6; i++)
            stroke.AddPoint(i * 10f, 50f, pressure, i * 10f, hasPressure: true);
        stroke.Complete();
        return stroke;
    }

    private static InkStroke MakeVelocityStroke(PressureCurve curve, float baseWidth)
    {
        var stroke = new InkStroke(new StrokeAttributes
        {
            BaseWidth = baseWidth,
            TaperKind = TaperKind.SmoothPen,
            PressureCurve = curve,
        });
        for (int i = 0; i < 12; i++)
            stroke.AddPoint(i * 12f, 50f, 0.5f, i * 10f, hasPressure: false);
        stroke.Complete();
        return stroke;
    }

    private static float MeanAbsYDeviation(InkStroke stroke, float targetY)
    {
        float sum = 0f;
        foreach (var pt in stroke.Points) sum += MathF.Abs(pt.Y - targetY);
        return sum / stroke.Count;
    }
}
