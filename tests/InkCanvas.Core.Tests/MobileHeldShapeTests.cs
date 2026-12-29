using System.Text.Json;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Recognition;
using Xunit;

namespace InkCanvas.Core.Tests;

public sealed class MobileHeldShapeTests
{
    [Fact]
    public void RecognitionMatchesMobileDwellSamples()
    {
        using var data = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Shared", "held-shapes.json")));
        Assert.Equal(1, data.RootElement.GetProperty("version").GetInt32());
        var cases = data.RootElement.GetProperty("cases");
        Assert.True(cases.GetArrayLength() >= 20);
        foreach (var item in cases.EnumerateArray())
        {
            var strokes = new List<InkStroke>();
            foreach (var path in item.GetProperty("strokes").EnumerateArray())
            {
                var stroke = new InkStroke(new() { TaperKind = TaperKind.None });
                foreach (var point in path.EnumerateArray()) stroke.AddPoint(point[0].GetSingle(), point[1].GetSingle());
                strokes.Add(stroke);
            }
            var expected = (RecognizedShape)item.GetProperty("kind").GetInt32();
            var actual = ShapeRecognizer.RecognizeHeld(strokes).Shape;
            string? id = item.GetProperty("id").GetString();
            Assert.True(actual == expected, $"{id} expected {expected}, got {actual}");
        }
    }
}
