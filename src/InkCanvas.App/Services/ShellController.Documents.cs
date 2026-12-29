using InkCanvas.Core.Localization;
using InkCanvas.Host.Contracts;
using InkCanvas.Ink;
using InkCanvas.Controls.Lifecycle;
using InkCanvas.Platform.Interop;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using System.Runtime.InteropServices;

namespace InkCanvas.App.Services;

public sealed partial class ShellController
{
    private IDocumentWorkspace _documentWorkspace;
    private readonly List<Window> _documentWindows = new();
    private bool _documentFocused;
    private bool DocumentActive => _documentWorkspace is not null && _documentFocused && _board is null;
    private nint _documentForegroundHook;
    private ForegroundCallback _documentForegroundCallback;
    internal IDocumentWorkspaceHost WorkspaceHost => new DocumentHost(this);
    private void ApplyDocumentSettings() => _documentWorkspace?.ApplySettings();
    private void BindToolbar(InkController controller)
    {
        if (_bar is null) return;
        _bar.Bar.GestureSettingsOverride = DocumentActive ? _documentWorkspace.Gestures : null;
        _bar.Bar.SupportsViewRotation = !DocumentActive || _documentWorkspace.SupportsViewRotation;
        _bar.Bar.Controller = controller;
        var tools = DocumentActive ? _documentWorkspace as IDocumentToolbar : null;
        _bar.Bar.SetDocumentOptions(tools is null ? null : _documentWorkspace.Window.Title, tools is null ? null : tools.CreateToolbarOptions);
        _bar.Bar.RefreshSettingsVisuals();
        CanvasToolTargetChanged?.Invoke();
        QueueDesktopMedia();
    }

    public async Task<bool> OpenPdfAsync(string path = null)
    {
        var service = Services.Modules.GetExport<IPdfWorkspaceService>();
        if (service is null)
        {
            await NotifyAsync(Loc.T("app.notice.pdfModuleMissing.title"), Loc.T("app.notice.pdfModuleMissing.message"));
            return false;
        }
        try
        {
            if (Services.Modules.GetExport<IPdfFileService>() is { } pdf) return await pdf.OpenAsync(path);
            if (_board is not null && !await _board.CloseWithArchiveAsync()) return false;
            await service.OpenAsync(path);
            return _documentWorkspace is not null && _documentWorkspace is not IInfiniteBoardWorkspace;
        }
        catch (Exception ex)
        {
            if (!_disposed) await NotifyAsync(Loc.T("app.notice.openPdfFailed.title"), ex.GetBaseException().Message);
            return false;
        }
    }

