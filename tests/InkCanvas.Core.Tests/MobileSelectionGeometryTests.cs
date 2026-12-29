using System.Numerics;
using System.Text.Json;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Selection;
using Xunit;

namespace InkCanvas.Core.Tests;

public sealed class MobileSelectionGeometryTests
{
    private static Matrix3x2 Matrix(JsonElement a) => new(a[0].GetSingle(), a[1].GetSingle(), a[2].GetSingle(),
        a[3].GetSingle(), a[4].GetSingle(), a[5].GetSingle());

    private static InkStroke Mark(JsonElement item)
    {
        bool filled = item.TryGetProperty("rings", out var rings);
        float width = filled ? 1 : item.GetProperty("width").GetSingle();
        var stroke = new InkStroke(new StrokeAttributes { BaseWidth = width, TaperKind = TaperKind.None });
        if (filled)
            stroke.ShapeSource = new ShapeSource(Guid.NewGuid(), "fixture", "{}")
            {
                FilledContourLengths = rings.EnumerateArray().Select(r => r.GetArrayLength()).ToArray()
            };
        IEnumerable<JsonElement> points = filled ? rings.EnumerateArray().SelectMany(r => r.EnumerateArray())
            : item.GetProperty("points").EnumerateArray();
        stroke.RestorePoints(points.Select(p => new InkPoint(p[0].GetSingle(), p[1].GetSingle(), .5f, width, 0)));
        stroke.Complete();
        return stroke;
    }

    [Fact]
    public void SharedRegionsMatchTheDesktopSelectionTools()
    {
        using var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Shared", "selection-regions.json")));
        Assert.Equal(1, json.RootElement.GetProperty("version").GetInt32());
        var names = new HashSet<string>();
        foreach (var item in json.RootElement.GetProperty("cases").EnumerateArray())
        {
            string name = item.GetProperty("name").GetString();
            Assert.True(names.Add(name), name);
            var lasso = new LassoGeometry(item.GetProperty("lasso").EnumerateArray().Select(p => new Vector2(p[0].GetSingle(), p[1].GetSingle())));
            var view = item.TryGetProperty("view", out var transform) ? Matrix(transform) : Matrix3x2.Identity;
            var region = new SelectionContainment(lasso, view);
            Assert.True(lasso.IsValid == item.GetProperty("valid").GetBoolean(), name + " validity");
            bool full, partial;
            if (item.TryGetProperty("bounds", out var b))
            {
                var frame = new SelectionFrame(new Rect(b[0].GetSingle(), b[1].GetSingle(), b[2].GetSingle(), b[3].GetSingle()),
                    Matrix(item.GetProperty("matrix")));
                full = region.ContainsFrame(frame);
                partial = lasso.IntersectsFrame(frame, view);
            }
            else
            {
                var stroke = Mark(item);
                full = region.ContainsStroke(stroke);
                partial = lasso.IntersectsStroke(stroke, view);
            }
            Assert.True(full == item.GetProperty("full").GetBoolean(), name + " full");
            Assert.True(partial == item.GetProperty("partial").GetBoolean(), name + " partial");
        }
        Assert.NotEmpty(names);
    }
}
