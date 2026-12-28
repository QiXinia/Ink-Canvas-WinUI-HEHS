#:project ../src/InkCanvas.Core/InkCanvas.Core.csproj
#:property PublishAot=false
#:property NuGetAudit=false
// Emits the Windows contours for tools/check-mobile-shapes.mjs. No UI, screenshots or saved fixtures.
using System.Numerics;
using System.Text.Json;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Shapes;

var attrs = new StrokeAttributes { TaperKind = TaperKind.None, BaseWidth = 2 };
var origin = new Vector2(120, 160);
var targets = new Vector2[] { new(235, 238), new(30, 70), new(232, 97), new(54, 255) };
var drags = new Vector2[] { new(34, -36), new(-44, 28), new(-23, -37), new(28, 42) };
for (int index = 0; index <= (int)ShapeKind.CircularSegment; index++)
{
    var kind = (ShapeKind)index;
    for (int i = 0; i < targets.Length; i++)
    {
        var target = targets[i];
        var offset = drags[i];
        // Mobile polygons use a circle in the dragged rectangle. Windows accepts rectangular radii.
        if (kind == ShapeKind.Polygon)
        {
            var radius = Math.Min(Math.Abs(origin.X - target.X), Math.Abs(origin.Y - target.Y));
            target = origin + new Vector2(MathF.CopySign(radius, target.X - origin.X), MathF.CopySign(radius, target.Y - origin.Y));
        }
        var strokes = ShapeGenerator.Generate(kind, origin, target, attrs);
        Write(kind, origin, target, Vector2.Zero, strokes);
        if (ShapeGenerator.IsTwoStepSolid(kind))
            Write(kind, origin, target, offset, ShapeGenerator.GenerateSolid(kind, origin, target, offset, attrs));
    }
}

// Regenerate the saved, transformed shape with the real Windows editor as well.
if (Console.IsInputRedirected)
{
    while (Console.ReadLine() is { Length: > 0 } line)
    {
        var source = JsonSerializer.Deserialize<ShapeSource>(line);
        if (source?.Geometry is not { IsEditable: true } geometry)
            throw new InvalidDataException("Expected editable Windows geometry");
        var regenerated = geometry.Generate(attrs, source.GroupId);
        Console.WriteLine(JsonSerializer.Serialize(new {
            saved = source.GroupId, kind = (int)geometry.Kind,
            paths = regenerated.Select(s => s.Points.Select(p => new[] { p.X, p.Y }))
        }));
    }
}

static void Write(ShapeKind kind, Vector2 start, Vector2 end, Vector2 offset, List<InkStroke> strokes) =>
    Console.WriteLine(JsonSerializer.Serialize(new {
        name = kind.ToString(), kind = (int)kind, points = new[] { start.X, start.Y, end.X, end.Y, offset.X, offset.Y },
        paths = strokes.Select(s => s.Points.Select(p => new[] { p.X, p.Y }))
    }));
