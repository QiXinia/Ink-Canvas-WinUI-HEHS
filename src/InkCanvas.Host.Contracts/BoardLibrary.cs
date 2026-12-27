using Microsoft.UI.Xaml;

namespace InkCanvas.Host.Contracts;

public interface IBoardLibraryHost
{
    bool SupportsPdfClassification => false;
    Task<InkCanvas.Features.Board.BoardArchiveMetadata> ReadPdfClassificationAsync(string path, CancellationToken token)
        => Task.FromResult<InkCanvas.Features.Board.BoardArchiveMetadata>(null);
    Task WritePdfClassificationAsync(string path, string level, string subject, long length, DateTime modified, CancellationToken token)
        => Task.FromException(new NotSupportedException());
    string DefaultDirectory { get; }
    string DataDirectory { get; }
    IReadOnlyList<BoardFileType> BoardFileTypes => new[] { BoardFileType.Native };
    IReadOnlyList<BoardFileType> OpenFileTypes => BoardFileTypes;
    void ConfigureWindow(Window window);
    Task<bool> OpenBoardAsync(string path);
    async Task<(bool Opened, Guid? BoardDocumentId)> OpenBoardForAssistantAsync(string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return (await OpenBoardAsync(path), null);
    }
    Task<(int PageCount, byte[] Png)> PreviewBoardAsync(string path, int page, CancellationToken token) =>
        InkCanvas.Features.Board.BoardService.ReadPagePreviewAsync(path, page, token);
    IAiDocumentBridge DocumentAi => null;
}

public interface IBoardLibraryService
{
    void Relocate(string previous, string path) { }
    void Open();
    Task<string> PickOpenAsync(IReadOnlyList<string> extensions);
    Task<string> PickSaveAsync(string suggestedName);
}
