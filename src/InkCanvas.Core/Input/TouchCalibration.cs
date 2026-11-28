namespace InkCanvas.Core.Input;

public readonly record struct TouchCalibrationDisplay(string Device, int Width, int Height, double DpiScale);

public sealed record TouchCalibration(
    TouchCalibrationDisplay Display, bool NibMode, bool QuadIr, double PalmThreshold)
{
    public const int SamplesPerContactType = 3;

    public bool Matches(TouchCalibrationDisplay display, bool nibMode, bool quadIr)
        => !string.IsNullOrEmpty(display.Device) && Display == display && NibMode == nibMode && QuadIr == quadIr;

    public static bool TryMeasure(double width, double height, bool quadIr, out double size)
    {
        size = 0;
        double shorter = Math.Min(width, height);
        double longer = Math.Max(width, height);
        if (!double.IsFinite(longer) || shorter <= 0 || longer > shorter * 3.5) return false;
        size = TouchContactClassifier.MeasureContactWidth(width, height, quadIr);
        return double.IsFinite(size) && size > 0;
    }

    public static double FindThreshold(IReadOnlyList<double> fingers, IReadOnlyList<double> palms)
    {
        if (fingers.Count < SamplesPerContactType || palms.Count < SamplesPerContactType
            || fingers.Any(size => !double.IsFinite(size) || size <= 0)
            || palms.Any(size => !double.IsFinite(size) || size <= 0)) return 0;
        double largestFinger = fingers.Max(), smallestPalm = palms.Min();
        double gap = smallestPalm - largestFinger;
        return gap >= Math.Max(1, largestFinger * .15) ? largestFinger + gap * .5 : 0;
    }
}
