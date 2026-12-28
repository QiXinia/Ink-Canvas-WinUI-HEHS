using System.Text;
using System.Text.Json;
using InkCanvas.Core.Presentation;
using Xunit;

namespace InkCanvas.Core.Tests;

public sealed class ExperimentFrameTests
{
    private static string Example()
    {
        using var contract = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Shared", "presentation-v1.json")));
        return contract.RootElement.GetProperty("example").GetRawText();
    }

    [Fact]
    public void SharedExampleRoundTripsWithUnicodeUnitsAndChartValues()
    {
        var frame = ExperimentFrame.Parse(Encoding.UTF8.GetBytes(Example()));
        Assert.Equal(1, frame.Seq);
        Assert.Equal("Pendulum", frame.Title);
        Assert.Equal(4, frame.X.Length);
        Assert.Equal("m/s²", frame.Channels[0].Unit);
        Assert.Equal(-1.33, frame.Channels[0].Values[2]);
        Assert.Equal(frame.X, ExperimentFrame.Parse(frame.Encode()).X);
        var paused = frame with { Seq = 2, Running = false };
        Assert.False(ExperimentFrame.Parse(paused.Encode()).Running);
    }

    [Theory]
    [InlineData("\"title\":", "\"someTitle\":")]
    [InlineData("\"seq\":", "\"seq\":1,\"seq\":")]
    [InlineData("\"running\": true,", "")]
    [InlineData("\"Pendulum\"", "\"Bad\\u202etitle\"")]
    [InlineData("\"Pendulum\"", "\"\\n\"")]
    [InlineData("-1.33", "\"-1.33\"")]
    [InlineData("-1.33", "1e1000")]
    [InlineData("-1.33", "1000000000001")]
    [InlineData("-1.33,", "")]
    [InlineData("\"m/s²\"", "null")]
    public void RejectsMalformedExperimentFrames(string before, string after)
    {
        var data = Encoding.UTF8.GetBytes(Example().Replace(before, after, StringComparison.Ordinal));
        Assert.Throws<InvalidDataException>(() => ExperimentFrame.Parse(data));
    }

    [Fact]
    public void DimensionsAreCheckedBeforeDecodingScreenFrames()
    {
        byte[] jpeg = [0xff, 0xd8, 0xff, 0xc0, 0, 8, 8, 0, 16, 0, 32, 0, 0xff, 0xd9];
        PresentationScreen.ValidateJpeg(jpeg);
        jpeg[9] = 17;
        Assert.Throws<InvalidDataException>(() => PresentationScreen.ValidateJpeg(jpeg));
        jpeg[7] = 16;
        jpeg[8] = 0;
        jpeg[9] = 16;
        jpeg[10] = 0;
        Assert.Throws<InvalidDataException>(() => PresentationScreen.ValidateJpeg(jpeg));
        Assert.Throws<InvalidDataException>(() => PresentationScreen.ValidateJpeg(new byte[PresentationScreen.MaxBytes + 1]));
    }
}
