using InkCanvas.Core.Localization;
using Microsoft.UI.Windowing;

namespace InkCanvas.App.Views;

public sealed partial class BoardWindow
{
    private bool _archiveCloseApproved, _archiveClosing;

    private void OnArchiveClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_archiveCloseApproved) return;
        args.Cancel = true;
        if (_archiveClosing) return;
        DispatcherQueue.TryEnqueue(() => _ = CloseWithArchiveAsync());
    }

    public new void Close() => _ = CloseWithArchiveAsync();

    internal async Task<bool> CloseWithArchiveAsync()
    {
        if (_closed) return true;
        if (_archiveClosing) return false;
        _archiveClosing = true;
        try
        {
            await _services.BoardResume.SaveAsync();
            await SaveArchiveBeforeCloseAsync(Loc.T("settings.archive.reason.exitBoard"));
            _archiveCloseApproved = true;
            CloseNative();
            return true;
        }
        catch (Exception ex)
        {
            if (!_closed) await ShowMessageAsync(Loc.T("board.exit.archiveFailed", ex.GetBaseException().Message));
            return false;
        }
        finally { _archiveClosing = false; }
    }

    internal async Task SaveArchiveBeforeCloseAsync(string reason)
    {
        if (!_services.Settings.Archive.SaveOnExit) return;
        if (CurrentController.HasActiveInteraction) throw new InvalidOperationException(Loc.T("board.exit.activeInteraction"));
        CurrentController.EndPlayback();
        CurrentController.FinishDotAnimations();
        bool interactive = _contentRoot.IsHitTestVisible;
        _contentRoot.IsHitTestVisible = false;
        try
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                await _services.Archives.SaveAutomaticAsync(reason);
                if (!_services.Archives.HasUnsavedChanges) { _archiveCloseApproved = true; return; }
            }
            throw new InvalidOperationException(Loc.T("board.exit.stillChanging"));
        }
        finally { _contentRoot.IsHitTestVisible = interactive; }
    }
}
