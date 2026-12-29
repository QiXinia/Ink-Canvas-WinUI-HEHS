using System.Text.Json;
using InkCanvas.Core.Input;
using InkCanvas.Core.Settings;
using Xunit;

namespace InkCanvas.Core.Tests;

public sealed class MobileTouchCalibrationTests
{
    private static JsonDocument Fixture() => JsonDocument.Parse(
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Shared", "palm-calibration.json")));

    [Fact]
    public void InvalidOrMissingContactSizesAreNeverUsedForCalibration()
    {
        using var data = Fixture();
        Assert.Equal(1, data.RootElement.GetProperty("version").GetInt32());
        var cases = data.RootElement.GetProperty("measurements");
        Assert.True(cases.GetArrayLength() >= 9);
        foreach (var item in cases.EnumerateArray())
        {
            bool accepted = TouchCalibration.TryMeasure(item.GetProperty("width").GetDouble(),
                item.GetProperty("height").GetDouble(), item.GetProperty("quad").GetBoolean(), out double size);
            var expected = item.GetProperty("size");
            Assert.Equal(expected.ValueKind != JsonValueKind.Null, accepted);
            if (accepted) Assert.Equal(expected.GetDouble(), size, 6);
        }
    }

    [Fact]
    public void CalibratedThresholdSeparatesFingerAndPalmWithAMargin()
    {
        using var data = Fixture();
        var cases = data.RootElement.GetProperty("thresholds");
        Assert.True(cases.GetArrayLength() >= 12);
        foreach (var item in cases.EnumerateArray())
        {
            double[] Sizes(string key) => item.GetProperty(key).EnumerateArray().Select(p => p.GetDouble()).ToArray();
            double threshold = TouchCalibration.FindThreshold(Sizes("fingers"), Sizes("palms"));
            Assert.Equal(item.GetProperty("threshold").GetDouble(), threshold, 6);
            if (threshold <= 0) continue;
            var preferences = new AdvancedSettings();
            TouchIntent Classify(double size) => TouchContactClassifier.Classify(size, preferences,
                nibMode: false, calibratedPalmThreshold: threshold).Intent;
            Assert.Equal(TouchIntent.Draw, Classify(threshold));
            Assert.Equal(TouchIntent.Draw, Classify(Sizes("fingers").Max()));
            Assert.Equal(TouchIntent.EraseByPoint, Classify(Sizes("palms").Min()));
        }
    }
}
