using InkCanvas.Core.Ink;
using InkCanvas.Features.Board;
using System.Numerics;

namespace InkCanvas.Host.Contracts;

public sealed record BoardFormatPage(Guid Id, Matrix3x2 View, BoardBackground Background, int LayerCount,
    IReadOnlyList<InkStroke> Strokes, IReadOnlyList<BoardImageAsset> Images);

public interface IBoardFormatExtension
{
    string Extension { get; }
    string Label { get; }
    Task<IReadOnlyList<BoardFormatPage>> ReadAsync(string path, CancellationToken token = default);
    Task WriteAsync(string path, IReadOnlyList<BoardFormatPage> pages, CancellationToken token = default);
}
