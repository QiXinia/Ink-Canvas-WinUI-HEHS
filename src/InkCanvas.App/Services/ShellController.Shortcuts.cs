using InkCanvas.App.Views;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Settings;
using InkCanvas.Ink;
using InkCanvas.Platform.Input;
using InkCanvas.Platform.Interop;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace InkCanvas.App.Services;

public sealed partial class ShellController
{
    private readonly List<nint> _shortcutHooks = new();
    private ForegroundCallback _shortcutCallback;
    private bool _shortcutRefreshQueued;
    private bool _foregroundHookInstalled;
    private ShortcutChord[] _appliedShortcuts;

    internal HotkeyService ShortcutRegistration => Overlay.Hotkeys;

    private void ApplyApplicationShortcuts()
    {
        var settings = Services.Settings.Shortcuts;
        var chords = ShortcutSettings.Commands.Select(command => settings.Get(command.Action)).ToArray();
        if (_appliedShortcuts is not null && _appliedShortcuts.AsSpan().SequenceEqual(chords)) return;
        _appliedShortcuts = chords;
        var hotkeys = ShortcutRegistration;
        hotkeys.UnregisterAll();
        Register(ShortcutAction.Undo, () => ActiveController.Undo(), EditingOverlay);
        Register(ShortcutAction.Redo, () => ActiveController.Redo(), EditingOverlay);
        Register(ShortcutAction.Clear, () => ClearCanvas(), EditingOverlay);
        Register(ShortcutAction.Eraser, () => ActiveController.Tool = InkTool.Eraser, EditingCanvas);
        Register(ShortcutAction.Select, () =>
        {
            if (ActiveBoardWindow is { } board) board.SelectOrSelectAll();
            else ActiveController.Tool = InkTool.Select;
        }, EditingCanvas);
        Register(ShortcutAction.Line, () => ActiveController.SelectShape(Core.Shapes.ShapeKind.Line), EditingCanvas);
        Register(ShortcutAction.Annotate, Annotate);
        Register(ShortcutAction.Mouse, ToggleClickThrough);
        Register(ShortcutAction.Board, ToggleBoard);
        Register(ShortcutAction.Fold, ToggleFold);
        Register(ShortcutAction.Screenshot, () => _ = ScreenshotAsync());
        Register(ShortcutAction.BlackScreen, ToggleBlackScreen);
        Register(ShortcutAction.NextSlide, PptNext, Presenting);
        Register(ShortcutAction.PreviousSlide, PptPrevious, Presenting);
        Register(ShortcutAction.ExitPresentation, PptExit, Presenting);
        Register(ShortcutAction.PresentationBlackScreen, ToggleBlackScreen, Presenting);
        hotkeys.Register(HotkeyModifiers.None, 0x1B, CloseBlackScreen, () => _blackScreen is not null);
        _bar?.Bar.RefreshShortcutTooltips();

        bool EditingOverlay() => OverlayShortcutsEnabled;
        bool EditingCanvas() => CanvasShortcutsEnabled;
        bool Presenting() => PresentationShortcutsEnabled;
        void Register(ShortcutAction command, Action action, Func<bool> enabled = null)
        {
            var chord = settings.Get(command);
            hotkeys.Register((HotkeyModifiers)chord.Modifiers, chord.Key, action, enabled);
        }
    }

    private void Annotate()
    {
        bool active = ActiveController.Tool == InkTool.Pen && (DocumentActive || _board is not null || !Overlay.ClickThrough);
        if (!DocumentActive && _board is null && Overlay.ClickThrough) ToggleClickThrough();
        ActiveController.Tool = InkTool.Pen;
        if (active) OpenPenPalette(false);
    }

    internal bool CanvasShortcutsEnabled => IsCanvasShortcutContext(NativeMethods.GetForegroundWindow());

    internal bool IsCanvasShortcutContext(nint foreground, bool allowPan = false)
    {
        if (_disposed || _exiting || _imagePicking || _settingsOpening || _exitPromptOpen || !allowPan && ActiveController.Tool == InkTool.Pan) return false;
        Window canvas = (Window)ActiveBoardWindow ?? (DocumentActive ? _documentWorkspace.Window : null);
        if (canvas is not null)
        {
            if (!canvas.AppWindow.IsVisible || canvas.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter
                { State: Microsoft.UI.Windowing.OverlappedPresenterState.Minimized }) return false;
        }
        else if (Overlay.ClickThrough || !Overlay.Window.IsVisible || !Overlay.Presenter.InkVisible || _bar?.IsFolded == true) return false;
        if (foreground == 0) return false;
        if (foreground == Overlay.Window.Handle) return canvas is null;
        var chrome = OpenWindows.Concat(ActiveBoardWindow?.ToolPanels ?? Enumerable.Empty<Window>())
            .FirstOrDefault(window => WindowChrome.GetHwnd(window) == foreground);
        if (chrome is not null)
            return (ReferenceEquals(chrome, canvas) || chrome is FloatingBarWindow or SelectionToolbarWindow or PenPaletteWindow or ShapePickerWindow or ToolOptionsWindow)
                && !KeyboardShortcutScope.HasTextInputFocus(chrome.Content as FrameworkElement);
        NativeMethods.GetWindowThreadProcessId(foreground, out uint process);
        return canvas is null && process != Environment.ProcessId;
    }

    // WinUI workspaces route editing keys locally. Desktop annotation keeps its no-activation input.
    internal bool OverlayShortcutsEnabled => IsOverlayShortcutContext(NativeMethods.GetForegroundWindow());
    internal bool IsOverlayShortcutContext(nint foreground) => _board is null && !DocumentActive && IsCanvasShortcutContext(foreground);
    private bool PresentationShortcutsEnabled => !_disposed && !_exiting && _lastSlideShowState && _board is null && !DocumentActive
        && (OverlayShortcutsEnabled || _pptSession.Snapshot.WindowHandle != 0 && NativeMethods.GetForegroundWindow() == _pptSession.Snapshot.WindowHandle);

    private void RefreshShortcutRegistration()
    {
        if (!_disposed) Overlay.Hotkeys.Refresh();
    }

    private void StartShortcutTracking()
    {
        _shortcutCallback = (_, eventId, _, _, _, _, _) =>
        {
            QueueShortcutRegistrationRefresh();
            if (eventId == 3) QueueAutoFoldRefresh();
        };
        foreach (uint eventId in new uint[] { 3, 0x8005 }) // foreground and keyboard focus
        {
            var hook = SetWinEventHook(eventId, eventId, 0, _shortcutCallback, 0, 0, 0);
            if (hook != 0) _shortcutHooks.Add(hook);
            if (eventId == 3) _foregroundHookInstalled = hook != 0;
        }
        RefreshShortcutRegistration();
        QueueAutoFoldRefresh();
    }

    private void QueueShortcutRegistrationRefresh()
    {
        if (_disposed || _shortcutRefreshQueued) return;
        _shortcutRefreshQueued = true;
        if (!_dispatcher.TryEnqueue(DispatcherQueuePriority.High, () =>
        {
            _shortcutRefreshQueued = false;
            RefreshShortcutRegistration();
        })) _shortcutRefreshQueued = false;
    }

    private void StopShortcutTracking()
    {
        foreach (var hook in _shortcutHooks) UnhookWinEvent(hook);
        _shortcutHooks.Clear(); _shortcutCallback = null;
    }
}
