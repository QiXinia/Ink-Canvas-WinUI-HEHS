using System.Numerics;
using System.Globalization;

namespace InkCanvas.AnalyticGeometry.Construction;

public sealed record ConstructionTypography
{
    public static ConstructionTypography Default { get; } = new();
    public float LabelSize { get; init; } = 20;
    public float TextSize { get; init; } = 22;
    public float AxisSize { get; init; } = 16;

    public (string Text, Vector2 Position, float Size)? GetText(ConstructionObject item, GeometryValue value, GeometryProjection projection)
    {
        if (value.TextAnchor is { } anchor && !string.IsNullOrWhiteSpace(value.Display))
            return (value.Display, projection.Project(anchor) + new Vector2(8, -TextSize), TextSize);
        if (item.ShowLabel && value.Points.Count > 0)
            return (item.Label, projection.Project(value.Points[0]) + new Vector2(9, -LabelSize - 5), LabelSize);
        return null;
    }

    public static double TickStep(double span)
    {
        if (!double.IsFinite(span) || span <= 0) return 1;
        double step = Math.Pow(10, Math.Floor(Math.Log10(span / 8)));
        while (span / step > 18) step *= 2;
        return step;
    }

    public IEnumerable<(string Text, Vector2 Position, Vector2? Tick, bool Horizontal)> AxisLabels(
        ConstructionSnapshot state, GeometryProjection projection, float width, float height)
    {
        if (!state.Axes || state.ThreeDimensional || width < 45 || height < 42) yield break;
        var origin = projection.Project(default);
        float axisY = Math.Clamp(origin.Y, 16, height - 24);
        float axisX = Math.Clamp(origin.X, 24, width - 16);
        bool xAxisVisible = origin.Y >= 0 && origin.Y <= height;
        bool yAxisVisible = origin.X >= 0 && origin.X <= width;
        double xStep = TickStep(state.XMax - state.XMin);
        double yStep = (state.YMax - state.YMin) / xStep <= 36 ? xStep : TickStep(state.YMax - state.YMin);
        foreach (double x in TickValues(state.XMin, state.XMax, xStep))
        {
            float pixel = projection.Project(new(x, 0)).X;
            if (Math.Abs(x) < xStep * .05 || pixel < 12 || pixel > width - 24) continue;
            yield return (x.ToString("G4", CultureInfo.CurrentCulture), new(pixel - 6, axisY + 5),
                xAxisVisible ? new Vector2(pixel, origin.Y) : null, true);
        }
        foreach (double y in TickValues(state.YMin, state.YMax, yStep))
        {
            float pixel = projection.Project(new(0, y)).Y;
            if (Math.Abs(y) < yStep * .05 || pixel < 18 || pixel > height - 18) continue;
            yield return (y.ToString("G4", CultureInfo.CurrentCulture), new(axisX + 6, pixel - AxisSize / 2),
                yAxisVisible ? new Vector2(origin.X, pixel) : null, false);
        }
        if (origin.X >= 10 && origin.X <= width - 20 && origin.Y >= 10 && origin.Y <= height - 22)
            yield return ("0", origin + new Vector2(-AxisSize, 4), null, false);
    }

    private static IEnumerable<double> TickValues(double minimum, double maximum, double step)
    {
        double first = Math.Ceiling(minimum / step) * step;
        for (int index = 0; index < 38; index++)
        {
            double value = first + index * step;
            if (!double.IsFinite(value) || value >= maximum) yield break;
            yield return value;
        }
    }
}
