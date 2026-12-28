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
}
