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
        if (!item.ShowLabel) return null;
        GeoVector? location = value.Kind switch
        {
            GeometryKind.Point or GeometryKind.Line or GeometryKind.Ray => value.Origin,
            GeometryKind.Segment => value.Origin + value.Direction / 2,
            GeometryKind.Vector when value.Paths.Count > 0 => value.Paths[0][0] + value.Direction / 2,
            GeometryKind.Circle => value.Origin + new GeoVector(value.Radius, 0),
            _ when value.Points.Count > 0 => value.Points[0],
            _ => null,
        };
        if (location is null) return null;
        string text = item.LabelMode switch
        {
            GeometryLabelMode.NameAndValue => $"{item.Label} = {value.Display}",
            GeometryLabelMode.Value => value.Display,
            GeometryLabelMode.Caption => ReadCaption(item, value),
            GeometryLabelMode.CaptionAndValue => $"{ReadCaption(item, value)} = {value.Display}",
            _ => item.Label,
        };
        float offset = value.Kind == GeometryKind.Point ? GeometryObjectStyle.Radius(item) : 5;
        return (text, projection.Project(location.Value) + new Vector2(offset + 4, -LabelSize - offset), LabelSize);
    }

    private static string ReadCaption(ConstructionObject item, GeometryValue value)
    {
        if (string.IsNullOrWhiteSpace(item.Caption)) return item.Label;
        var coordinates = value.Origin;
        if (value.Kind == GeometryKind.Line && value.Direction.Z == 0)
            coordinates = new(-value.Direction.Y, value.Direction.X,
                value.Direction.Y * value.Origin.X - value.Direction.X * value.Origin.Y);
        return System.Text.RegularExpressions.Regex.Replace(item.Caption, "%[nvdfxyz]", match => match.Value switch
        {
            "%n" => item.Label, "%v" => value.Display, "%d" or "%f" => item.Definition,
            "%x" => coordinates.X.ToString("G6"), "%y" => coordinates.Y.ToString("G6"),
            "%z" => coordinates.Z.ToString("G6"), _ => match.Value,
        });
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
