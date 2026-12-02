using System.Numerics;

namespace InkCanvas.AnalyticGeometry.Construction;

public static class GeometryObjectStyle
{
    private static readonly float[][] LinePatterns =
    [
        [], [7, 4], [3, 3], [0, 3], [5, 3, 0, 3],
    ];

    public static ReadOnlySpan<float> Dashes(GeometryLineStyle style) => LinePatterns[(int)style];

    public static float Radius(ConstructionObject item) => item.PointSize > 0 ? (float)item.PointSize : 4.8f;

    public static Vector2[][] MarkerPaths(GeometryPointStyle style, Vector2 point, float radius)
    {
        var x = new Vector2(radius, 0);
        var y = new Vector2(0, radius);
        return style switch
        {
            GeometryPointStyle.Cross => [[point - x - y, point + x + y], [point - x + y, point + x - y]],
            GeometryPointStyle.Plus => [[point - x, point + x], [point - y, point + y]],
            GeometryPointStyle.Diamond or GeometryPointStyle.HollowDiamond => [[point - y, point + x, point + y, point - x, point - y]],
            GeometryPointStyle.TriangleUp => [Triangle(y, x)],
            GeometryPointStyle.TriangleDown => [Triangle(-y, x)],
            GeometryPointStyle.TriangleRight => [Triangle(-x, y)],
            GeometryPointStyle.TriangleLeft => [Triangle(x, y)],
            _ => [],
        };

        Vector2[] Triangle(Vector2 axis, Vector2 width)
            => [point - axis, point + axis * .62f + width, point + axis * .62f - width, point - axis];
    }

    public static bool FilledMarker(GeometryPointStyle style)
        => style is GeometryPointStyle.Diamond or GeometryPointStyle.TriangleUp or GeometryPointStyle.TriangleDown
            or GeometryPointStyle.TriangleLeft or GeometryPointStyle.TriangleRight;

    internal static GeometryLineStyle LineStyleFromXml(int value) => value switch
    {
        10 => GeometryLineStyle.ShortDash,
        15 => GeometryLineStyle.LongDash,
        20 => GeometryLineStyle.Dot,
        30 => GeometryLineStyle.DashDot,
        _ => GeometryLineStyle.Solid,
    };

    internal static int XmlLineStyle(GeometryLineStyle style) => style switch
    {
        GeometryLineStyle.ShortDash => 10,
        GeometryLineStyle.LongDash => 15,
        GeometryLineStyle.Dot => 20,
        GeometryLineStyle.DashDot => 30,
        _ => 0,
    };
}
