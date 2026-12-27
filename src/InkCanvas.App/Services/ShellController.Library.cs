using InkCanvas.Core.Localization;
using InkCanvas.Core.Settings;
using InkCanvas.Host.Contracts;
using Microsoft.UI.Xaml;

namespace InkCanvas.App.Services;

public sealed partial class ShellController
{
    internal async Task OpenLibraryDocumentAsync(string path)
    {
        try { await new LibraryHost(this).OpenBoardAsync(path); }
        catch (Exception ex) { if (!_disposed) await NotifyAsync(Loc.T("app.notice.openLibraryFailed.title"), ex.GetBaseException().Message); }
    }
    private sealed class LibraryHost(ShellController shell) : IBoardLibraryHost
    {
        public bool SupportsPdfClassification => shell.Services.Modules.GetExport<IPdfFileService>()?.SupportsClassification == true;
        public Task<InkCanvas.Features.Board.BoardArchiveMetadata> ReadPdfClassificationAsync(string path, CancellationToken token)
            => shell.Services.Modules.GetExport<IPdfFileService>()?.ReadClassificationAsync(path, token) ?? Task.FromResult<InkCanvas.Features.Board.BoardArchiveMetadata>(null);
        public Task WritePdfClassificationAsync(string path, string level, string subject, long length, DateTime modified, CancellationToken token)
            => shell.Services.Modules.GetExport<IPdfFileService>()?.WriteClassificationAsync(path, level, subject, length, modified, token)
                ?? Task.FromException(new NotSupportedException());
        public IAiDocumentBridge DocumentAi => shell._documentAi;
        public string DefaultDirectory => ArchivePolicy.ResolveDirectory(shell.Services.Settings.Archive.DefaultDirectory);
        public string DataDirectory => Path.Combine(shell.Services.Store.Directory, "PluginData", "inkcanvas.library");
        public IReadOnlyList<BoardFileType> BoardFileTypes => shell.Services.BoardFileTypes;
        public IReadOnlyList<BoardFileType> OpenFileTypes => shell.Services.OpenFileTypes;
        public Task<(int PageCount, byte[] Png)> PreviewBoardAsync(string path, int page, CancellationToken token) =>
            shell.Services.PreviewInkAsync(path, page, token);
        public void ConfigureWindow(Window window)
            => new DocumentHost(shell).ConfigureWindow(window, 1240, 850, topmost: false);
        public async Task<bool> OpenBoardAsync(string path) => (await OpenBoardForAssistantAsync(path, CancellationToken.None)).Opened;

        public async Task<(bool Opened, Guid? BoardDocumentId)> OpenBoardForAssistantAsync(string path, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (BoardFileType.Pdf.Matches(path)) return (await shell.OpenPdfAsync(path), null);
            var board = shell.Services.Board;
            var current = board.Current;
            var apply = await shell.Services.PrepareInkOpenAsync(path, board, entireBoard: true);
            token.ThrowIfCancellationRequested();
            if (shell._disposed || board.Current != current) return (false, null);
            if (board.HasContent)
            {
                var result = await Views.YesOrNoWindow.AskAsync((Window)shell._board ?? shell._bar, Loc.T("dialogs.shell.library.openReplaces"));
                token.ThrowIfCancellationRequested();
                if (!result || shell._disposed || board.Current != current) return (false, null);
            }
            apply();
            Guid documentId = board.DocumentId;
            if (shell._board is null) shell.ToggleBoard();
            shell._board?.Activate();
            return (true, documentId);
        }
    }
}
