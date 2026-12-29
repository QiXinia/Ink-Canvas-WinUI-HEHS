using System.Numerics;
using System.Text.Json;
using InkCanvas.Core.Ink;
using InkCanvas.Ink;
using InkCanvas.Modules.ShapeExpansion;
using InkCanvas.Platform.Windows;
using Xunit;

namespace InkCanvas.Core.Tests;

public sealed class MobileSelectionTransformTests
{
    private static Vector2? Coordinate(JsonElement item, string name) =>
        item.TryGetProperty(name, out var p) ? new Vector2(p[0].GetSingle(), p[1].GetSingle()) : null;

    [Fact]
    public void TouchTransformFixturesMatchDesktopPreviewApplyAndUndo()
    {
        using var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Shared", "selection-transforms.json")));
        Assert.Equal(1, json.RootElement.GetProperty("version").GetInt32());
        var names = new HashSet<string>();
        var plugin = new ShapeExpansionModule();
        var view = Matrix3x2.CreateRotation(0.3f) * Matrix3x2.CreateScale(1.5f) * Matrix3x2.CreateTranslation(90, 200);
        foreach (var item in json.RootElement.GetProperty("cases").EnumerateArray())
        {
            string name = item.GetProperty("name").GetString();
            Assert.True(names.Add(name), name);
            var mode = item.GetProperty("mode").GetString() switch
            {
                "rotate" => AdvancedSelectionMode.Rotate,
                "axis" => AdvancedSelectionMode.AxisReflection,
                "point" => AdvancedSelectionMode.PointReflection,
                _ => throw new InvalidDataException(name)
            };
            using var board = new InkController { GetPolygonExtension = () => plugin, ViewTransform = view };
            var stroke = new InkStroke(new StrokeAttributes { BaseWidth = 2, TaperKind = TaperKind.None });
            stroke.AddPoint(120, 44);
            stroke.AddPoint(195, 138);
            stroke.Complete();
            board.Document.Add(stroke);
            board.SelectAll();
            var original = stroke.Points.Select(p => p.Position).ToArray();
            Assert.True(board.BeginAdvancedSelection(mode), name);
            OverlayPointer Touch(Vector2 p)
            {
                var screen = Vector2.Transform(p, board.ViewTransform);
                return new OverlayPointer(15, screen.X, screen.Y, .5f, 4, 4, OverlayPointerKind.Touch, 0);
            }
            if (Coordinate(item, "first") is { } a)
            {
                var b = Coordinate(item, "second") ?? a;
                board.OnPointerDown(Touch(a));
                board.OnPointerMove(Touch(b));
                board.OnPointerUp(Touch(b));
            }
            if (item.TryGetProperty("angle", out var degrees)) board.SetAdvancedRotationAngle(degrees.GetSingle());
            bool apply = item.GetProperty("canApply").GetBoolean();
            Assert.True(board.CanCommitAdvancedSelection == apply, name + " eligibility");
            var expected = item.GetProperty("matrix").EnumerateArray().Select(x => x.GetSingle()).ToArray();
            var preview = board.AdvancedSelection.Value.Matrix;
            float[] actual = [preview.M11, preview.M12, preview.M21, preview.M22, preview.M31, preview.M32];
            Assert.Equal(6, expected.Length);
            for (int i = 0; i < actual.Length; i++)
                Assert.True(MathF.Abs(actual[i] - expected[i]) < .001f, $"{name} matrix[{i}] = {actual[i]} expected {expected[i]}");
            Assert.Equal(original, stroke.Points.Select(p => p.Position).ToArray());
            Assert.Equal(0, board.History.UndoCount);
            Assert.Equal(apply, board.CommitAdvancedSelection());
            if (!apply)
            {
                Assert.True(board.CancelAdvancedSelection());
                Assert.True(board.HasSelection);
                Assert.Equal(0, board.History.UndoCount);
                continue;
            }
            void CheckApplied()
            {
                Assert.Equal(1, board.History.UndoCount);
                for (int i = 0; i < original.Length; i++)
                    Assert.InRange(Vector2.Distance(Vector2.Transform(original[i], preview), stroke.Points[i].Position), 0, .001f);
            }
            CheckApplied();
            board.Undo();
            Assert.Equal(original, stroke.Points.Select(p => p.Position).ToArray());
            board.Redo();
            CheckApplied();
        }
        Assert.Contains("pending-endpoint", names);
        Assert.Contains("sloping-line-reversed", names);
        Assert.Contains("negative-arbitrary-angle", names);
    }
}
