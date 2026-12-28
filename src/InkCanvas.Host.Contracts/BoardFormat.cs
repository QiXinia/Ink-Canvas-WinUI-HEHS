using InkCanvas.Core.Ink;
using InkCanvas.Features.Board;
using System.Numerics;

namespace InkCanvas.Host.Contracts;

public sealed record BoardFileType(string Label, string Extension, string CompanionSuffix = null)
{
    public static BoardFileType Native { get; } = new("Ink Canvas 白板", ".icink");
    public static BoardFileType Pdf { get; } = new("PDF 文档", ".pdf");
    public bool CanPreview { get; init; } = true;
    public string DisplayName => $"{Label} (*{Extension})";
    public bool Matches(string path) => Extension.Equals(Path.GetExtension(path), StringComparison.OrdinalIgnoreCase);
}

public sealed record BoardFormatPage(Guid Id, Matrix3x2 View, BoardBackground Background, int LayerCount,
    IReadOnlyList<InkStroke> Strokes, IReadOnlyList<BoardImageAsset> Images);

public interface IBoardFormatExtension
{
    string Extension { get; }
    string Label { get; }
    string CompanionSuffix => null;
    Task<IReadOnlyList<BoardFormatPage>> ReadAsync(string path, CancellationToken token = default);
    Task WriteAsync(string path, IReadOnlyList<BoardFormatPage> pages, CancellationToken token = default);
}

public interface IBoardFormatCatalog
{
    IReadOnlyList<IBoardFormatExtension> Formats { get; }
}
