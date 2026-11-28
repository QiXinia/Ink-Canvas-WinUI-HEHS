using System.Numerics;
using InkCanvas.Core.Ink;

namespace InkCanvas.Core.Shapes;

public readonly record struct GridShapeOptions(int Spacing, int Rows, int Columns, int Rings, int Sectors)
{
    public const int MinimumSpacing = 4;
    public const int MaximumSpacing = 256;
    public const int MaximumTableDivisions = 48;
    public const int MaximumRings = 16;
    public const int MaximumSectors = 48;
    private const int MaximumSpacingDivisions = 96;

    public static GridShapeOptions Default => new(32, 4, 5, 5, 12);

    public GridShapeOptions Normalize() => new(
        Math.Clamp(Spacing, MinimumSpacing, MaximumSpacing),
        Math.Clamp(Rows, 1, MaximumTableDivisions),
        Math.Clamp(Columns, 1, MaximumTableDivisions),
        Math.Clamp(Rings, 1, MaximumRings),
        Math.Clamp(Sectors, 2, MaximumSectors));

    public float EffectiveSpacing(float length) => MathF.Max(Normalize().Spacing, length / MaximumSpacingDivisions);
}

public static partial class ShapeGenerator
{
    public static bool IsGridShape(ShapeKind kind)
        => kind is ShapeKind.SquareGrid or ShapeKind.RuledLines or ShapeKind.TableGrid or ShapeKind.PolarGrid;

    internal static List<InkStroke> GenerateGridContours(ShapeKind kind, Vector2 start, Vector2 end,
        GridShapeOptions options, StrokeAttributes attributes)
    {
        var low = Vector2.Min(start, end);
        var high = Vector2.Max(start, end);
        var size = high - low;
        if (!float.IsFinite(size.X) || !float.IsFinite(size.Y) || MathF.Min(size.X, size.Y) < .01f) return [];
        options = options.Normalize();
        var result = new List<InkStroke>();
        if (kind == ShapeKind.PolarGrid)
        {
            var center = low + size / 2;
            float radius = MathF.Min(size.X, size.Y) / 2;
            for (int ring = 1; ring <= options.Rings; ring++)
            {
                var points = new Vector2[FullEllipseSegments + 1];
                float ringRadius = radius * ring / options.Rings;
                for (int index = 0; index < FullEllipseSegments; index++)
                    points[index] = center + PolarRingDirections[index] * ringRadius;
                points[^1] = points[0];
                result.Add(Stroke(attributes, points));
            }
            for (int sector = 0; sector < options.Sectors; sector++)
                result.Add(Stroke(attributes, center, center + radius * UnitDirection(sector, options.Sectors)));
            return result;
        }
        if (kind == ShapeKind.RuledLines)
        {
            float spacing = options.EffectiveSpacing(size.Y);
            float first = MathF.Min(spacing, size.Y) / 2;
            for (int index = 0; first + index * spacing < size.Y; index++)
                Horizontal(low.Y + first + index * spacing);
            return result;
        }

        result.Add(Stroke(attributes, low, new(high.X, low.Y), high, new(low.X, high.Y), low));
        if (kind == ShapeKind.TableGrid)
        {
            for (int row = 1; row < options.Rows; row++) Horizontal(low.Y + size.Y * (row / (float)options.Rows));
            for (int column = 1; column < options.Columns; column++) Vertical(low.X + size.X * (column / (float)options.Columns));
        }
        else
        {
            float spacing = options.EffectiveSpacing(MathF.Max(size.X, size.Y));
            for (int row = 1; row * spacing < size.Y - .001f; row++) Horizontal(low.Y + row * spacing);
            for (int column = 1; column * spacing < size.X - .001f; column++) Vertical(low.X + column * spacing);
        }
        return result;

        void Horizontal(float y) => result.Add(Stroke(attributes, new(low.X, y), new(high.X, y)));
        void Vertical(float x) => result.Add(Stroke(attributes, new(x, low.Y), new(x, high.Y)));
    }

    private static readonly Vector2[] PolarRingDirections =
        Enumerable.Range(0, FullEllipseSegments).Select(index => UnitDirection(index, FullEllipseSegments)).ToArray();

    private static Vector2 UnitDirection(int index, int count)
    {
        var (sin, cos) = MathF.SinCos(index * (MathF.Tau / count));
        return new(cos, sin);
    }
}
