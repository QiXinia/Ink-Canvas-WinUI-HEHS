namespace InkCanvas.Core.Ink;

/// <summary>Pressure response curves modeled after Rnote's <c>PressureCurve</c>.</summary>
public enum PressureCurve
{
    Linear = 0,
    Const = 1,
    Sqrt = 2,
    Cbrt = 3,
    Pow2 = 4,
    Pow3 = 5,
}

/// <summary>Hardware/simulated pressure deadzone, ceiling, and sensitivity calibration.</summary>
public readonly record struct PressureCalibration(float Min = 0f, float Max = 1f, float Sensitivity = 1f)
{
    public static readonly PressureCalibration Default = new(0f, 1f, 1f);

    public PressureCalibration Normalized()
    {
        if (Max <= 0f && Sensitivity <= 0f && Min == 0f)
            return Default;
        float min = float.IsFinite(Min) ? Math.Clamp(Min, 0f, 0.45f) : 0f;
        float rawMax = float.IsFinite(Max) && Max > 0f ? Max : 1f;
        float max = Math.Clamp(rawMax, MathF.Min(1f, min + 0.15f), 1f);
        if (max - min < 0.15f) min = MathF.Max(0f, max - 0.15f);
        float sensitivity = float.IsFinite(Sensitivity) && Sensitivity > 0f ? Math.Clamp(Sensitivity, 0.4f, 2.2f) : 1f;
        return new(min, max, sensitivity);
    }

    public bool IsDefault
    {
        get
        {
            var n = Normalized();
            return MathF.Abs(n.Min) < 1e-4f && MathF.Abs(n.Max - 1f) < 1e-4f && MathF.Abs(n.Sensitivity - 1f) < 1e-4f;
        }
    }

    public float Normalize(float pressure)
    {
        float p = float.IsFinite(pressure) ? Math.Clamp(pressure, 0f, 1f) : 0.5f;
        var n = Normalized();
        if (MathF.Abs(n.Min) < 1e-4f && MathF.Abs(n.Max - 1f) < 1e-4f && MathF.Abs(n.Sensitivity - 1f) < 1e-4f)
            return p;
        float span = MathF.Max(0.15f, n.Max - n.Min);
        float u = Math.Clamp((p - n.Min) / span, 0f, 1f);
        return MathF.Abs(n.Sensitivity - 1f) < 1e-4f ? u : MathF.Pow(u, 1f / n.Sensitivity);
    }
}

public static class PressureCurveMath
{
    /// <summary>Maps normalized pressure [0..1] through the selected response curve.</summary>
    public static float Evaluate(PressureCurve curve, float pressure)
    {
        float p = float.IsFinite(pressure) ? Math.Clamp(pressure, 0f, 1f) : 0.5f;
        return curve switch
        {
            PressureCurve.Const => 0.5f,
            PressureCurve.Sqrt => MathF.Sqrt(p),
            PressureCurve.Cbrt => MathF.Cbrt(p),
            PressureCurve.Pow2 => p * p,
            PressureCurve.Pow3 => p * p * p,
            _ => p,
        };
    }

    /// <summary>Maps raw pressure through calibration and the selected response curve.</summary>
    public static float Evaluate(PressureCurve curve, float pressure, PressureCalibration calibration) =>
        curve == PressureCurve.Const ? 0.5f : Evaluate(curve, calibration.Normalize(pressure));
}
