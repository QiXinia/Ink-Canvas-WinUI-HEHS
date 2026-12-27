using System.Numerics;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Input;
using InkCanvas.Ink;
using InkCanvas.Platform.Windows;
using Xunit;

namespace InkCanvas.Core.Tests;

public sealed class InputEnhancementTests
{
    [Fact]
    public void PredictionUsesTransientCoordinatesAndRejectsSuddenTurns()
    {
        using var ink = new InkController { PredictionMode = InkPredictionMode.Standard, RecognizeShapes = false };
        var pen = new OverlayPointer(1, 100, 100, .5f, 0, 0, OverlayPointerKind.Pen, 100);
        ink.OnPointerDown(pen);
        for (uint index = 1; index <= 4; index++)
            ink.OnPointerMove(pen with { X = 100 + index * 10, TimeMs = 100 + index * 10 });
        var live = Assert.Single(ink.LiveStrokes);
        int count = live.Count;
        Assert.True(ink.TryPredictInkTail(live, 1, out var tail));
        Assert.InRange(tail.X - live.Points[^1].X, 1, 14);
        Assert.Equal(count, live.Count);
        ink.OnPointerMove(pen with { X = 140, Y = 117, TimeMs = 150 });
        Assert.False(ink.TryPredictInkTail(live, 1, out _));
        ink.OnPointerUp(pen with { X = 140, Y = 117, TimeMs = 155 });
        Assert.Equal(count + 1, Assert.Single(ink.Document.Strokes).Count);
    }

    [Fact]
    public void ParallelPalmEraseUndoPreservesInkWrittenWhileErasing()
    {
        using var ink = new InkController { PalmMode = PalmTouchMode.ParallelErase, RecognizeShapes = false, EraserRadius = 15 };
        var original = new InkStroke(new());
        original.AddPoint(20, 80);
        original.AddPoint(110, 80);
        original.Complete();
        ink.Document.Add(original);
        var palm = Touch(1, 75, 80, 100, width: 75);
        ink.OnPointerDown(palm);
        Assert.DoesNotContain(original, ink.Document.Strokes);

        var nearby = Touch(2, 80, 83, 110);
        ink.OnPointerDown(nearby);
        ink.OnPointerUp(nearby with { TimeMs = 115 });
        var writer = Touch(3, 300, 80, 120);
        ink.OnPointerDown(writer);
        ink.OnPointerMove(writer with { X = 340, TimeMs = 140 });
        ink.OnPointerUp(writer with { X = 340, TimeMs = 150 });
        var written = Assert.Single(ink.Document.Strokes, stroke => stroke.Bounds.Left > 250);
        ink.OnPointerUp(palm with { TimeMs = 180 });

        ink.Undo();
        Assert.Equal(new[] { original, written }, ink.Document.Strokes);
        ink.Undo();
        Assert.Same(original, Assert.Single(ink.Document.Strokes));
    }

    [Fact]
    public void TwoPalmsShareOneUndoAndKeepWritingInTheClearArea()
    {
        using var ink = new InkController { PalmMode = PalmTouchMode.ParallelErase, RecognizeShapes = false };
        var one = Touch(1, 100, 90, 100, width: 75);
        var two = Touch(2, 500, 90, 110, width: 75);
        var falseDot = Touch(8, 497, 90, 78);
        ink.OnPointerDown(falseDot);
        ink.OnPointerUp(falseDot with { TimeMs = 85 });
        var dot = Assert.Single(ink.Document.Strokes);

        var first = new InkStroke(new()); first.AddPoint(100, 90); first.Complete();
        var second = new InkStroke(new()); second.AddPoint(500, 152); second.Complete();
        ink.Document.AddRange([first, second]);
        ink.OnPointerDown(one);
        ink.OnPointerDown(two);
        Assert.DoesNotContain(first, ink.Document.Strokes);
        Assert.DoesNotContain(dot, ink.Document.Strokes);

        var writer = Touch(3, 300, 90, 120);
        ink.OnPointerDown(writer);
        ink.OnPointerMove(writer with { X = 350, TimeMs = 138 });
        ink.OnPointerUp(writer with { X = 350, TimeMs = 145 });
        var written = Assert.Single(ink.Document.Strokes, stroke => stroke.Bounds.Left is > 250 and < 400);

        ink.OnPointerUp(one with { TimeMs = 150 });
        Assert.True(ink.HasActiveInteraction);
        ink.OnPointerMove(two with { Y = 152, TimeMs = 161 });
        ink.OnPointerUp(two with { Y = 152, TimeMs = 172 });
        Assert.Same(written, Assert.Single(ink.Document.Strokes));
        ink.Undo();
        Assert.Contains(first, ink.Document.Strokes);
        Assert.Contains(second, ink.Document.Strokes);
        Assert.Contains(dot, ink.Document.Strokes);
        Assert.Contains(written, ink.Document.Strokes);
    }

