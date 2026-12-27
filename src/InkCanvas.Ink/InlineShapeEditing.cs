using System.Numerics;
using InkCanvas.Core.Ink;

namespace InkCanvas.Ink;

public readonly record struct InlineShapeHandle(Vector2 Position, string Label, Vector2? TrackStart = null, Vector2? TrackEnd = null);
public sealed record InlineShapeUpdate(IReadOnlyList<InkStroke> Strokes, InlineShapeHandle Handle);

public interface IInlineShapeProvider
{
    IInlineShapeEditor TryCreate(InkStroke stroke);
}

public interface IInlineShapeEditor
{
    IReadOnlyList<InlineShapeHandle> Handles { get; }
    // Optional, cheap projection for immediate pointer feedback while the full construction computes.
    InlineShapeHandle? ProjectHandle(int handleIndex, Vector2 position) => null;
    Task<InlineShapeUpdate> MoveAsync(int handleIndex, Vector2 position, bool preview, CancellationToken token);
    void ShowHandle(int handleIndex, InlineShapeHandle handle);
    void ResetPreview();
}
