using System.Numerics;
using System.Text.Json;
using InkCanvas.Core.Input;
using Xunit;

namespace InkCanvas.Core.Tests;

public sealed class MobileEraserSpeedTests
{
    [Fact]
    public void SharedSamplesUseVisibleRadiusAtEveryZoom()
    {
        using var data = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Shared", "eraser-speed.json")));
        Assert.Equal(1, data.RootElement.GetProperty("version").GetInt32());
        var cases = data.RootElement.GetProperty("cases");
        Assert.NotEmpty(cases.EnumerateArray());
        foreach (var item in cases.EnumerateArray())
        {
            var path = item.GetProperty("samples");
            float scale = item.GetProperty("scale").GetSingle();
            float basis = item.GetProperty("baseRadius").GetSingle() / scale;
            float radius = basis;
            var speed = new EraserSpeed(new Vector2(path[0][1].GetSingle(), path[0][2].GetSingle()), path[0][0].GetUInt32());
            foreach (var step in path.EnumerateArray())
            {
                radius = speed.Update(new Vector2(step[1].GetSingle(), step[2].GetSingle()),
                    step[0].GetUInt32(), basis, radius, scale);
                Assert.InRange(Math.Abs(radius * scale - step[3].GetSingle()), 0f, .001f);
            }
        }
    }
}