    private void AttachDocument(IDocumentWorkspace workspace)
    {
        if (_documentWorkspace is not null) throw new InvalidOperationException("请先关闭当前文稿。");
        _imageImportCancellation?.Cancel();
        _videoImportCancellation?.Cancel();
        if (_board is not null) _board.Close();
        _replay?.Close(); _palette?.Close(); _shapePicker?.Close(); _bar?.ClosePanels();
        _selectionToolbar?.Hide();
        _documentWorkspace = workspace;
        _documentFocused = true;
        _lastSlideShowState = false;
        _bar?.Bar.SetPptModeVisible(false);
        _bar?.SetPresentationMode(false);
        ClosePptNavigationWindows();
        workspace.ControllerChanged += OnDocumentPageChanged;
        workspace.InputBegan += OnDocumentInputBegan;
        workspace.Window.Activated += OnDocumentActivated;
        _documentForegroundCallback = (_, _, _, _, _, _, _) => _dispatcher.TryEnqueue(RefreshDocumentTarget);
        _documentForegroundHook = SetWinEventHook(3, 3, 0, _documentForegroundCallback, 0, 0, 0);
        OnDocumentPageChanged();
        Overlay.Hide();
        if (_bar is not null && !_bar.IsFolded) WindowChrome.ShowWithoutActivation(_bar);
        Services.Modules.Invoke<IScreenTrackingService>(tracking => tracking.Refresh());
    }
    private void OnDocumentActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState != WindowActivationState.Deactivated)
        {
            SetDocumentTarget(true);
            if (DocumentActive)
            {
                RaiseChromeAboveOverlay();
                WindowChrome.EnsureAbove(_bar);
            }
        }
        else _dispatcher.TryEnqueue(RefreshDocumentTarget);
    }

    private void OnDocumentInputBegan()
    {
        SetDocumentTarget(true);
        OnBoardInputBegan();
    }

    private void RefreshDocumentTarget()
        => RefreshDocumentTarget(NativeMethods.GetForegroundWindow());

    internal void RefreshDocumentTarget(nint foreground)
    {
        if (_disposed || _exiting || _documentWorkspace is null || _board is not null) return;
        if (!_documentWorkspace.Window.AppWindow.IsVisible
            || _documentWorkspace.Window.AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized })
        { SetDocumentTarget(false); return; }
        if (foreground == 0) return;
        if (foreground == WindowChrome.GetHwnd(_documentWorkspace.Window)) { SetDocumentTarget(true); return; }
        NativeMethods.GetWindowThreadProcessId(foreground, out uint process);
        // Tool palettes and the nonactivating toolbar keep the current drawing target.
        if (process != Environment.ProcessId) SetDocumentTarget(false);
    }

    private void SetDocumentTarget(bool focused)
    {
        if (_documentWorkspace is null || _documentFocused == focused) return;
        _documentFocused = focused;
        if (_board is not null) return;
        _replay?.Close(); _palette?.Close(); _shapePicker?.Close(); _bar?.ClosePanels();
        _selectionToolbar?.Hide();
        BindBoardController(DocumentActive ? _documentWorkspace.Controller : null);
        BindToolbar(ActiveController);
        if (DocumentActive) Overlay.Hide();
        else Overlay.Show();
        OnControllerToolChanged();
        Services.Modules.Invoke<IScreenTrackingService>(tracking => tracking.Refresh());
    }

    private void StopDocumentForegroundTracking()
    {
        if (_documentForegroundHook != 0) UnhookWinEvent(_documentForegroundHook);
        _documentForegroundHook = 0;
        _documentForegroundCallback = null;
    }

    private delegate void ForegroundCallback(nint hook, uint eventId, nint window, int objectId, int childId, uint thread, uint time);
    [DllImport("user32.dll")] private static extern nint SetWinEventHook(uint eventMin, uint eventMax, nint module,
        ForegroundCallback callback, uint processId, uint threadId, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint hook);

    private void OnDocumentPageChanged()
    {
        if (!DocumentActive) return;
        _replay?.Close(); _palette?.Close(); _shapePicker?.Close();
        BindBoardController(_documentWorkspace.Controller);
        BindToolbar(_documentWorkspace.Controller);
        OnControllerToolChanged();
    }

    private void DetachDocument(IDocumentWorkspace workspace)
    {
        if (!ReferenceEquals(_documentWorkspace, workspace)) return;
        workspace.ControllerChanged -= OnDocumentPageChanged;
        workspace.InputBegan -= OnDocumentInputBegan;
        workspace.Window.Activated -= OnDocumentActivated;
        StopDocumentForegroundTracking();
        _documentWorkspace = null;
        QueueAutoFoldRefresh();
        _documentFocused = false;
        if (_disposed) return;
        _replay?.Close(); _palette?.Close(); _shapePicker?.Close();
        BindBoardController(_board?.CurrentController);
        BindToolbar(ActiveController);
        OnControllerToolChanged();
        if (_board is null && !_exiting) Overlay.Show();
        Services.Modules.Invoke<IScreenTrackingService>(tracking => tracking.Refresh());
    }

    private sealed class DocumentHost(ShellController shell) : IDocumentWorkspaceHost
    {
        public IAiDocumentBridge DocumentAi => shell._documentAi;
        public void ShowDocumentNotice(string title, string message)
        {
            shell._dispatcher.TryEnqueue(async () =>
            {
                try { await shell.NotifyAsync(title, message); }
                catch (Exception ex)
                {
                    Core.Diagnostics.FileLog.WriteLogToFile($"Document notice: {ex}", Core.Diagnostics.LogType.Error);
                }
            });
        }

        public Window Owner => shell.DocumentActive ? shell._documentWorkspace.Window : (Window)shell._board ?? shell._bar;
        public bool IsBoardOpen => shell._board is not null;
        public Core.Settings.AppSettings Settings => shell.Services.Settings;
        public string DataDirectory => shell.Services.Store.Directory;
        public void SavePreferences() => shell.Services.SaveSettings();
        public void OfferResume(string title, string description, Func<Task> resume, Func<Task> dismiss) => shell.OfferResume(title, description, resume, dismiss);
        public Core.Ink.Rect ToolbarScreenBounds => shell.DesktopToolbarBounds;
        public Features.Board.BoardService Board => shell.Services.Board;
        public void ConfigureWindow(Window window, int width = 1120, int height = 820) => ConfigureWindow(window, width, height, topmost: true);

        public void ConfigureWindow(Window window, int width, int height, bool topmost)
        {
            shell._documentWindows.Add(window);
            window.Closed += (_, _) => shell._documentWindows.Remove(window);
            WindowChrome.MakeStandard(window, width, height, topmost: topmost);
            WindowChrome.ApplyTheme(window, Settings.Appearance.Theme);
            if (Owner is not null) WindowChrome.CenterOnOwner(window, Owner);
            shell.NotifyWindowOpened(window);
            shell.TrackInteractiveToolWindow(window);
        }
        public void ConfigureController(InkController controller) => shell.Services.ConfigureController(controller);
        public Task<bool> CloseActiveDocumentAsync() => shell._documentWorkspace?.CloseAsync() ?? Task.FromResult(true);
        public Task<bool> CloseActiveBoardAsync() => shell._board?.CloseWithArchiveAsync() ?? Task.FromResult(true);
        public Task<Features.Board.BoardImageAsset> PickImageAsync(Window owner, System.Numerics.Vector2 viewport,
            System.Numerics.Matrix3x2 view, CancellationToken token) => ImageImport.PickAsync(owner,
                Settings.Canvas.IsCompressPicturesUploaded, viewport, view, token);
        public void Attach(IDocumentWorkspace workspace) => shell.AttachDocument(workspace);
        public void Detach(IDocumentWorkspace workspace) => shell.DetachDocument(workspace);
        public void ShowBoard()
        {
            if (shell._board is null) shell.ToggleBoard();
            else WindowActivation.Show(shell._board);
        }
    }
}
