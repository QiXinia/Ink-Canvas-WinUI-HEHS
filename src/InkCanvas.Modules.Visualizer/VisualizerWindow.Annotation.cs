using System.Numerics;
using InkCanvas.Core.Ink;
using InkCanvas.Ink;

namespace InkCanvas.Modules.Visualizer;

internal sealed partial class VisualizerWindow
{

    private static void ReplaceInk(InkController ink, IReadOnlyList<InkStroke> strokes)
    {
        using var batch = ink.Document.DeferNotifications();
        ink.Document.Clear();
        if (strokes is not null) ink.Document.AddRange(strokes);
        ink.History.Clear();
    }

    private static IReadOnlyList<InkStroke> ReprojectInk(IReadOnlyList<InkStroke> strokes, Func<Vector2, Vector2> project)
    {
        var result = new List<InkStroke>(strokes.Count);
        foreach (var stroke in strokes)
        {
            var points = new List<InkPoint>(stroke.Count);
            float sum = 0;
            foreach (var sample in stroke.Points)
            {
                var point = project(sample.Position);
                if (!float.IsFinite(point.X) || !float.IsFinite(point.Y) || Math.Abs(point.X) > 100000 || Math.Abs(point.Y) > 100000) continue;
                var x = project(sample.Position + Vector2.UnitX) - point;
                var y = project(sample.Position + Vector2.UnitY) - point;
                float scale = MathF.Sqrt(Math.Abs(x.X * y.Y - x.Y * y.X));
                scale = float.IsFinite(scale) ? Math.Clamp(scale, .05f, 20) : 1;
                sum += scale;
                points.Add(sample with { X = point.X, Y = point.Y, Width = sample.Width * scale });
            }
            if (points.Count == 0) continue;
            var copy = new InkStroke(stroke.Attributes.Clone()) { Id = stroke.Id, LayerOrder = stroke.LayerOrder };
            copy.Attributes.BaseWidth *= sum / points.Count;
            copy.RestorePoints(points);
            copy.Complete();
            result.Add(copy);
        }
        return result;
    }
}