    [Fact]
    public void LiftHookCorrectionLeavesSamplesAloneAndRejectsAPerpendicularUpPacket()
    {
        using var ink = new InkController { RepairLiftHook = true, UseHardwarePressure = true, RecognizeShapes = false };
        var pointer = new OverlayPointer(1, 100, 80, .5f, 0, 0, OverlayPointerKind.Pen, 100) { HasPressure = true };
        ink.OnPointerDown(pointer);
        for (uint i = 1; i <= 6; i++)
            ink.OnPointerMove(pointer with { X = 100 + i * 9, TimeMs = 100 + i * 9 });
        var points = Assert.Single(ink.LiveStrokes).Points.ToArray();
        ink.OnPointerUp(pointer with { X = 154, Y = 94, TimeMs = 155, Pressure = 0 });
        Assert.Equal(points, Assert.Single(ink.Document.Strokes).Points);
    }

    [Fact]
    public void CircularEraserExpandsAtSpeedAndRelaxationIsBounded()
    {
        var speed = new EraserSpeed(Vector2.Zero, 100);
        float radius = 20;
        for (uint i = 1; i <= 10; i++)
            radius = speed.Update(new(i * 50, 0), 100 + i * 16, 20, radius, 1);
        Assert.InRange(radius, 25, 36);
        for (uint i = 11; i <= 45; i++)
            radius = speed.Update(new(500, 0), 100 + i * 16, 20, radius, 1);
        Assert.InRange(radius, 15, 17);
    }

    [Fact]
    public void TouchReconnectKeepsOneStrokeAndOneUndo()
    {
        using var ink = new InkController { ReconnectTouchEnabled = true, RecognizeShapes = false };
        var first = Touch(5, 100, 100, 100);
        ink.OnPointerDown(first);
        ink.OnPointerMove(first with { X = 110, TimeMs = 115 });
        ink.OnPointerMove(first with { X = 120, TimeMs = 130 });
        ink.OnPointerUp(first with { X = 120, TimeMs = 132 });
        Assert.True(ink.HasPendingTouchLift);
        Assert.Empty(ink.Document.Strokes);
        var second = Touch(6, 132, 100, 150);
        ink.OnPointerDown(second);
        ink.OnPointerMove(second with { X = 148, TimeMs = 166 });
        ink.OnPointerUp(second with { X = 148, TimeMs = 170 });
        ink.FlushTouchLift();
        Assert.True(Assert.Single(ink.Document.Strokes).Count >= 5);
        ink.Undo();
        Assert.Empty(ink.Document.Strokes);
    }

    [Fact]
    public void LaserTrailDoesNotWriteHistoryOrInkAndSurvivesToolSwitch()
    {
        using var ink = new InkController { Tool = InkTool.Laser };
        var input = Touch(1, 100, 100, 100);
        ink.OnPointerDown(input);
        ink.OnPointerMove(input with { X = 145, TimeMs = 115 });
        ink.OnPointerUp(input with { X = 190, TimeMs = 130 });
        Assert.Equal(3, ink.LaserTrail.Count);
        Assert.Empty(ink.Document.Strokes);
        Assert.False(ink.History.CanUndo);
        ink.Tool = InkTool.Pen;
        Assert.Equal(3, ink.LaserTrail.Count);
    }

    private static OverlayPointer Touch(uint id, float x, float y, uint time, float width = 5)
        => new(id, x, y, .5f, width, width, OverlayPointerKind.Touch, time);
}
