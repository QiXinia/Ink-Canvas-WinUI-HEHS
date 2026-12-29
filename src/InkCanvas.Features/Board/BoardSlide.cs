using System.Numerics;
using InkCanvas.Core.Ink;

namespace InkCanvas.Features.Board;

/// <summary>Imported sheet identity and paper dimensions in document coordinates, independent of the live viewport.</summary>
public sealed record BoardSlide(Guid Id, Vector2 Size)
{
    public static bool ValidSize(Vector2 size) =>
        size.X is >= 1 and <= 100_000 && size.Y is >= 1 and <= 100_000;

    public static BoardSlide Create(Guid id, Vector2 size) =>
        ValidSize(size) ? new BoardSlide(id != Guid.Empty ? id : Guid.NewGuid(), size) : null;

    internal static Guid ReadId(string id) =>
        Guid.TryParseExact(id?.Trim(), "D", out var parsed) ? parsed : Guid.Empty;

    internal static BoardSlide Parse(string id, float[] size, Guid legacyId)
    {
        var parsed = ReadId(id);
        return size is [var width, var height] ? Create(parsed != Guid.Empty ? parsed : legacyId, new(width, height)) : null;
    }

    public static bool CoversPage(BoardImageAsset image, Vector2 size) =>
        image is { Left: 0, Top: 0, LayerOrder: 0, Opacity: 1, Data.Length: > 0 }
        && image.ContentType?.ToLowerInvariant() is "image/png" or "image/jpeg" or "image/bmp" or "image/gif" or "image/webp"
        && image.Width == size.X && image.Height == size.Y
        && (image.Transform is null or [1, 0, 0, 1, 0, 0]);

    internal Rect IncludeContent(Rect bounds)
    {
        var paper = new Rect(0, 0, Size.X, Size.Y);
        if (bounds.IsEmpty || !float.IsFinite(bounds.Width) || !float.IsFinite(bounds.Height)
            || bounds.Left >= 0 && bounds.Top >= 0 && bounds.Right <= Size.X && bounds.Bottom <= Size.Y)
            return paper;
        // Keep both the original sheet and any handwriting extending beyond it.
        return paper.Union(bounds.Inflate(16));
    }

    internal Matrix3x2 InitialView(Vector2 viewport, IReadOnlyList<InkStroke> strokes, List<BoardImageAsset> images)
    {
        if (!(viewport.X > 0 && viewport.Y > 0) || !float.IsFinite(viewport.X) || !float.IsFinite(viewport.Y))
            return Matrix3x2.Identity;
        var content = Rect.Empty;
        foreach (var stroke in strokes) content = content.Union(stroke.Bounds);
        foreach (var image in images)
            content = content.Union(BoardElementMath.TransformedBounds(image.Left, image.Top, image.Width, image.Height, image.Transform));
        var bounds = IncludeContent(content);
        float scale = Math.Min(1, Math.Min(viewport.X / bounds.Width, viewport.Y / bounds.Height));
        return Matrix3x2.CreateTranslation(-bounds.Center) * Matrix3x2.CreateScale(scale)
            * Matrix3x2.CreateTranslation(viewport / 2);
    }

    // A full-size picture alone is never a background. Accept one explicitly
    // marked, unchanged bitmap, independent of the package's resource order.
    internal static void RestoreBackground(BoardSlide slide, List<BoardImageAsset> images, bool legacy)
    {
        BoardImageAsset paper = null;
        foreach (var image in images)
        {
            image.IsPageBackground = paper is null && slide is not null &&
                image.HasBackgroundMarker(legacy) && CoversPage(image, slide.Size);
            image.LegacyAndroidBackground = false;
            if (image.IsPageBackground) paper = image;
        }
        if (paper is not null && images[0] != paper)
        {
            images.Remove(paper);
            images.Insert(0, paper);
        }
    }
}

/// <summary>One decoded page. The optional slide preserves the source sheet across native saves.</summary>
public sealed record BoardInterchangePage(IReadOnlyList<InkStroke> Strokes, IReadOnlyList<BoardImageAsset> Images,
    Matrix3x2 View, BoardBackground Background, int Layers, BoardSlide Slide = null);
