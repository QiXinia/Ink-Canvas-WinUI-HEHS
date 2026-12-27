using System.Numerics;
using System.Text;
using InkCanvas.Core.Ink;
using InkCanvas.Modules.InkCast;
using Xunit;

namespace InkCanvas.Core.Tests;

public sealed class InkCastActionTests
{
    private static byte[] Fixture() => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "InkCast", "lesson.inkaction.json"));

    [Fact]
    public void LessonRemainsEditableAfterFittingRotatedViewport()
    {
        var action = InkAction.Parse(Fixture());
        Assert.Equal(19, action.PointCount);
        var view = new Matrix3x2(0, 2, -2, 0, 180, -40);
        var strokes = action.Place(new Vector2(600, 300), view);
        Assert.Equal(5, strokes.Length);
        Assert.All(strokes, stroke => Assert.True(stroke.IsCompleted && stroke.ShapeSource is null));
        Assert.True(strokes[2].Attributes.IsHighlighter);
        Assert.Equal(96, strokes[2].Attributes.HighlighterAlpha);
        Assert.Equal(PenNib.Ellipse45, strokes[3].Attributes.Nib);
        var centre = strokes[3].Points[1];
        Assert.Equal(new Vector2(600, 300), Vector2.Transform(centre.Position, view));
        Assert.Equal(2, centre.Width);
        Assert.True(centre.HasPressure);
        Assert.Equal(.75f, centre.Pressure);
        Assert.Equal(-9f, centre.TiltX, 4);
        Assert.Equal(-18f, centre.TiltY, 4);
        Assert.Equal(1949, strokes[4].Attributes.InkWashSeed);
        Assert.Equal(.42f, strokes[4].Attributes.InkWash.Dryness);
        Assert.Throws<InvalidDataException>(() => action.Place(Vector2.One, default));
    }

    [Fact]
    public void CaptureRemovesSourceDataAndAssignsIndependentStrokesOnEveryInsert()
    {
        var original = InkAction.Parse(Fixture()).Place(new Vector2(600, 300), Matrix3x2.Identity);
        original[0].InkLayerIndex = 3;
        original[0].ShapeSource = new ShapeSource(Guid.NewGuid(), "private", "never-export-me");
        var bytes = InkAction.Capture(original).Encode();
        var json = Encoding.UTF8.GetString(bytes);
        foreach (string secret in new[] { "InkLayerIndex", "ObjectFrame", "ShapeSource", "never-export-me", "LayerOrder", original[0].Id.ToString() })
            Assert.DoesNotContain(secret, json);
        var restored = InkAction.Parse(bytes);
        Assert.Equal(1949, restored.Strokes[4].InkWashSeed);
        var independent = restored.Place(new Vector2(600, 300), Matrix3x2.Identity);
        Assert.NotEqual(original[0].Id, independent[0].Id);
        Assert.Equal(original[3].Points[2].Pressure, independent[3].Points[2].Pressure);
    }

    [Theory]
    [InlineData("ink.insert", "clear")]
    [InlineData("\"Version\": 1", "\"Version\": 2")]
    [InlineData("\"Version\": 1", "\"Version\": 0, \"Version\": 1")]
    [InlineData("\"Version\": 1", "\"Version\": 1, \"Path\":\"outside\"")]
    [InlineData("\"Width\":2", "\"Width\":1e999")]
    [InlineData("\"Width\":2", "\"Width\":-1")]
    [InlineData("\"Shape\":true", "\"Shape\":\"true\"")]
    [InlineData("\"Color\":", "\"Script\":\"X\",\"Color\":")]
    [InlineData("0.35,1,0,10,23,1", "1.1,1,0,10,23,1")]
    [InlineData("0.35,1,0,10,23,1", "0.35,1,0,91,23,1")]
    [InlineData("0.35,1,0,10,23,1", "0.35,1,0,10,23,2")]
    [InlineData("\"Angle\":44", "\"Angle\":181")]
    [InlineData("\"Angle\":44", "\"Angle\":null")]
    [InlineData("\"Angle\":44", "\"Command\":\"shell\",\"Angle\":44")]
    [InlineData("\"Color\":", "\"Color\":5,\"Color\":")]
    public void RejectsUnexpectedContent(string original, string replacement)
    {
        string text = Encoding.UTF8.GetString(Fixture());
        Assert.Contains(original, text);
        var bytes = Encoding.UTF8.GetBytes(text.Replace(original, replacement));
        Assert.Throws<InvalidDataException>(() => InkAction.Parse(bytes));
    }

    [Fact]
    public void BoundsCountsAndInputBytesBeforeCreatingInk()
    {
        var action = InkAction.Parse(Fixture());
        var simple = action.Strokes[0] with { Points = [[1f, 2f, 0f, 0f, 4f]] };
        var full = simple with { Points = Enumerable.Repeat(simple.Points[0], 4096).ToArray() };
        var maximum = action with { Strokes = [full, full, full, full] };
        Assert.Equal(16384, InkAction.Parse(maximum.Encode()).PointCount);
        Assert.Throws<InvalidDataException>(() => (maximum with { Strokes = [.. maximum.Strokes, simple] }).Encode());
        Assert.Throws<InvalidDataException>(() => (action with { Strokes = [full with { Points = [.. full.Points, simple.Points[0]] }] }).Encode());
        Assert.Throws<InvalidDataException>(() => (action with { Strokes = Enumerable.Repeat(simple, 257).ToArray() }).Encode());
        Assert.Throws<InvalidDataException>(() => InkAction.Parse(new byte[InkAction.MaxBytes + 1]));
    }
}
