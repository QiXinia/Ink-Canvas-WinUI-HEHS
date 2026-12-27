using InkCanvas.App.Views;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Localization;
using InkCanvas.Core.Settings;
using InkCanvas.Controls.Lifecycle;
using InkCanvas.Features.Ppt;
using InkCanvas.Features.Persistence;
using InkCanvas.Features.Tools;
using InkCanvas.Features.Board;
using InkCanvas.Ink;
using InkCanvas.Platform.System;
using InkCanvas.Platform.Interop;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using InkCanvas.Host.Contracts;
using InkCanvas.Extensibility;

using InkCanvas.Core.AiAssistant;
using InkCanvas.Core.Ink;
using InkCanvas.Features.AiAssistant;
using InkCanvas.Features.Classroom;
using InkCanvas.Platform.Input;
using InkCanvas.Platform.Windows;
using InkCanvas.Controls.Theming;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;


namespace InkCanvas.App.Services;

/// <summary>
/// Owns the windows and implements the shell actions the floating bar invokes. Keeps App.xaml.cs
/// down to startup wiring.
/// </summary>
public sealed partial class ShellController : IShellActions, IDisposable
{
    private readonly DispatcherQueue _dispatcher;
    private readonly DispatcherQueueTimer _pollTimer;
    private readonly PptInkFileStore _pptStore;
    private readonly PptInkSession _pptSession;
    private SpotlightWindow _spotlight;
    private MagnifierWindow _magnifier;
    private readonly NavigationGuard _pptGuard = new();
    private DispatcherQueueTimer _pptNavigationRetry;
    private Action _pendingPptNavigation;
    private readonly SlideSwitchGate _pptGate = new();
    private readonly Dictionary<PptNavigationPlacement, PptNavigationWindow> _pptNavigations = new();
    private SlideNavigatorWindow _slideNav;
    private SlideContentIndex _slideIndex;
    private PptPresentationInfo _slideIndexPresentation;
    private DateTime _lastSlideIndexRefreshUtc = DateTime.MinValue;
    private bool _pptNavCollapsed;
    private bool _manualPptNav;
    private PptSnapshot _pptShowSnapshot;
    private int _pptCaptureSession;
    private int _pptCaptureGeneration;
    private string _pptScreenshotPath;
    private int _pptScreenshotSlideIndex;
    private int _pptScreenshotSlideId;
    private readonly PresentationSourceSelector _pptSources = new();
    private readonly ComPresentationSource _pptComSource;
    private readonly WindowPresentationSource _pptWindowSource = new();
    private readonly KeyPresentationSource _pptKeySource = new();
    private BlackScreenWindow _blackScreen;
    private DateTime _lastPptRpcBusyLogUtc = DateTime.MinValue;
    private FocusRegionStore _focusRegions;

    private FloatingBarWindow _bar;
    private SelectionToolbarWindow _selectionToolbar;
    private bool _selectionToolbarOpening;
    private bool _selectionToolbarCollapsed;
    private BoardWindow _board;
    private BoardWindow _cachedBoard;
    private bool _boardSwitching;
    private SettingsWindow _settings;
    private bool _settingsOpening;
    private readonly Dictionary<nint, Window> _interactiveToolWindows = new();
    private readonly Dictionary<IntPtr, bool> _loweredDrawingSurfaces = new();
    private bool _drawingWindowOrderQueued;
    private LotteryWindow _settingsRosterSource;
    private string _requestedSettingsCategory;
    internal string RosterDirectory { get; set; } = LotteryWindow.DataDir;
    private bool _imagePicking;
    private CancellationTokenSource _imageImportCancellation;
    private CountdownWindow _countdown;
    private LotteryWindow _lottery;
    private ReplayWindow _replay;
    private readonly List<NoticeWindow> _notices = new();
    private PptPromptWindow _pptPrompt;
    private PenPaletteWindow _palette;
    private ColorEditorWindow _colorEditor;
    private readonly List<PenPaletteWindow> _detachedPalettes = new();
    private ShapePickerWindow _shapePicker;
    private bool _lastSlideShowState;
    private bool _lastAutoFoldRequested;
    private bool? _manualFoldOverride;
    private bool _exiting;
    private bool _exitPromptOpen;
    private readonly PenPaletteWindow[] _cachedPenPalettes = new PenPaletteWindow[2];
    private ShapePickerWindow _cachedShapePicker;
    private bool _disposed;
    private readonly HashSet<Window> _ownedWindows = new();
    private InkController _boundBoardController;
    private IReadOnlyList<ScreenInfo> _screens = Array.Empty<ScreenInfo>();
    private bool _displayRefreshPending;
    private bool _forceDisplayRefresh;
    private long _lastDisplayCheck;


    public ShellController(AppServices services)
    {
        Services = services;
        services.SettingsApplied += ApplyDocumentSettings;
        services.SettingsApplied += RefreshIconFonts;
        _dispatcher = DispatcherQueue.GetForCurrentThread();
        Overlay = new OverlayHost(services.OverlayInk);
        Overlay.InteractionChanged += RefreshShortcutRegistration;
        Overlay.ConfigureDisplays(services.Settings.Display);
        services.SettingsApplied += ApplyDisplaySettings;
        services.SettingsApplied += RefreshPaletteNibModes;
        Overlay.Window.DisplaySettingsChanged += QueueDisplayRefresh;
        Overlay.Window.PowerStateChanged += CancelWindowDrags;
        _screens = ScreenService.All();
        _documentAi = new DocumentAiHost(this);
        RegisterAssistantTools();
        services.StartModules(new ScreenTrackingHost(services, Overlay, () => _board is not null || DocumentActive), new DocumentHost(this), new CanvasToolsHost(this), new AssistantHost(this), new LibraryHost(this), _documentAi, new StylusInputHost(this));
        _pptStore = new PptInkFileStore(services.Settings.Automation.AutoSavedStrokesLocation);
        services.SettingsApplied += ApplyArchivePaths;
        _pptSession = new PptInkSession(services.Ppt, _pptStore)
        {
            InkManagedExternally = () => Services.Modules.HasExport<IScreenTrackingService>() && Services.Settings.Experimental.ScreenContentTracking && Services.Settings.Experimental.PowerPoint,
            CaptureCurrentInk = () => Services.OverlayInk.Document.Strokes,
            InkInteractionActive = () => Services.OverlayInk.HasActiveInteraction,
            ApplyCurrentInk = strokes =>
            {
                var controller = Services.OverlayInk;
                Overlay.Presenter.BeginSceneUpdate();
                try
                {
                    Overlay.Window.CancelInput();
                    controller.NotifyInputContextChanging();
                    controller.EndPlayback();
                    controller.FinishDotAnimations();
                    controller.ClearSelection();
                    controller.ReplacePageInk(strokes);
                    controller.History.Clear();
                    _bar?.Bar.RefreshSelection();
                }
                finally { Overlay.Presenter.EndSceneUpdate(); }
            },
            AutoSavePresentationInk = () => Services.Settings.PowerPoint.IsAutoSaveStrokesInPowerPoint,
            AutoSavePptScreenshots = () => Services.Settings.PowerPoint.IsAutoSaveScreenShotInPowerPoint,
            NotifyPreviousPage = () => Services.Settings.PowerPoint.IsNotifyPreviousPage,
            NotifyHiddenSlides = () => Services.Settings.PowerPoint.IsNotifyHiddenPage,
            NotifySlideTimings = () => Services.Settings.PowerPoint.IsNotifyAutoPlayPresentation,
            AutoSaveRoot = () => Services.Settings.Automation.AutoSavedStrokesLocation,
            UseScreenshotDateFolders = () => Services.Settings.Automation.IsSaveScreenshotsInDateFolders,
            SaveInkWithScreenshot = () => Services.Settings.Automation.IsAutoSaveStrokesAtScreenshot,
            MinimumScreenshotStrokeCount = () => Services.Settings.Automation.MinimumAutomationStrokeNumber,
        };
        _pptSession.PresentationNotice += OnPptPresentationNotice;
        _pptSession.ScreenshotRequested += OnPptScreenshotRequested;
        _pptSession.InkTransition += OnPptInkTransition;
        _pptSession.Failed += LogPptFailure;
        _pptComSource = new ComPresentationSource(
            () => _pptSession.Snapshot.IsAttached, () => _pptSession.Next(), () => _pptSession.Previous());
        _focusRegions = FocusRegionStore.Deserialize(Services.Settings.Classroom.SpotlightRegions);
        Updater = new UpdateCoordinator(services)
        {
            Confirm = ConfirmAsync,
            ConfirmRelease = ConfirmUpdateReleaseAsync,
            Notify = ShowUpdateNoticeAsync,
            ExitForInstall = () => { _installingUpdate = true; Exit(); },
            CanInstallSilently = CanInstallUpdateSilently,
            PrepareForInstall = PrepareForUpdateAsync,
            ChooseRelease = ChooseUpdateReleaseAsync,
        };

        _pollTimer = _dispatcher.CreateTimer();
        _pollTimer.Interval = TimeSpan.FromMilliseconds(900);
        _pollTimer.Tick += (_, _) => Poll();
        services.Ppt.RefreshRequested += QueuePresentationRefresh;
    }

    /// <summary>Raised whenever a chrome window is created (for the --shot self-check hook).</summary>
    public event Action<Window> WindowOpened;

    private void NotifyWindowOpened(Window w)
    {
        _ownedWindows.Add(w);
        w.Closed += (_, _) => _ownedWindows.Remove(w);
        w.Activated += (_, _) => RefreshShortcutRegistration();
        if (w.Content is FrameworkElement root)
            root.GotFocus += (_, _) => RefreshShortcutRegistration();
        if (w is SettingsWindow or CountdownWindow or LotteryWindow or InfoWindow or NoticeWindow or UpdateWindow or ColorEditorWindow)
            TrackInteractiveToolWindow(w);
        if (w is SettingsWindow or CountdownWindow or LotteryWindow or InfoWindow)
        {
            var owner = _documentWorkspace?.Window ?? (Window)_board ?? _bar;
            if (owner is not null) WindowChrome.CenterOnOwner(w, owner);
        }
        if (w is BoardWindow)
        {
            var handle = WindowChrome.GetHwnd(w);
            TrackDrawingWindowOrder(w);
            w.Closed += (_, _) =>
            {
                _loweredDrawingSurfaces.Remove(handle);
                QueueDrawingWindowOrder();
            };
        }
        WindowOpened?.Invoke(w);
    }

    private void RefreshIconFonts()
    {
        foreach (var window in OpenWindows)
        {
            IconFontStyle.Refresh(window.Content);
            if (window.Content is FrameworkElement { XamlRoot: { } root })
                foreach (var popup in Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(root))
                    IconFontStyle.Refresh(popup.Child);
        }
    }

    private void QueueDisplayRefresh()
    {
        _forceDisplayRefresh = true;
        if (_displayRefreshPending || _disposed) return;
        _displayRefreshPending = true;
        _dispatcher.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            _displayRefreshPending = false;
            if (!_disposed) RefreshDisplays(ScreenService.All(), force: true);
        });
    }

    private void CancelWindowDrags()
    {
        WindowChrome.CancelAllDragMoves();
    }

    private void RefreshDisplays() => RefreshDisplays(ScreenService.All());

    internal void RefreshDisplays(IReadOnlyList<ScreenInfo> screens, bool force = false)
    {
        _lastDisplayCheck = Environment.TickCount64;
        force |= _forceDisplayRefresh;
        if (screens.Count == 0) return;
        if (!force && _screens.SequenceEqual(screens)) return;
        try
        {
            CancelWindowDrags();
            Overlay.RefreshDisplayBounds(screens);
            _bar?.RefreshDisplayPlacement();
            _palette?.RefreshDisplayPlacement();
            foreach (var palette in _detachedPalettes) palette.RefreshDisplayPlacement();
            _shapePicker?.RefreshDisplayPlacement();
            if (_board is not null) foreach (var panel in _board.ToolPanels) panel.Fit();
            if (_sideBoard is not null) foreach (var panel in _sideBoard.ToolPanels) panel.Fit();
            _replay?.RefreshDisplayPlacement();
            foreach (var window in OpenWindows)
                if (window is SettingsWindow or CountdownWindow or LotteryWindow or InfoWindow or ReplayWindow or NoticeWindow or UpdateWindow
                    || ReferenceEquals(window, _sideBoard) || _documentWindows.Contains(window))
                    WindowChrome.KeepVisible(window);
            QueueDesktopSelection();
            Services.Modules.Invoke<IScreenTrackingService>(tracking => tracking.Refresh());
            _screens = screens.ToArray();
            _forceDisplayRefresh = false;
        }
        catch (Exception ex)
        {
            Core.Diagnostics.FileLog.WriteLogToFile($"Display layout: {ex.Message}", Core.Diagnostics.LogType.Error);
        }
    }

    /// <summary>All live chrome windows (for the --shot headless visual self-check).</summary>
    public IEnumerable<Window> OpenWindows
    {
        get
        {
            if (_bar is not null) yield return _bar;
            foreach (var navigation in _pptNavigations.Values) yield return navigation;
            if (_selectionToolbar is not null) yield return _selectionToolbar;
            if (_board is not null) yield return _board;
            if (_sideBoard is not null) yield return _sideBoard;
            if (_documentWorkspace is not null) yield return _documentWorkspace.Window;
            foreach (var window in _documentWindows) if (!ReferenceEquals(window, _documentWorkspace?.Window)) yield return window;
            if (_settings is not null) yield return _settings;
            if (_colorEditor is not null) yield return _colorEditor;
            foreach (var reminder in _resumeReminders) yield return reminder;
            if (_countdown is not null) yield return _countdown;
            if (_lottery is not null) yield return _lottery;
            if (_replay is not null) yield return _replay;
            if (_updateWindow is not null) yield return _updateWindow;
            foreach (var notice in _notices) yield return notice;
            if (_pptPrompt is not null) yield return _pptPrompt;
            if (_palette is not null) yield return _palette;
            foreach (var palette in _detachedPalettes) yield return palette;
            if (_shapePicker is not null) yield return _shapePicker;
        }
    }

    public AppServices Services { get; }

    public OverlayHost Overlay { get; }

    public UpdateCoordinator Updater { get; }

    /// <summary>Diagnostics for the floating bar's window-vs-content sizing.</summary>
    public string BarDiagnostics
    {
        get
        {
            if (_bar is null) return "no bar";
            var size = _bar.AppWindow.Size;
            var client = _bar.AppWindow.ClientSize;
            var desired = _bar.Bar.DesiredSize;
            return $"window={size.Width}x{size.Height}; client={client.Width}x{client.Height}; "
                 + $"dpi={WindowChrome.GetDpiScale(_bar):0.##}; desired={desired.Width:0.#}x{desired.Height:0.#}; "
                 + $"backdrop={(_bar.SystemBackdrop as ChromeBackdrop)?.State}; "
                 + $"primaryChildren={_bar.Bar.PrimaryChildCount}; computedRow={_bar.Bar.ComputedPrimaryWidth:0.#}";
        }
    }

    public void Start()
    {
        _bar = new FloatingBarWindow();
        _bar.AppWindow.Closing += (sender, args) =>
        {
            if (_exiting || _disposed) return;
            args.Cancel = true;
            Exit();
        };
        NotifyWindowOpened(_bar);
        _bar.Bar.Settings = Services.Settings;
        _bar.Bar.SelectionExtension = (controller, theme) =>
            Services.Modules.GetExport<ISelectionPaletteExtension>()?.CreateControls(controller, theme);
        _bar.Configure(Services.OverlayInk, this);
        _displayedExtensionCommands = ExtensionCommands.ToArray();
        Services.Plugins.Changed += OnExtensionCommandsChanged;
        Services.Modules.Changed += OnExtensionCommandsChanged;
        _ = StartPluginsAsync();
        _bar.Bar.LayoutChanged += OnBarLayoutChanged;
        _bar.Bar.SettingsEdited += () => { Services.ApplySettings(); Services.SaveSettings(); };
        _bar.Reposition(Services.Settings.Appearance.FloatingBarBottomMargin,
                        Services.Settings.Appearance.FloatingBarScale);
        WindowChrome.ApplyTheme(_bar, Services.Settings.Appearance.Theme);
        WindowChrome.ShowWithoutActivation(_bar);

        Services.OverlayInk.Invalidated += QueueDesktopSelection;
        Services.OverlayInk.Invalidated += QueueDesktopMedia;
        Services.ScreenImages.ImagesChanged += QueueDesktopMedia;
        Services.ScreenImages.PageChanged += QueueDesktopMedia;
        Services.ScreenImages.MediaPlacementChanged += OnDesktopMediaPlacement;
        Services.OverlayInk.SelectionChanged += QueueDesktopSelection;
        _bar.AppWindow.Changed += OnBarWindowChanged;

        Overlay.Show();
        // A click on the overlay raises it to the top of the topmost Z-band, above every chrome
        // window. Re-assert the chrome immediately so close buttons and title bars stay clickable.
        Overlay.Window.InputBegan += OnOverlayInputBegan;
        if (Services.Settings.Startup.IsFoldAtStartup) _bar.SetFolded(true);
        ApplyApplicationShortcuts();
        Services.SettingsApplied += ApplyApplicationShortcuts;
        StartShortcutTracking();
        _pollTimer.Start();

        Services.OverlayInk.SlideFlipRequested += next => { if (next) PptNext(); else PptPrevious(); };
        Services.OverlayInk.ToolChanged += OnControllerToolChanged;

        Core.Diagnostics.FileLog.NewLog($"Ink Canvas 启动，版本 {Updater.CurrentVersion}");

        ApplyEdgeGestureSetting();

    }

    private void OnBarLayoutChanged()
    {
        _bar?.Reposition(Services.Settings.Appearance.FloatingBarBottomMargin,
                         Services.Settings.Appearance.FloatingBarScale, recenter: false);
        QueueDesktopSelection();
    }

    private void OnBarWindowChanged(Microsoft.UI.Windowing.AppWindow sender, Microsoft.UI.Windowing.AppWindowChangedEventArgs args)
    {
        if (args.DidPositionChange || args.DidSizeChange) QueueDesktopSelection();
    }

    private void QueueDesktopSelection()
    {
        if (_disposed || _exiting) return;
        var ink = Services.OverlayInk;
        if (_selectionToolbar is not null)
        {
            if (ink.HasSelection || _selectionToolbar.IsShown) _selectionToolbar.QueueUpdate();
            return;
        }
        if (_selectionToolbarOpening || !CanOpen()) return;
        _selectionToolbarOpening = _dispatcher.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            _selectionToolbarOpening = false;
            if (_disposed || _exiting || !CanOpen()) return;
            var toolbar = new SelectionToolbarWindow(this);
            _selectionToolbar = toolbar;
            if (_selectionToolbarCollapsed) toolbar.Toolbar.ToggleCollapsed();
            toolbar.Closed += (_, _) =>
            {
                _selectionToolbarCollapsed = toolbar.Toolbar.IsCollapsed;
                if (ReferenceEquals(_selectionToolbar, toolbar)) _selectionToolbar = null;
            };
            NotifyWindowOpened(toolbar);
            toolbar.QueueUpdate();
        });

        bool CanOpen() => DesktopSelectionAvailable && ink.HasSelection && ink.Playback is null
            && !ink.IsRegionSelecting && !ink.IsRotatingSelection;
    }

    internal bool DesktopSelectionAvailable => _board is null && !DocumentActive && !_exiting && !Overlay.ClickThrough
        && Services.OverlayInk.Tool == InkTool.Select;

    internal Core.Ink.Rect DesktopToolbarBounds
    {
        get
        {
            if (_bar is null || _bar.IsFolded) return Core.Ink.Rect.Empty;
            var pos = _bar.AppWindow.Position;
            var size = _bar.AppWindow.Size;
            return new Core.Ink.Rect(pos.X, pos.Y, pos.X + size.Width, pos.Y + size.Height);
        }
    }

    private InkController ActiveController => ActiveBoardWindow is { } board
        ? board.CurrentController
        : DocumentActive ? _documentWorkspace.Controller : Services.OverlayInk;

    /// <summary>
    /// WPF GetMainWindowTheme: in board mode the aux windows follow the black/white board
    /// choice (light iff whiteboard), otherwise the application theme.
    /// </summary>
    /// <summary>Auto-revert to pen changes Tool outside bar clicks; keep the bar selection in sync.</summary>
    private void OnControllerToolChanged()
    {
        QueueShortcutRegistrationRefresh();
        if (DocumentActive && ActiveController.Tool == InkTool.Pan) OptionPopupCoordinator.DismissUnpinned();
        bool clickThrough = DocumentActive ? ActiveController.Tool == InkTool.Pan : Overlay.ClickThrough;
        if (_bar is not null && _bar.Bar.ClickThroughActive != clickThrough)
        {
            _bar.Bar.ClickThroughActive = clickThrough;
            _bar.Bar.RefreshSelection();
        }
        QueueDesktopSelection();
    }

    private void BindBoardController(InkController controller)
    {
        if (!ReferenceEquals(controller, _boundBoardController)) CloseDetachedPalettes();
        if (_boundBoardController is not null)
        {
            _boundBoardController.ToolChanged -= OnControllerToolChanged;
        }
        _boundBoardController = controller;
        if (controller is not null)
        {
            controller.ToolChanged += OnControllerToolChanged;
        }
    }

    private int EffectiveTheme => _board is not null
        ? (Services.Settings.Canvas.UsingWhiteboard ? 1 : 2)
        : Services.Settings.Appearance.Theme;

    private void ApplyEdgeGestureSetting()
        => Platform.System.EdgeGestureService.SetEdgeGesturesDisabled(
            Overlay.Window.Handle, Services.Settings.Advanced.IsEnableEdgeGestureUtil);

    private async Task<bool> ConfirmAsync(string title, string message)
    {
        var owner = DocumentActive ? _documentWorkspace.Window : (Window)_board ?? _bar;
        return await YesOrNoWindow.AskAsync(owner, message, title);
    }

    private Task NotifyAsync(string title, string message)
    {
        if (_disposed || _exiting) return Task.CompletedTask;
        _bar?.ClosePanels();
        var notice = _notices.FirstOrDefault(window => window.Title == title && window.Message == message);
        if (notice is not null) { WindowActivation.Show(notice); return notice.Completion; }
        notice = new NoticeWindow(title, message, EffectiveTheme);
        _notices.Add(notice);
        notice.Closed += (_, _) => _notices.Remove(notice);
        var owner = DocumentActive ? _documentWorkspace.Window : (Window)_board ?? _bar;
        if (owner is not null) WindowChrome.CenterOnOwner(notice, owner);
        NotifyWindowOpened(notice);
        WindowActivation.Show(notice);
        return notice.Completion;
    }

    private void OnPptPresentationNotice(PptPresentationNotice notice)
    {
        _dispatcher.TryEnqueue(async () =>
        {
            try { await ShowPptPresentationNoticeAsync(notice); }
            catch (Exception ex)
            {
                Core.Diagnostics.FileLog.WriteLogToFile($"PPT presentation prompt: {ex}", Core.Diagnostics.LogType.Error);
            }
        });
    }

    private bool AcceptsAnswer(PptPresentationNotice notice)
        => !_disposed && !_exiting && _pptSession.IsCurrentNotice(notice);

    private async Task<PptAnswer> PromptPresentationAsync(PptPresentationNotice notice, string message,
        string title = null, string accept = null, string dismiss = null, string backup = null)
    {
        if (!AcceptsAnswer(notice)) return PptAnswer.Dismiss;
        _pptPrompt?.Close();
        var window = new PptPromptWindow(notice, EffectiveTheme, title ?? Loc.T("dialogs.confirm.title"), message,
            accept ?? Loc.T("dialogs.confirm.yes"), dismiss ?? Loc.T("dialogs.confirm.no"), backup);
        _pptPrompt = window;
        window.Closed += (_, _) => { if (ReferenceEquals(_pptPrompt, window)) _pptPrompt = null; };
        var owner = (Window)_board ?? _bar;
        if (owner?.AppWindow.IsVisible == true) WindowChrome.CenterOnOwner(window, owner);
        NotifyWindowOpened(window);
        WindowActivation.Show(window);
        WindowChrome.EnsureAbove(window);
        var answer = await window.Completion;
        if (!AcceptsAnswer(notice) || answer == PptAnswer.Dismiss) return PptAnswer.Dismiss;
        // A switch may have happened between the last periodic poll and the click.
        _pptSession.Poll();
        return Services.Ppt.LastFailure is null && AcceptsAnswer(notice) ? answer : PptAnswer.Dismiss;
    }

    private async Task ShowPptPresentationNoticeAsync(PptPresentationNotice notice)
    {
        if (!AcceptsAnswer(notice)) return;
        if (notice.LegacyDirectories.Count > 0 && await OfferLegacyImportAsync(notice)) return;
        string resumeHint = notice.ResumeIndexDegraded ? Loc.T("dialogs.shell.ppt.resumeDegraded") : "";
        if (notice.PreviousSlideIndex is > 0 &&
            await PromptPresentationAsync(notice, Loc.T("dialogs.shell.ppt.resumeMessage", notice.PreviousSlideIndex, resumeHint))
                == PptAnswer.Accept)
            _pptSession.GoToSlide(notice.PreviousSlideIndex.Value);

        if (notice.OfferRestoreHiddenSlides &&
            await PromptPresentationAsync(notice, Loc.T("dialogs.shell.ppt.hiddenSlides")) == PptAnswer.Accept)
            _pptSession.RestoreHiddenSlides();

        if (notice.OfferDisableTimings &&
            await PromptPresentationAsync(notice, Loc.T("dialogs.shell.ppt.timings")) == PptAnswer.Accept)
            _pptSession.DisableSlideTimings();

        if (notice.NeedsInkRecovery && AcceptsAnswer(notice)) await ShowInkRecoveryWizardAsync(notice);
    }

    private async Task<bool> OfferLegacyImportAsync(PptPresentationNotice notice)
    {
        var presentation = notice.Details.Presentation;
        string display = presentation.FullName;
        if (Uri.TryCreate(display, UriKind.Absolute, out var uri) && !uri.IsFile)
            display = uri.GetComponents(UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.UriEscaped);
        for (int i = 0; i < notice.LegacyDirectories.Count && AcceptsAnswer(notice); i++)
        {
            string source = notice.LegacyDirectories[i];
            var answer = await PromptPresentationAsync(notice,
                Loc.T("app.inkRecovery.legacyPrompt", display, source),
                Loc.T("app.inkRecovery.legacyTitle") + $"  ({i + 1}/{notice.LegacyDirectories.Count})",
                Loc.T("dialogs.common.import"), Loc.T("dialogs.shell.inkRecovery.later"),
                i + 1 < notice.LegacyDirectories.Count ? Loc.T("app.inkRecovery.nextArchive") : null);
            if (answer == PptAnswer.Alternate) continue;
            if (answer != PptAnswer.Accept) return false;
            if (await _pptSession.TryImportLegacyPresentationAsync(notice, source))
            {
                _slideIndex = null;
                _lastSlideIndexRefreshUtc = DateTime.MinValue;
                RefreshSlideIndex(_pptSession.Snapshot);
                return true;
            }
            if (AcceptsAnswer(notice))
                await NotifyAsync(Loc.T("app.inkRecovery.importFailed"), source);
            return false;
        }
        return false;
    }

    private async Task ShowInkRecoveryWizardAsync(PptPresentationNotice notice)
    {
        string summary = notice.InkMappingSummary ?? Loc.T("dialogs.shell.inkRecovery.summary");
        string backupHint = string.IsNullOrWhiteSpace(notice.BackupDirectory)
            ? Loc.T("dialogs.shell.inkRecovery.backupHint")
            : Loc.T("dialogs.shell.inkRecovery.backupPath", notice.BackupDirectory);
        var answer = await PromptPresentationAsync(notice, Loc.T("dialogs.shell.inkRecovery.message", summary, backupHint),
            Loc.T("dialogs.shell.inkRecovery.title"), Loc.T("dialogs.shell.inkRecovery.keep"),
            Loc.T("dialogs.shell.inkRecovery.later"), Loc.T("dialogs.shell.inkRecovery.backupExport"));
        if (answer != PptAnswer.Alternate || !AcceptsAnswer(notice)) return;

        string backup = null;
        try
        {
            var presentation = notice.Details.Presentation;
            backup = await Task.Run(() => SlideInkMigrator.Backup(_pptStore.GetPresentationDirectory(presentation)));
        }
        catch (Exception ex)
        {
            Core.Diagnostics.FileLog.WriteLogToFile($"PPT archive backup: {ex.Message}", Core.Diagnostics.LogType.Error);
        }
        if (!AcceptsAnswer(notice)) return;
        if (string.IsNullOrWhiteSpace(backup))
        {
            await NotifyAsync(Loc.T("app.notice.backupFailed.title"), Loc.T("app.notice.backupFailed.message"));
            return;
        }
        if (!_pptSession.AutoSavePresentationInk() || _pptSession.InkManagedExternally() ||
            await PromptPresentationAsync(notice, Loc.T("dialogs.shell.inkRecovery.clearMessage", backup),
                Loc.T("dialogs.shell.inkRecovery.clearTitle"), Loc.T("dialogs.shell.inkRecovery.clear"),
                Loc.T("dialogs.common.cancel")) != PptAnswer.Accept)
        {
            if (AcceptsAnswer(notice))
                await NotifyAsync(Loc.T("app.notice.backupExported.title"), Loc.T("app.notice.backupExported.message", backup));
            return;
        }
        if (!AcceptsAnswer(notice)) return;
        if (!_pptSession.TryClearPresentationInk(notice, backup))
        {
            await NotifyAsync(Loc.T("app.notice.archiveFailed.title"), Loc.T("app.notice.backupExported.message", backup));
            return;
        }
        await NotifyAsync(Loc.T("app.notice.inkCleared.title"), Loc.T("app.notice.inkCleared.message", backup));
    }

    private void OnPptScreenshotRequested(PptScreenshotRequest request)
    {
        if (!_pptGate.IsCurrent(_pptCaptureSession, _pptCaptureGeneration)) return;
        // Capture screen pixels synchronously before the COM navigation mutates the slideshow.
        try
        {
            var area = ShowWindowTracker.TryGet(request.Snapshot.WindowHandle, out var measured)
                ? new ScreenRect(measured.X, measured.Y, measured.Width, measured.Height)
                : request.Snapshot.WindowHandle != IntPtr.Zero
                    ? ScreenService.FromWindow(request.Snapshot.WindowHandle).Bounds : GetScreenshotBounds();
            var (pixels, width, height) = ScreenshotService.Capture(area.X, area.Y, area.Width, area.Height);
            if (width <= 0 || height <= 0) return;
            string path = request.SuggestedPath;
            if (string.IsNullOrWhiteSpace(path))
            {
                string root = Services.Settings.Automation.AutoSavedStrokesLocation;
                path = Path.Combine(root, "Auto Saved - PPT Screenshots", DateTime.Now.ToString("yyyy-MM-dd"),
                    $"{request.Snapshot.ShowPosition}_{DateTime.Now:HH-mm-ss}.png");
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            RememberPptScreenshot(path, request.Snapshot.Slide?.Index ?? request.InkSlide?.Index ?? 0,
                request.Snapshot.Slide?.SlideId ?? request.InkSlide?.SlideId ?? 0);
            _ = ScreenshotService.SavePngAsync(path, pixels, width, height);
            SaveSlideNavigatorThumbnail(request.Snapshot.Presentation, _pptScreenshotSlideId, pixels, width, height);
            if (request.SaveInkAlongside)
            {
                string ink = Path.ChangeExtension(path, ".icink");
                InkFileStore.Save(ink, request.Strokes);
            }
        }
        catch (Exception ex)
        {
            Core.Diagnostics.FileLog.WriteLogToFile($"PPT screenshot: {ex}", Core.Diagnostics.LogType.Error);
        }
    }

    /// <summary>Periodic mode maintenance: slideshow detection, auto-fold, layering.</summary>
    private void Poll()
    {
        if (_exiting) return;
        RefreshDocumentTarget();
        MaintainAutomation();
        Overlay.TrimIdleResources();
        if (_selectionToolbar is { IsShown: false } toolbar && Environment.TickCount64 - toolbar.HiddenSince >= 15_000)
            toolbar.Close();
        if (Environment.TickCount64 - _lastDisplayCheck >= 1000) RefreshDisplays();
        RefreshPresentation();

        PollAutoFold();
        RaiseChromeAboveOverlay();
        RefreshShortcutRegistration();
    }

    private bool _presentationRefreshQueued, _refreshingPresentation;
    private void QueuePresentationRefresh()
    {
        if (_exiting || _disposed || _presentationRefreshQueued) return;
        _presentationRefreshQueued = true;
        if (!_dispatcher.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            _presentationRefreshQueued = false;
            if (_exiting || _disposed) return;
            RefreshPresentation();
            RaiseChromeAboveOverlay();
        })) _presentationRefreshQueued = false;
    }

    private void RefreshPresentation()
    {
        if (_refreshingPresentation) return;
        _refreshingPresentation = true;
        try
        {
            if (Services.Settings.PowerPoint.PowerPointSupport && _documentWorkspace is null)
            {
                _pptCaptureGeneration = _pptGate.NextGeneration();
                _pptCaptureSession = _pptGate.Session;
                var current = _pptSession.Poll();
                if (_pptPrompt is { } prompt && !_pptSession.IsCurrentNotice(prompt.Notice)) prompt.Close();

                // COM unavailable and no show visible through automation: WPS/PowerPoint may still
                // be running a full-screen viewer. Treat its window as a degraded slideshow so the
                // pager stays usable (page numbers stay 0/0, the snapshot has no slide data).
                bool windowAvailable = false;
                if (!current.IsAttached && !current.IsSlideShowRunning)
                {
                    FallbackShowWindow fallback = PresentationFallbackDetector.Detect();
                    if (fallback is not null)
                    {
                        windowAvailable = true;
                        current = new PptSnapshot
                        {
                            State = PptConnectionState.SlideShow,
                            WindowHandle = fallback.Handle,
                        };
                    }
                }
                _pptSources.Select(current.IsAttached, windowAvailable);
                bool isShow = current.IsSlideShowRunning;
                if (isShow != _lastSlideShowState)
                {
                    if (isShow) _bar?.SetPresentationMode(true, current.WindowHandle, current.IsWindowedShow);
                    _lastSlideShowState = isShow;
                    QueueAutoFoldRefresh();
                    Services.PresentationActive = isShow;
                    Services.ApplySettings();
                    _bar?.Bar.SetPptModeVisible(isShow);
                    if (isShow)
                    {
                        _pptGate.BeginSession();
                        _pptCaptureSession = _pptGate.Session;
                        _pptCaptureGeneration = _pptGate.Generation;
                    }
                    else
                    {
                        _pptSources.Reset();
                        CloseBlackScreen();
                    }
                    if (isShow)
                    {
                        // MW_PPT.cs:283-286: slideshow begin leaves board mode.
                        if (_board is not null) ToggleBoard();
                        if (Services.Settings.PowerPoint.IsShowCanvasAtNewSlideShow)
                        {
                            Overlay.Show();
                            // MW_PPT.cs:302,397-400: lastDesktopInkColor=1 -> red pen on show begin.
                            Services.OverlayInk.CurrentAttributes.Color = Core.Ink.InkColor.Red;
                            _bar?.Bar.RefreshSelection();
                        }
                    }
                    else
                    {
                        // MW_PPT.cs:505-508: slideshow end leaves board mode; canvas hide state
                        // only re-applies when a non-transparent board cover was active (exited above).
                        if (_board is not null) ToggleBoard();
                    }
                }
                _bar?.SetPresentationMode(isShow, current.WindowHandle, current.IsWindowedShow);
                if (isShow && _board is null) Overlay.Window.EnsureAbove(current.WindowHandle);
                UpdatePptNavigation(current);
            }
            else
            {
                if (_lastSlideShowState)
                {
                    _lastSlideShowState = false;
                    QueueAutoFoldRefresh();
                    Services.PresentationActive = false;
                    Services.ApplySettings();
                    _bar?.Bar.SetPptModeVisible(false);
                    _pptSources.Reset();
                    CloseBlackScreen();
                }
                _bar?.SetPresentationMode(false);
                UpdatePptNavigation(PptSnapshot.Detached);
            }

            // 原条件：放映中 + 尚无墨迹 + 允许手指手势控制放映。未验证。
            Services.OverlayInk.Palm.PptGestureEligible =
                _lastSlideShowState
                && Services.OverlayInk.Document.Count == 0
                && Services.Settings.PowerPoint.IsEnableFingerGestureSlideShowControl;

            _pollTimer.Interval = Services.Ppt.LastFailure is null ? _pptSession.RecommendedPollInterval : TimeSpan.FromMilliseconds(80);
        }
        catch (Exception ex) { LogPptFailure(new PptFailure("Poll", ex.Message, Marshal.GetHRForException(ex))); }
        finally { _refreshingPresentation = false; }
    }

    /// <summary>
    /// Keep floating tools above the annotation surface after overlay input and placement.
    /// </summary>
    private void RaiseChromeAboveOverlay()
    {
        if (_disposed || _exiting) return;
        ImageFilePicker.EnsureAbove(_board is not null ? WindowChrome.GetHwnd(_board) : Overlay.Window.Handle);
        if (_bar is not null && _board is null) WindowChrome.EnsureAbove(_bar, Overlay.Window.Handle);
        if (_selectionToolbar?.IsShown == true) WindowChrome.EnsureAbove(_selectionToolbar, Overlay.Window.Handle);
        _bar?.EnsureHandlesAbove(Overlay.Window.Handle);
        if (_board is not null && !_loweredDrawingSurfaces.ContainsKey(WindowChrome.GetHwnd(_board))) WindowChrome.EnsureAbove(_board, Overlay.Window.Handle);
        if (_countdown is not null) WindowChrome.EnsureAbove(_countdown, Overlay.Window.Handle);
        if (_lottery is not null) WindowChrome.EnsureAbove(_lottery, Overlay.Window.Handle);
        if (_replay is not null) WindowChrome.EnsureAbove(_replay, Overlay.Window.Handle);
        if (_updateWindow is not null) WindowChrome.EnsureAbove(_updateWindow, Overlay.Window.Handle);
        foreach (var notice in _notices) WindowChrome.EnsureAbove(notice, Overlay.Window.Handle);
        if (_pptPrompt is not null) WindowChrome.EnsureAbove(_pptPrompt, Overlay.Window.Handle);
        foreach (var navigation in _pptNavigations.Values)
            if (navigation.AppWindow?.IsVisible == true) WindowChrome.EnsureAbove(navigation, Overlay.Window.Handle);

        if (_palette is not null) WindowChrome.EnsureAbove(_palette, Overlay.Window.Handle);
        foreach (var palette in _detachedPalettes) WindowChrome.EnsureAbove(palette, Overlay.Window.Handle);
        if (_shapePicker is not null) WindowChrome.EnsureAbove(_shapePicker, Overlay.Window.Handle);
        if (_board is not null)
            foreach (var panel in _board.ToolPanels) WindowChrome.EnsureAbove(panel, Overlay.Window.Handle);
        foreach (var window in _documentWindows) if (!ReferenceEquals(window, _documentWorkspace?.Window) && window.AppWindow?.IsVisible == true) WindowChrome.EnsureAbove(window, Overlay.Window.Handle);
        UpdateDrawingWindowOrder();
        RefreshDesktopMedia();
    }

    private void OnOverlayInputBegan()
    {
        if (_disposed || _exiting) return;
        RaiseChromeAboveOverlay();
        _bar?.DismissPanelsOnInput();
        _palette?.DismissOnOverlayInput();
        _shapePicker?.DismissOnOverlayInput();
    }

    private const int RpcCallRejected = unchecked((int)0x80010001);
    private const int RpcServerCallRetryLater = unchecked((int)0x8001010A);
    private static readonly TimeSpan PptRpcBusyLogInterval = TimeSpan.FromSeconds(10);

    /// <summary>
    /// PowerPoint 忙（模态对话框、正在启动/退出放映）时会拒绝 RPC 调用。这类错误是预期内的
    /// 瞬时状态，降级为 Trace 并最多每 10 秒记录一次；其它 PPT 失败仍记为 Error。
    /// </summary>
    private void LogPptFailure(PptFailure failure)
    {
        if (failure is null) return;
        if (IsPptRpcBusy(failure.ErrorCode, failure.Message))
        {
            DateTime now = DateTime.UtcNow;
            if (now - _lastPptRpcBusyLogUtc < PptRpcBusyLogInterval) return;
            _lastPptRpcBusyLogUtc = now;
            Core.Diagnostics.FileLog.WriteLogToFile(
                $"PPT 忙，已忽略 RPC 拒绝呼叫：{failure.Operation}: {failure.Message} (0x{failure.ErrorCode:X8})",
                Core.Diagnostics.LogType.Trace);
            return;
        }

        Core.Diagnostics.FileLog.WriteLogToFile(
            $"PPT/{failure.Operation}: {failure.Message} (0x{failure.ErrorCode:X8})", Core.Diagnostics.LogType.Error);
    }

    private static bool IsPptRpcBusy(int errorCode, string message)
    {
        if (errorCode == RpcCallRejected || errorCode == RpcServerCallRetryLater) return true;
        if (string.IsNullOrEmpty(message)) return false;
        return message.Contains("被呼叫方拒绝接收呼叫", StringComparison.Ordinal)
            || message.Contains("Could not get dispatch ID", StringComparison.OrdinalIgnoreCase);
    }

    private void UpdatePptNavigation(PptSnapshot snapshot)
    {
        UpdatePptVideoRegions(snapshot, NativeMethods.GetForegroundWindow());
        NotifyAiSlideChange(snapshot);

        bool inShow = snapshot?.IsSlideShowRunning == true;
        _pptShowSnapshot = inShow ? snapshot : null;
        if (inShow) RefreshSlideIndex(snapshot);
        if (!inShow && !_manualPptNav)
        {
            ClosePptNavigationWindows();
            _pptNavCollapsed = false;
            return;
        }
        bool visible = _board is null && _bar?.IsFolded != true && !_pptNavCollapsed;
        var settings = Services.Settings.PowerPoint;
        foreach (var placement in Enum.GetValues<PptNavigationPlacement>())
        {
            bool side = placement is PptNavigationPlacement.SideLeft or PptNavigationPlacement.SideRight;
            bool enabled = side ? settings.IsShowSidePPTNavigationPanel : settings.IsShowBottomPPTNavigationPanel;
            if (!_pptNavigations.TryGetValue(placement, out var window) && enabled && visible)
            {
                window = CreatePptNavigation(placement);
                _pptNavigations.Add(placement, window);
            }
            window?.Update(snapshot, visible && enabled,
                inShow && (side ? settings.IsShowPPTNavigationSides : settings.IsShowPPTNavigationBottom));
        }
    }

    /// <summary>
    /// 翻页后只提示「题目来自旧页」，不自动清空或多选区；保留课堂上的题目上下文。
    /// </summary>
    private void NotifyAiSlideChange(PptSnapshot snapshot)
    {
        if (Assistant is null) return;
        Assistant.NotifySlideChanged(snapshot?.Slide?.SlideId ?? 0, snapshot?.Slide?.Index ?? 0,
            snapshot?.IsSlideShowRunning == true ? Services.Ppt.GetAnimationStep() : 0);
    }

    private PptNavigationWindow CreatePptNavigation(PptNavigationPlacement placement)
    {
        var window = new PptNavigationWindow(placement, this, Services.Settings.Appearance.Theme, _bar, CreatePptPreviewContext());
        return window;
    }

    private void ClosePptNavigationWindows()
    {
        foreach (var window in _pptNavigations.Values) window.Close();
        _pptNavigations.Clear();
        _pptPreviewSource?.Dispose();
        _pptPreviewSource = null;
    }

    private nint _autoFoldWindow;
    private uint _autoFoldProcessId;
    private string _autoFoldProcess = "";
    private bool _autoFoldRefreshQueued;
    private bool _autoFoldLegacyRuleActive;

    private void QueueAutoFoldRefresh()
    {
        if (_disposed || _exiting || _autoFoldRefreshQueued) return;
        _autoFoldRefreshQueued = true;
        if (!_dispatcher.TryEnqueue(() =>
        {
            _autoFoldRefreshQueued = false;
            ApplyAutoFold();
        })) _autoFoldRefreshQueued = false;
    }

    private void PollAutoFold()
    {
        var settings = Services.Settings.Automation;
        if (_documentWorkspace is null && (_autoFoldLegacyRuleActive || settings.IsAutoFoldInOldZyBoard
            || Core.Settings.AutomationPolicy.HasForegroundFoldRules(settings)
                && (!_foregroundHookInstalled || NeedsAutoFoldGeometry(settings))))
            ApplyAutoFold();
    }

    private bool NeedsAutoFoldGeometry(Core.Settings.AutomationSettings settings) =>
        settings.IsAutoFoldInEasiNote && !settings.IsAutoFoldInEasiNote3C && settings.IsAutoFoldInEasiNoteIgnoreDesktopAnno
        && string.Equals(_autoFoldProcess, "EasiNote", StringComparison.OrdinalIgnoreCase);

    private void ApplyAutoFold()
    {
        if (_bar is null || _disposed || _exiting || _documentWorkspace is not null) return;
        var a = Services.Settings.Automation;
        _autoFoldLegacyRuleActive = a.IsAutoFoldInOldZyBoard;
        bool fold = _lastSlideShowState && a.IsAutoFoldInPPTSlideShow;
        if (!fold && Core.Settings.AutomationPolicy.HasForegroundFoldRules(a))
        {
            nint window = NativeMethods.GetForegroundWindow();
            NativeMethods.GetWindowThreadProcessId(window, out uint pid);
            if (_autoFoldWindow != window || _autoFoldProcessId != pid)
            {
                _autoFoldWindow = window;
                _autoFoldProcessId = pid;
                _autoFoldProcess = ForegroundWindowService.GetProcessName(pid);
            }
            var (title, height) = a.IsAutoFoldInOldZyBoard || NeedsAutoFoldGeometry(a)
                ? ForegroundWindowService.Describe(window) : ("", -1);
            fold = Core.Settings.AutomationPolicy.ShouldFold(a, _autoFoldProcess, title, height, _lastSlideShowState);
        }
        if (!fold && a.IsAutoFoldInOldZyBoard)
            fold = WindowEnumerator.WindowExists("WhiteBoard - DrawingWindow") || WindowEnumerator.WindowExists("InstantAnnotationWindow");

        if (fold != _lastAutoFoldRequested)
        {
            _lastAutoFoldRequested = fold;
            _manualFoldOverride = null;
        }
        bool desiredFold = _manualFoldOverride ?? fold;

        if (desiredFold && !_bar.IsFolded)
        {
            // WPF FoldFloatingBar_Click always invokes CursorIcon_Click before hiding.
            if (!Overlay.ClickThrough) ToggleClickThrough();
            _bar.SetFolded(true);
        }
        else if (!desiredFold && _bar.IsFolded)
        {
            // WPF unfold restores only the toolbar; the overlay remains in mouse mode until
            // the user selects an ink tool.
            _bar.SetFolded(false);
        }
        if (desiredFold) Overlay.ClickThrough = true;
    }

    // ---- IShellActions ----------------------------------------------------

    public void ToggleBoard()
    {
        if (_boardSwitching) return;
        CloseDetachedPalettes();
        _imageImportCancellation?.Cancel();
        _videoImportCancellation?.Cancel();
        _selectionToolbar?.Hide();
        _replay?.Close();
        if (_board is null)
        {
            Services.BoardModeActive = true;
            Services.ConfigureController(Services.Board.Current);
            _documentWorkspace?.Window.AppWindow.Hide();
            _palette?.Close(); _shapePicker?.Close();
            bool restoring = _cachedBoard is not null;
            _board = _cachedBoard ?? new BoardWindow(Services, this, _bar);
            _cachedBoard = null;
            if (!restoring)
            {
                NotifyWindowOpened(_board);
                var boardWindow = _board;
                _board.Closed += (_, _) => OnBoardClosed(boardWindow);
                _board.Activated += (_, args) =>
                {
                    if (args.WindowActivationState != WindowActivationState.Deactivated
                        && _sideBoard?.AppWindow.IsVisible != true) SetSideBoardTarget(false);
                };
            }
            _board.CanvasInputBegan += OnBoardInputBegan;
            _board.CurrentPageChanged += OnBoardPageChanged;
            BindBoardController(_board.CurrentController);
            BindToolbar(_board.CurrentController);
            _board.RestoreFromAnnotation();
            WindowActivation.Show(_board);
            // The board is opaque and full-screen; the screen overlay would draw over it.
            Overlay.Hide();
            // WPF slides the floating bar off-edge in board mode; hide it here (handles stay).
            if (_bar is not null && !_bar.IsFolded) _bar.AppWindow.Hide();
        }
        else
        {
            _ = ReturnToAnnotationAsync(_board);
        }
    }

    private async Task ReturnToAnnotationAsync(BoardWindow board)
    {
        _boardSwitching = true;
        try
        {
            if (!await board.HideForAnnotationAsync() || !ReferenceEquals(_board, board)) return;
            _cachedBoard = board;
            OnBoardClosed(board);
        }
        finally { _boardSwitching = false; }
    }

    private void OnBoardPageChanged()
    {
        _replay?.Close();
        if (_board is null || _bar is null) return;
        BindToolbar(_board.CurrentController);
        BindBoardController(_board.CurrentController);
        CanvasToolTargetChanged?.Invoke();
        _palette?.Close();
        _palette = null;
        _shapePicker?.Close(); _shapePicker = null;
        Assistant?.NotifyBoardChanged();
    }

    private void OnBoardInputBegan()
    {
        SetSideBoardTarget(false);
        if (_board is not null) ImageFilePicker.EnsureAbove(WindowChrome.GetHwnd(_board));
        _palette?.DismissOnOverlayInput();
        _shapePicker?.DismissOnOverlayInput();
    }

    private void OnBoardClosed(BoardWindow board)
    {
        if (board.IsClosed && ReferenceEquals(_cachedBoard, board)) _cachedBoard = null;
        if (!ReferenceEquals(_board, board)) return;
        CloseSideBoard();
        _boardControlGeneration++;
        _board = null;
        Services.BoardModeActive = false;
        Services.ConfigureController(Services.OverlayInk);
        board.CurrentPageChanged -= OnBoardPageChanged;
        board.CanvasInputBegan -= OnBoardInputBegan;
        if (_disposed || _exiting) return;
        _replay?.Close();
        _palette?.Close(); _shapePicker?.Close();
        BindBoardController(null);
        BindToolbar(ActiveController);
        Services.Modules.Invoke<IScreenTrackingService>(tracking => tracking.Refresh());
        if (_documentWorkspace is not null) { WindowActivation.Show(_documentWorkspace.Window); OnDocumentPageChanged(); }
        else Overlay.Show();
        if (_bar is not null && !_bar.IsFolded)
        {
            WindowChrome.ShowWithoutActivation(_bar);
            _bar.Reposition(Services.Settings.Appearance.FloatingBarBottomMargin,
                            Services.Settings.Appearance.FloatingBarScale, recenter: false);
        }
        QueueDesktopSelection();
    }

    public void OpenSettings() => OpenSettingsPage(null);

    private void OpenSettingsPage(string category)
    {
        if (category is not null) _requestedSettingsCategory = category;
        if (_settings is not null)
        {
            ShowRequestedSettingsPage(_settings);
            ActivateSettingsWindow(_settings); return;
        }
        if (_settingsOpening || _exiting) return;
        _settingsOpening = _dispatcher.TryEnqueue(() =>
        {
            try
            {
                if (_exiting) return;
                _bar?.ClosePanels();
                _palette?.DismissIfUnpinned();
                _shapePicker?.DismissIfUnpinned();
                var initialCategory = _requestedSettingsCategory;
                var window = new SettingsWindow(Services, Updater, this, RosterDirectory, initialCategory);
                _settings = window;
                if (_requestedSettingsCategory == initialCategory)
                {
                    if (SettingsCategoryCatalog.Resolve(initialCategory) == "lottery") window.RevealRosterEditor();
                    _requestedSettingsCategory = null;
                }
                else ShowRequestedSettingsPage(window);
                NotifyWindowOpened(window);
                window.SettingsChanged += OnSettingsChanged;
                window.Closed += (_, _) =>
                {
                    window.SettingsChanged -= OnSettingsChanged;
                    _settings = null;
                    UpdateDrawingWindowOrder();
                    _settingsRosterSource?.AppWindow.Show(activateWindow: false);
                    _settingsRosterSource = null;
                };
                ActivateSettingsWindow(window);
            }
            finally { _settingsOpening = false; }
        });
    }

    private void ActivateSettingsWindow(SettingsWindow window)
    {
        _bar?.ClosePanels();
        WindowActivation.Show(window);
        UpdateDrawingWindowOrder();
    }

    private void ShowRequestedSettingsPage(SettingsWindow window)
    {
        if (_requestedSettingsCategory is null) return;
        window.SelectCategory(_requestedSettingsCategory);
        if (SettingsCategoryCatalog.Resolve(_requestedSettingsCategory) == "lottery") window.RevealRosterEditor();
        _requestedSettingsCategory = null;
    }

    private void UpdateDrawingWindowOrder()
    {
        if (_disposed || _exiting) return;
        var foreground = NativeMethods.GetForegroundWindow();
        _interactiveToolWindows.TryGetValue(foreground, out var tool);
        var main = IntPtr.Zero;
        var side = IntPtr.Zero;
        if (tool is not null && !NativeMethods.HasExStyle(foreground, NativeMethods.WS_EX_TOPMOST))
        {
            if (_board is not null)
            {
                main = WindowChrome.GetHwnd(_board);
                if (_sideBoard?.AppWindow.IsVisible == true) side = WindowChrome.GetHwnd(_sideBoard);
            }
            else if (!DocumentActive) main = Overlay.Window.Handle;
        }
        const uint flags = NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE;
        foreach (var (surface, wasTopmost) in _loweredDrawingSurfaces.ToArray())
        {
            if (surface == main || surface == side) continue;
            _loweredDrawingSurfaces.Remove(surface);
            NativeMethods.SetWindowPos(surface, wasTopmost ? NativeMethods.HWND_TOPMOST : NativeMethods.HWND_NOTOPMOST, 0, 0, 0, 0, flags);
        }
        Lower(main);
        Lower(side);
        KeepAboveDrawingSurfaces(tool);
        KeepAboveDrawingSurfaces(_assistantWindow);
        KeepAboveDrawingSurfaces(_assistantEdgeHandle);

        void Lower(IntPtr surface)
        {
            if (surface == IntPtr.Zero || !NativeMethods.IsWindowVisible(surface) || !WindowChrome.IsAbove(surface, foreground)) return;
            bool wasTopmost = NativeMethods.HasExStyle(surface, NativeMethods.WS_EX_TOPMOST);
            // Keep the drawing surface visible and place it behind the active editor without taking focus.
            if (NativeMethods.SetWindowPos(surface, foreground, 0, 0, 0, 0, flags))
                _loweredDrawingSurfaces.TryAdd(surface, wasTopmost);
        }
    }

    private void KeepAboveDrawingSurfaces(Window window)
    {
        if (window?.AppWindow.IsVisible != true) return;
        var handle = WindowChrome.GetHwnd(window);
        if (!NativeMethods.HasExStyle(handle, NativeMethods.WS_EX_TOPMOST)) return;
        if (window.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter
            { State: Microsoft.UI.Windowing.OverlappedPresenterState.Minimized }) return;
        if (_board is not null) WindowChrome.PlaceImmediatelyAbove(window, WindowChrome.GetHwnd(_board));
        if (_sideBoard is not null) WindowChrome.PlaceImmediatelyAbove(window, WindowChrome.GetHwnd(_sideBoard));
        WindowChrome.PlaceImmediatelyAbove(window, Overlay.Window.Handle);
    }

    private void TrackInteractiveToolWindow(Window window)
    {
        var handle = WindowChrome.GetHwnd(window);
        if (!_interactiveToolWindows.TryAdd(handle, window)) return;
        TrackDrawingWindowOrder(window);
        window.Closed += (_, _) =>
        {
            _interactiveToolWindows.Remove(handle);
            QueueDrawingWindowOrder();
        };
    }

    private void TrackDrawingWindowOrder(Window window)
    {
        var appWindow = window.AppWindow;
        appWindow.Changed += OnWindowChanged;
        window.Activated += (_, _) => QueueDrawingWindowOrder();
        window.Closed += (_, _) => appWindow.Changed -= OnWindowChanged;

        void OnWindowChanged(Microsoft.UI.Windowing.AppWindow sender, Microsoft.UI.Windowing.AppWindowChangedEventArgs args)
        {
            if (args.DidZOrderChange || args.DidPresenterChange || args.DidVisibilityChange) QueueDrawingWindowOrder();
        }
    }

    private void QueueDrawingWindowOrder()
    {
        if (_disposed || _exiting || _drawingWindowOrderQueued) return;
        _drawingWindowOrderQueued = _dispatcher.TryEnqueue(() =>
        {
            _drawingWindowOrderQueued = false;
            UpdateDrawingWindowOrder();
        });
    }

    private void OpenRosterSettings(LotteryWindow source)
    {
        if (!ReferenceEquals(_settingsRosterSource, source))
        {
            _settingsRosterSource?.AppWindow.Show(activateWindow: false);
            _settingsRosterSource = source;
            source.Closed += (_, _) => { if (ReferenceEquals(_settingsRosterSource, source)) _settingsRosterSource = null; };
        }
        source.AppWindow.Hide();
        OpenSettingsPage(Loc.T("settings.nav.lottery"));
    }

    private void OnSettingsChanged()
    {
        QueueAutoFoldRefresh();
        QueueDesktopSelection();
        _bar?.Reposition(Services.Settings.Appearance.FloatingBarBottomMargin,
                         Services.Settings.Appearance.FloatingBarScale);
        if (_bar is not null) WindowChrome.ApplyTheme(_bar, Services.Settings.Appearance.Theme);
        // WPF ApplyScaling: menus live inside the scaled bar/board Viewbox, so scale them live.
        double menuScale = _board is not null
            ? Services.Settings.Appearance.BlackboardScale
            : Services.Settings.Appearance.FloatingBarScale;
        _palette?.ApplyScale(menuScale);
        foreach (var palette in _detachedPalettes) palette.ApplyScale(menuScale);
        _shapePicker?.ApplyScale(menuScale);
        _board?.RefreshUiScale();
        _sideBoard?.RefreshUiScale();
        _bar?.Bar.RefreshSettingsVisuals();
        if (_lastSlideShowState) UpdatePptNavigation(_pptSession.Snapshot);
        ApplyEdgeGestureSetting();
    }

    private void ApplyDisplaySettings() => Overlay.ConfigureDisplays(Services.Settings.Display);

    private void RefreshPaletteNibModes()
    {
        _board?.RefreshToolSettings();
        _sideBoard?.RefreshToolSettings();
        _bar?.Bar.RefreshSelection();
        if (_palette is not null) { ConfigurePaletteNibMode(_palette); _palette.RefreshFromController(Services.Settings.Canvas); }
        foreach (var palette in _detachedPalettes) { ConfigurePaletteNibMode(palette); palette.RefreshFromController(Services.Settings.Canvas); }
    }

    private void ConfigurePaletteNibMode(PenPaletteWindow palette) => palette.ConfigureNibMode(
        Services.Settings.Appearance.IsEnableDisPlayNibModeToggler, Services.Settings.Startup.IsEnableNibMode,
        value => { Services.Settings.Startup.IsEnableNibMode = value; Services.ApplySettings(); Services.SaveSettings(); });

    public void OpenTimer()
    {
        if (_countdown is not null) { WindowActivation.Show(_countdown); return; }
        var window = new CountdownWindow(EffectiveTheme, Services.Settings.Classroom.CountdownMinutes);
        NotifyWindowOpened(window);
        _countdown = window;
        WindowChrome.ApplyTheme(window, Services.Settings.Appearance.Theme);
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_countdown, window)) _countdown = null;
        };
        WindowActivation.Show(window);
    }

    public void OpenLottery()
    {
        if (_lottery is not null) { WindowActivation.Show(_lottery); return; }
        _lottery = new LotteryWindow(Services.Lottery, autoClose: false, EffectiveTheme, RosterDirectory, OpenRosterSettings);
        _lottery.OptionsChanged += () =>
        {
            Services.Settings.Rand.PeopleCount = Services.Lottery.PeopleCount;
            Services.Settings.Rand.SamplingMode = Services.Lottery.SamplingMode;
            Services.Settings.Rand.CooldownHalfLifeDays = Services.Lottery.CooldownHalfLifeDays;
            Services.Settings.Rand.CooldownPenaltyStrength = Services.Lottery.CooldownPenaltyStrength;
            Services.SaveSettings();
        };
        NotifyWindowOpened(_lottery);
        WindowChrome.ApplyTheme(_lottery, EffectiveTheme);
        _lottery.Closed += (_, _) => _lottery = null;
        WindowActivation.Show(_lottery);
    }

    /// <summary>WPF 单次抽选: quick-pick lottery that auto-rolls and auto-closes after results.</summary>
    public void OpenLotteryQuick()
    {
        var quick = new LotteryWindow(Services.Lottery, autoClose: true, EffectiveTheme, RosterDirectory, OpenRosterSettings);
        NotifyWindowOpened(quick);
        WindowChrome.ApplyTheme(quick, EffectiveTheme);
        WindowActivation.Show(quick);
    }

    public void OpenSpotlight()
    {
        if (_spotlight is not null) { _spotlight.Activate(); return; }
        var window = new SpotlightWindow(AiAssistantAvailable);
        window.CaptureRequested += askAi => _ = CaptureFocusAsync(askAi);
        window.SaveRegionRequested += OnSaveFocusRegion;
        window.CycleRegionRequested += OnCycleFocusRegion;
        _spotlight = window;
        _spotlight.Closed += (_, _) => _spotlight = null;
        _spotlight.Activate();
    }

    public void OpenMagnifier()
    {
        if (_magnifier is not null) { _magnifier.Activate(); return; }
        var window = new MagnifierWindow(AiAssistantAvailable);
        window.CaptureRequested += askAi => _ = CaptureFocusAsync(askAi);
        RestoreWindowPosition(
            window.MoveTo, Services.Settings.Classroom.MagnifierX, Services.Settings.Classroom.MagnifierY);
        _magnifier = window;
        _magnifier.Closed += (_, _) =>
        {
            try
            {
                Services.Settings.Classroom.MagnifierX = window.PositionX;
                Services.Settings.Classroom.MagnifierY = window.PositionY;
                Services.SaveSettings();
            }
            catch (Exception) { }

            if (ReferenceEquals(_magnifier, window)) _magnifier = null;
        };
        _magnifier.Activate();
    }

    private static void RestoreWindowPosition(Action<int, int> move, int x, int y)
    {
        if (move is null || x == int.MinValue || y == int.MinValue) return;
        var work = ScreenService.WorkArea;
        int clampedX = Math.Clamp(x, work.X, work.X + Math.Max(0, work.Width - 120));
        int clampedY = Math.Clamp(y, work.Y, work.Y + Math.Max(0, work.Height - 80));
        move(clampedX, clampedY);
    }

    public void PasteSpotlightToBoard() => _ = CaptureFocusAsync(askAi: false);

    public void AskAiFromSpotlight() => _ = CaptureFocusAsync(askAi: true);

    private async Task CaptureFocusAsync(bool askAi)
    {
        ScreenRect rect;
        bool fromSpotlight = _spotlight is not null;

        if (_spotlight is not null)
        {
            rect = _spotlight.CurrentScreenRect;
            _spotlight.SetMaskVisible(false);
        }
        else if (_magnifier is not null)
        {
            rect = _magnifier.CurrentScreenRect;
            _magnifier.HideForCapture();
        }
        else
        {
            await NotifyAsync(Loc.T("app.notice.focusPaste.title"), Loc.T("app.notice.focusPaste.openFirst"));
            return;
        }

        if (rect.Width <= 0 || rect.Height <= 0)
        {
            RestoreFocusWindow(fromSpotlight);
            await NotifyAsync(Loc.T("app.notice.focusPaste.title"), Loc.T("app.notice.focusPaste.noRegion"));
            return;
        }

        try
        {
            await Task.Delay(90);

            if (askAi)
            {
                await StartAssistantFromRegionAsync(rect);
                return;
            }

            byte[] png = await AssistantCapture.CapturePngAsync(rect.X, rect.Y, rect.Width, rect.Height);
            if (png.Length == 0)
            {
                await NotifyAsync(Loc.T("app.notice.focusPaste.title"), Loc.T("app.notice.focusPaste.captureFailed"));
                return;
            }

            await PasteImageCardAsync(Loc.T("app.shell.focusRegion"), png, 320, 220, Loc.T("app.shell.focusCaptureMetadata"));
        }
        catch (Exception ex)
        {
            Core.Diagnostics.FileLog.WriteLogToFile(
                $"聚焦贴图失败：{ex.Message}", Core.Diagnostics.LogType.Error);
        }
        finally
        {
            RestoreFocusWindow(fromSpotlight);
        }
    }

    private void RestoreFocusWindow(bool fromSpotlight)
    {
        if (fromSpotlight) _spotlight?.SetMaskVisible(true);
        else _magnifier?.ShowAfterCapture();
    }

    private void OnSaveFocusRegion(ScreenRect rect)
    {
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            _ = NotifyAsync(Loc.T("app.notice.focusRegion.title"), Loc.T("app.notice.focusRegion.invalid"));
            return;
        }

        FocusRegionItem saved = _focusRegions.Add(new FocusRegionItem
        {
            X = rect.X,
            Y = rect.Y,
            Width = rect.Width,
            Height = rect.Height,
            SlideId = _pptSession.Snapshot?.Slide?.SlideId ?? 0,
            SlideIndex = _pptSession.Snapshot?.Slide?.Index ?? 0,
            AnimationStep = _pptSession.Snapshot?.IsSlideShowRunning == true
                ? Services.Ppt.GetAnimationStep()
                : 0,
            BoardPageIndex = _board is null ? -1 : Services.Board.CurrentIndex,
        }, Environment.TickCount64);

        if (saved is null)
        {
            _ = NotifyAsync(Loc.T("app.notice.focusRegion.title"), Loc.T("app.notice.focusRegion.limit", FocusRegionStore.MaximumRegions));
            return;
        }

        PersistFocusRegions();
        _ = NotifyAsync(Loc.T("app.notice.focusRegion.title"), Loc.T("app.notice.focusRegion.saved", saved.Name, _focusRegions.Count));
    }

    private void OnCycleFocusRegion(int delta)
    {
        if (_focusRegions.Count == 0)
        {
            _ = NotifyAsync(Loc.T("app.notice.focusRegion.title"), Loc.T("app.notice.focusRegion.none"));
            return;
        }

        ScreenRect currentRect = _spotlight?.CurrentScreenRect ?? default;
        FocusRegionItem current = currentRect.Width > 0
            ? _focusRegions.FindMatching(
                currentRect.X, currentRect.Y, currentRect.Width, currentRect.Height)
            : null;

        FocusRegionItem next = _focusRegions.Next(current, delta);
        if (next is null) return;

        _spotlight?.SetRegion(new ScreenRect(next.X, next.Y, next.Width, next.Height));
        _ = NotifyAsync(Loc.T("app.notice.focusRegion.title"), Loc.T("app.notice.focusRegion.switched", next.Name, next.Order, _focusRegions.Count));
    }

    private void PersistFocusRegions()
    {
        Services.Settings.Classroom.SpotlightRegions = _focusRegions.Serialize();
        Services.SaveSettings();
    }

    private Task StartAssistantFromRegionAsync(ScreenRect rect) => Assistant?.OpenRegionAsync(rect) ?? Task.CompletedTask;

    private async Task PasteImageCardAsync(
        string title, byte[] png, int width, int height, string metadataText)
    {
        string source = "";
        if (_pptSession.Snapshot?.Presentation is not null)
            source = Loc.T("app.shell.coursewarePage", _pptSession.Snapshot?.Slide?.Index ?? 0);
        else if (_board is not null)
            source = Loc.T("app.shell.boardPage", Services.Board.CurrentIndex + 1);

        if (!string.IsNullOrEmpty(source))
            metadataText = (metadataText ?? "") + "\n" + Loc.T("app.shell.source", source);

        var work = ScreenService.WorkArea;
        double dpi = CurrentDpi() > 0 ? CurrentDpi() : 1.0;
        double viewWidth = work.Width / dpi;
        double viewHeight = work.Height / dpi;
        double left = Math.Clamp(viewWidth / 2.0 - width / 2.0, 8, Math.Max(8, viewWidth - width - 8));
        double top = Math.Clamp(viewHeight / 2.0 - height / 2.0, 8, Math.Max(8, viewHeight - height - 8));

        string metadata = new AiPasteMetadata
        {
            Kind = AiPasteKind.Steps,
            Text = metadataText ?? "",
            Lines = (metadataText ?? "").Split('\n').Where(line => line.Trim().Length > 0).ToList(),
        }.Serialize();

        bool added = Services.Board.AddImage(new BoardImageAsset
        {
            Name = title,
            Data = png,
            ContentType = "image/png",
            Left = (float)left,
            Top = (float)top,
            Width = width,
            Height = height,
            Metadata = metadata,
        });

        if (added && _board is null) ToggleBoard();
    }

    /// <summary>WPF 保存墨迹: save the active surface (board page or overlay) as .icink.</summary>
    public void SaveStrokes() => _ = SaveStrokesAsync();

    public void InsertImage() => _ = InsertImageAsync();

    internal async Task InsertImageAsync()
    {
        if (DocumentActive)
        {
            if (_documentWorkspace is IInfiniteBoardWorkspace infiniteBoard) await infiniteBoard.InsertImageAsync();
            else await NotifyAsync(Loc.T("app.notice.pdfAnnotation.title"), Loc.T("app.notice.pdfAnnotation.noImage"));
            return;
        }
        if (_imagePicking) return;
        _imagePicking = true;
        var cancellation = new CancellationTokenSource();
        _imageImportCancellation = cancellation;
        try
        {
            if (_board is not null) { await _board.InsertImageAsync(); return; }
            var controller = Services.OverlayInk;
            bool IsCurrent() => !_exiting && !_disposed && _board is null && !DocumentActive;
            var viewport = new System.Numerics.Vector2(Overlay.Window.Width / Overlay.Window.DpiScale,
                Overlay.Window.Height / Overlay.Window.DpiScale);
            var asset = await ImageImport.PickAsync(_bar, Services.Settings.Canvas.IsCompressPicturesUploaded,
                viewport, controller.ViewTransform, cancellation.Token);
            if (asset is not null && await ImageImport.WaitForCanvasAsync(controller, IsCurrent, cancellation.Token))
            {
                viewport = new(Overlay.Window.Width / Overlay.Window.DpiScale, Overlay.Window.Height / Overlay.Window.DpiScale);
                ImageImport.PlaceInView(asset, viewport, controller.ViewTransform);
                InsertDesktopImage(asset);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!_exiting && !_disposed) await NotifyAsync(Loc.T("app.notice.insertImage.title"), Loc.T("app.notice.insertImage.failed", ex.Message)); }
        finally
        {
            _imagePicking = false;
            if (ReferenceEquals(_imageImportCancellation, cancellation)) _imageImportCancellation = null;
            cancellation.Dispose();
        }
    }

    internal void InsertDesktopImage(BoardImageAsset asset)
    {
        if (!Services.ScreenImages.AddImage(asset)) return;
        Overlay.SetInteractionMode(clickThrough: false, inkVisible: true);
        Services.OverlayInk.SelectElement(Services.ScreenImages.GetSelectionElements().Single(element => element.Id == asset.Id));
        if (_bar is not null) { _bar.Bar.ClickThroughActive = false; _bar.Bar.RefreshSelection(); }
    }

    internal void CloneDesktopSelectionToBoard()
    {
        var strokes = Core.Ink.InkStroke.CloneObjects(Services.OverlayInk.Selection);
        var images = Services.OverlayInk.SelectedElements.OfType<BoardSelectionElement>()
            .Where(element => element.Image is not null).Select(element => element.Image.Copy(preserveId: false, copyData: false)).ToList();
        if (strokes.Count == 0 && images.Count == 0) return;
        var center = Services.OverlayInk.SelectionBounds.Center;
        if (Services.Board.Current.Document.Count > 0 || Services.Board.CurrentImages.Count > 0 || Services.Board.CurrentMedia.Count > 0)
        {
            if (!Services.Board.InsertPageAfterCurrent())
            {
                _ = NotifyAsync(Loc.T("app.notice.cloneToBoard.title"), Loc.T("app.notice.cloneToBoard.pageLimit"));
                return;
            }
        }
        ToggleBoard();
        var target = Services.Board.Current;
        var delta = System.Numerics.Matrix3x2.CreateTranslation(target.ViewCenter - center);
        foreach (var stroke in strokes) stroke.Transform(delta, scaleWidth: false);
        foreach (var image in images) image.Transform = BoardElementMath.Append(image.Transform, delta);
        target.Document.AddRange(strokes);
        foreach (var image in images) Services.Board.SetImagePresent(target, image, true);
        target.History.Push(new Core.History.DelegateAction("clone to board",
            () => { target.Document.AddRange(strokes); foreach (var image in images) Services.Board.SetImagePresent(target, image, true); },
            () => { target.Document.RemoveAll(strokes); foreach (var image in images) Services.Board.SetImagePresent(target, image, false); }));
        target.Tool = InkTool.Select;
        target.SelectAll();
    }

    internal async Task ExportDesktopSelectionAsync()
    {
        var strokes = Services.OverlayInk.Selection.Select(stroke => stroke.Clone()).ToList();
        var images = Services.OverlayInk.SelectedElements.OfType<BoardSelectionElement>()
            .Where(element => element.Image is not null).Select(element => element.Image.Copy(copyData: false)).ToList();
        var bounds = Services.OverlayInk.SelectionBounds;
        if (strokes.Count == 0 && images.Count == 0 || bounds.IsEmpty) return;
        try
        {
            var picker = new Windows.Storage.Pickers.FileSavePicker { SuggestedFileName = Loc.T("app.shell.exportSelectionName", DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss")) };
            picker.FileTypeChoices.Add(Loc.T("app.shell.pngImage"), new List<string> { ".png" });
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WindowChrome.GetHwnd((Window)_selectionToolbar ?? _bar));
            var file = await picker.PickSaveFileAsync();
            if (file is null) return;
            using var controller = new InkController();
            controller.Document.AddRange(strokes);
            var imageStore = new BoardService(controller);
            foreach (var image in images) imageStore.SetImagePresent(controller, image, true);
            controller.GetSelectableElements = imageStore.GetSelectionElements;
            controller.ViewTransform = System.Numerics.Matrix3x2.CreateTranslation(-bounds.Left + 5, -bounds.Top + 5);
            using var renderer = new Ink.Rendering.InkSceneRenderer { ShowSelectionOutline = false };
            await renderer.Images.PrepareAsync(Microsoft.Graphics.Canvas.CanvasDevice.GetSharedDevice(), controller);
            using var target = new Microsoft.Graphics.Canvas.CanvasRenderTarget(Microsoft.Graphics.Canvas.CanvasDevice.GetSharedDevice(),
                Math.Clamp(MathF.Ceiling(bounds.Width + 10), 1, 8192), Math.Clamp(MathF.Ceiling(bounds.Height + 10), 1, 8192), 96);
            using (var drawing = target.CreateDrawingSession())
            {
                drawing.Clear(Microsoft.UI.Colors.Transparent);
                renderer.DrawCommitted(drawing, controller);
            }
            await target.SaveAsync(file.Path, Microsoft.Graphics.Canvas.CanvasBitmapFileFormat.Png);
        }
        catch (Exception ex)
        {
            Core.Diagnostics.FileLog.WriteLogToFile($"export selection: {ex}", Core.Diagnostics.LogType.Error);
            await NotifyAsync(Loc.T("app.notice.saveImage.title"), Loc.T("app.notice.saveImage.failed", ex.Message));
        }
    }

    private async Task SaveStrokesAsync()
    {
        if (DocumentActive) { await _documentWorkspace.SaveAsync(); return; }
        try
        {
            var target = _board is not null ? Services.Board : Services.ScreenImages;
            var owner = (Window)_board ?? _bar;
            bool entireBoard = _board is not null;
            var page = target.Current;
            string name = Core.Settings.ArchivePolicy.FileName(Services.Settings.Archive, DateTimeOffset.Now, entireBoard ? target.PageCount : 1,
                entireBoard ? Loc.T("settings.archive.reason.entireBoard") : Loc.T("settings.archive.reason.annotation"));
            string path = await Services.PickInkSavePathAsync(owner, name);
            if (path is null || _disposed || DocumentActive || owner != ((Window)_board ?? _bar) || page != target.Current) return;
            await Services.SaveInkAsync(target, path, entireBoard);
        }
        catch (Exception ex)
        {
            Core.Diagnostics.FileLog.WriteLogToFile($"save strokes: {ex}", Core.Diagnostics.LogType.Error);
            if (!_disposed) await NotifyAsync(Loc.T("app.notice.archiveFailed.title"), ex.GetBaseException().Message);
        }
    }

    /// <summary>Opens the available document browser or the archive file picker.</summary>
    public void OpenStrokes() => _ = OpenStrokesAsync();

    private async Task OpenStrokesAsync()
    {
        try
        {
            if (Services.Modules.GetExport<IBoardLibraryService>() is { } library)
            {
                library.Open();
                return;
            }
            var owner = (Window)_board ?? _bar;
            var store = _board is not null ? Services.Board : Services.ScreenImages;
            var extensions = Services.InkOpenExtensions().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            string path = await ImageFilePicker.OpenArchiveAsync(WindowChrome.GetWorkArea(owner),
                Core.Settings.ArchivePolicy.ResolveDirectory(Services.Settings.Archive.DefaultDirectory), extensions);
            if (path is null || _disposed) return;
            if (BoardFileType.Pdf.Matches(path)) { await OpenPdfAsync(path); return; }
            var page = store.Current;
            bool entireBoard = ReferenceEquals(store, Services.Board);
            var apply = await Services.PrepareInkOpenAsync(path, store, entireBoard);
            if (_disposed || owner != ((Window)_board ?? _bar) || page != store.Current) return;
            if (entireBoard ? store.HasContent : store.Current.Document.Count > 0 || store.CurrentImages.Count > 0 || store.CurrentMedia.Count > 0)
            {
                if (!await YesOrNoWindow.AskAsync(owner, Loc.T("dialogs.shell.openReplaces"))) return;
            }
            if (_disposed || owner != ((Window)_board ?? _bar) || page != store.Current) return;
            apply();
            _bar?.Bar.RefreshSelection();
        }
        catch (Exception ex)
        {
            Core.Diagnostics.FileLog.WriteLogToFile($"open strokes: {ex}", Core.Diagnostics.LogType.Error);
            if (!_disposed) await NotifyAsync(Loc.T("app.notice.fileOpenFailed.title"), ex.GetBaseException().Message);
        }
    }

    public void UseLaser()
    {
        bool mouseMode = !DocumentActive && ActiveBoardWindow is null && Overlay.ClickThrough;
        if (mouseMode) ToggleClickThrough();
        var controller = ActiveController;
        controller.Tool = !mouseMode && controller.Tool == InkTool.Laser ? InkTool.Pen : InkTool.Laser;
    }

    public void OpenReplay()
    {
        if (_replay is not null) { WindowChrome.ShowWithoutActivation(_replay); return; }
        var controller = ActiveController;
        if (!controller.BeginPlayback()) return;
        bool restoreOverlay = _board is null && !DocumentActive && !Overlay.Presenter.InkVisible;
        if (_board is null && !DocumentActive) Overlay.Presenter.InkVisible = true;
        _replay = new ReplayWindow(controller, EffectiveTheme,
            _board is not null ? Services.Settings.Appearance.BlackboardScale : Services.Settings.Appearance.FloatingBarScale,
            _documentWorkspace?.Window ?? (Window)_board ?? _bar);
        NotifyWindowOpened(_replay);
        _replay.Closed += (_, _) => { _replay = null; if (restoreOverlay) Overlay.Presenter.InkVisible = false; };
        WindowChrome.ShowWithoutActivation(_replay);
        WindowChrome.EnsureAbove(_replay);
    }

    public void OpenGuide() => OpenSettingsPage(Loc.T("settings.about.guide.title"));

    public void OpenPenPalette(bool highlighter)
    {
        ActiveController.Tool = highlighter ? InkTool.Highlighter : InkTool.Pen;
        var board = ActiveBoardWindow;
        if (board is not null)
        {
            board.ShowPenPalette(); return;
        }
        // WPF MW_FloatBarIcons.cs:721-731: clicking the same pen button toggles the palette closed.
        var detachedPalette = _detachedPalettes.FirstOrDefault(window => window.IsHighlighter == highlighter);
        if (detachedPalette is not null) { WindowChrome.EnsureAbove(detachedPalette); return; }
        if (_palette?.IsPinned == true)
        {
            if (_palette.IsHighlighter == highlighter) { WindowChrome.EnsureAbove(_palette); return; }
            _detachedPalettes.Add(_palette);
            _palette = null;
        }
        bool toggleOff = _palette?.IsHighlighter == highlighter;
        _palette?.Dismiss();
        if (toggleOff) return;

        bool reuse = !DocumentActive;
        int slot = highlighter ? 1 : 0;
        var cached = reuse ? _cachedPenPalettes[slot] : null;
        if (cached is not null && !cached.CanReuse(EffectiveTheme))
        {
            cached.Close();
            cached = null;
        }
        var palette = _palette = cached ?? CreatePenPalette(ActiveController, highlighter, reuse);
        if (reuse) _cachedPenPalettes[slot] = palette;
        if (cached is not null)
        {
            palette.HighlighterAlpha = Services.Settings.Canvas.InkAlpha;
            palette.RefreshFromController(Services.Settings.Canvas);
            palette.ApplyScale(Services.Settings.Appearance.FloatingBarScale);
            ConfigurePaletteNibMode(palette);
        }
        if (_bar is not null)
        {
            var tool = highlighter ? InkTool.Highlighter : InkTool.Pen;
            palette.PlaceAboveBar(() => _bar.GetToolAnchor(tool), WindowChrome.GetHwnd(_bar),
                () => WindowChrome.GetScreenBounds(_bar, _bar.Bar));
        }
        WindowChrome.ShowWithoutActivation(palette);
    }

    private PenPaletteWindow CreatePenPalette(InkController controller, bool highlighter, bool reuse)
    {
        var palette = new PenPaletteWindow(controller, highlighter, EffectiveTheme,
            Services.Settings.Appearance.FloatingBarScale, Services.Settings.Canvas, reuse)
        {
            AutoDismissEnabled = () => Services.Settings.Appearance.AutoDismissAnnotationToolPanels,
            HighlighterAlpha = Services.Settings.Canvas.InkAlpha,
            LightColorScheme = Services.Settings.Appearance.Theme == 1,
            InkWidthChanged = width =>
            {
                if (highlighter) Services.Settings.Canvas.HighlighterWidth = width;
                else if (controller.CurrentAttributes.TaperKind == Core.Ink.TaperKind.InkWash) Services.Settings.Canvas.InkWashWidth = width;
                else Services.Settings.Canvas.InkWidth = width;
                controller.ConfigurePenWidths((float)Services.Settings.Canvas.InkWidth,
                    (float)(Services.Settings.Canvas.HighlighterWidth ?? Services.Settings.Canvas.InkWidth));
            },
            InkStyleChanged = style =>
            {
                Services.Settings.Canvas.InkStyle = style;
                Services.ApplySettings();
                Services.SaveSettings();
            },
            PenNibChanged = nib =>
            {
                Services.Settings.Canvas.PenNib = nib;
                Services.ApplySettings();
                Services.SaveSettings();
            },
            InkAlphaChanged = alpha =>
            {
                Services.Settings.Canvas.InkAlpha = alpha;
            },
            AttributesChanged = () => { Services.RememberToolOptions(controller); _bar?.Bar.RefreshSelection(); },
            ColorPaletteChanged = () => { Services.ApplySettings(); Services.SaveSettings(); },
            EditColorAsync = EditCustomColorAsync,
        };
        NotifyWindowOpened(palette);
        ConfigurePaletteNibMode(palette);
        palette.Hidden += RemoveVisiblePalette;
        palette.Closed += (_, _) =>
        {
            RemoveVisiblePalette();
            int slot = highlighter ? 1 : 0;
            if (ReferenceEquals(_cachedPenPalettes[slot], palette)) _cachedPenPalettes[slot] = null;
        };
        return palette;

        void RemoveVisiblePalette()
        {
            if (ReferenceEquals(_palette, palette)) _palette = null;
            _detachedPalettes.Remove(palette);
        }
    }

    public async Task EditCustomColorAsync(FrameworkElement anchor, InkColor color, Action<InkColor> changed)
    {
        if (_colorEditor is not null) { WindowActivation.Show(_colorEditor); return; }
        var candidates = OpenWindows.Concat(_board?.ToolPanels.Cast<Window>() ?? Enumerable.Empty<Window>());
        var owner = candidates.FirstOrDefault(window => window.Content is FrameworkElement root && ReferenceEquals(root.XamlRoot, anchor.XamlRoot));
        if (owner is null) return;
        var window = new ColorEditorWindow(owner, WindowChrome.GetScreenBounds(owner, anchor), color, EffectiveTheme, changed);
        _colorEditor = window;
        try
        {
            NotifyWindowOpened(window);
            WindowActivation.Show(window);
            await window.Completion;
        }
        finally { if (ReferenceEquals(_colorEditor, window)) _colorEditor = null; }
    }

    private void CloseDetachedPalettes()
    {
        foreach (var palette in _detachedPalettes.ToArray()) palette.Close();
    }

    public void OpenShapePicker()
    {
        if (_shapePicker is not null)
        {
            if (!_shapePicker.AutoHide) WindowChrome.EnsureAbove(_shapePicker);
            else _shapePicker.DismissIfUnpinned();
            return;
        }
        bool boardMode = _board is not null;
        bool reuse = !boardMode && !DocumentActive;
        double scale = boardMode ? Services.Settings.Appearance.BlackboardScale : Services.Settings.Appearance.FloatingBarScale;
        var cached = reuse ? _cachedShapePicker : null;
        if (cached is not null && !cached.CanReuse(EffectiveTheme))
        {
            cached.Close();
            cached = null;
        }
        if (cached is null)
        {
            var picker = new ShapePickerWindow(ActiveController,
                () => { Services.RememberToolOptions(ActiveController); _bar?.Bar.RefreshSelection(); }, EffectiveTheme, scale, boardMode, reuse)
            {
                AutoDismissEnabled = () => boardMode || Services.Settings.Appearance.AutoDismissAnnotationToolPanels,
            };
            NotifyWindowOpened(picker);
            picker.Hidden += ClearActivePicker;
            picker.Closed += (_, _) =>
            {
                ClearActivePicker();
                if (ReferenceEquals(_cachedShapePicker, picker)) _cachedShapePicker = null;
            };
            if (reuse) _cachedShapePicker = picker;
            _shapePicker = picker;

            void ClearActivePicker()
            {
                if (ReferenceEquals(_shapePicker, picker)) _shapePicker = null;
            }
        }
        else
        {
            _shapePicker = cached;
            cached.ApplyScale(scale);
            cached.ResumeSelectionTracking();
        }
        var board = ActiveBoardWindow;
        var toolbar = board is not null && _sideBoardTarget ? _board : board;
        if (board is not null || _bar is not null)
        {
            _shapePicker.PlaceAboveBar(() => toolbar is not null ? toolbar.GetToolAnchor(InkTool.Shape) : _bar.GetToolAnchor(InkTool.Shape),
                WindowChrome.GetHwnd((Window)toolbar ?? _bar),
                () => toolbar is not null ? toolbar.GetToolbarBounds() : WindowChrome.GetScreenBounds(_bar, _bar.Bar));
        }
        WindowChrome.ShowWithoutActivation(_shapePicker);
    }

    internal ScreenRect GetScreenshotBounds()
    {
        var workspace = _documentWorkspace?.Window ?? (Window)_board;
        return workspace is not null ? ScreenService.FromWindow(WindowChrome.GetHwnd(workspace)).Bounds : ScreenService.Virtual;
    }

    public async Task ScreenshotAsync() => await CaptureScreenshotToFileAsync();

    private async Task<string> CaptureScreenshotToFileAsync()
    {
        try
        {
            var screen = GetScreenshotBounds();
            string dir = Path.Combine(Services.Settings.Automation.AutoSavedStrokesLocation, "Screenshots");
            string path = await ScreenshotService.CaptureToFileAsync(dir, screen.X, screen.Y, screen.Width, screen.Height,
                Services.Settings.Automation.IsSaveScreenshotsInDateFolders);

            if (Services.Settings.Automation.IsAutoSaveStrokesAtScreenshot)
                await Services.AutoSave.SaveSnapshotAsync(ActiveController.Document.Strokes, "screenshot");
            return path;
        }
        catch (Exception ex)
        {
            Core.Diagnostics.FileLog.WriteLogToFile($"Screenshot: {ex.Message}", Core.Diagnostics.LogType.Error);
            return null;
        }
    }

    public bool ClearCanvas() => ClearCanvas(inkOnly: false);
    public bool ClearHandwriting() => ClearCanvas(inkOnly: true);

    private bool ClearCanvas(bool inkOnly)
    {
        var controller = ActiveController;
        if (Services.Settings.Archive.ScreenCapture.SaveOnClear) _ = SaveScreenArchiveAsync(Loc.T("app.archiveReason.clearBefore"));
        var automation = Services.Settings.Automation;
        if (automation.IsAutoSaveStrokesAtClear && controller.Document.Count > automation.MinimumAutomationStrokeNumber)
        {
            _ = Services.AutoSave.SaveSnapshotAsync(controller.Document.Strokes, "clear");
            _ = ScreenshotAsync();
        }
        if (DocumentActive) _documentWorkspace.ClearCanvas(inkOnly);
        else if (inkOnly) controller.ClearHandwriting();
        else (_board is not null ? Services.Board : Services.ScreenImages).ClearCurrentPage();
        return true;
    }

    public void ToggleFold()
    {
        if (_bar is null) return;
        bool fold = !_bar.IsFolded;
        _manualFoldOverride = fold;
        if (fold)
        {
            // WPF FoldFloatingBar_Click invokes CursorIcon_Click before hiding, in desktop and PPT modes.
            if (!Overlay.ClickThrough) ToggleClickThrough();
            _bar.SetFolded(true);
        }
        else
        {
            _bar.SetFolded(false);
        }
    }

    public void ToggleClickThrough()
    {
        if (DocumentActive) { ActiveController.Tool = ActiveController.Tool == InkTool.Pan ? InkTool.Pen : InkTool.Pan; return; }
        if (_board is not null)
        {
            _ = CloseBoardToMouseModeAsync();
            return;
        }
        bool enableMouseMode = !Overlay.ClickThrough;
        if (enableMouseMode)
        {
            OptionPopupCoordinator.DismissUnpinned();
            SaveBeforeMouseMode();
            bool showInk = _lastSlideShowState
                ? !Services.Settings.PowerPoint.HideStrokesAfterLeavingAnnotation
                : !Services.Settings.Canvas.HideStrokeWhenSelecting;
            Overlay.SetInteractionMode(clickThrough: true, inkVisible: showInk);
            if (Core.Settings.AutomationPolicy.ShouldClearOnMouseMode(Services.Settings.Automation, Services.Settings.PowerPoint, _lastSlideShowState))
                Services.ScreenImages.ClearCurrentPage();
        }
        else
        {
            // CursorIcon_Click in the WPF source restores drawing without clearing strokes.
            Services.Modules.Invoke<IScreenTrackingService>(tracking => tracking.Refresh());
            Overlay.SetInteractionMode(clickThrough: false, inkVisible: true);
        }

        if (_bar is not null)
        {
            _bar.Bar.ClickThroughActive = Overlay.ClickThrough;
            _bar.Bar.RefreshSelection();
        }
        QueueDesktopSelection();
    }

    private void SaveBeforeMouseMode()
    {
        if (Services.Settings.Archive.ScreenCapture.SaveOnMouseMode) _ = SaveScreenArchiveAsync(Loc.T("app.archiveReason.mouseMode"));
        var strokes = ActiveController.Document.Strokes;
        if (strokes.Count <= Services.Settings.Automation.MinimumAutomationStrokeNumber) return;
        if (_lastSlideShowState) _pptSession.RequestScreenshot();
        else _ = ScreenshotAsync();
        _ = Services.AutoSave.SaveSnapshotAsync(strokes, _lastSlideShowState ? "ppt-mouse-mode" : "mouse-mode");
    }

    /// <summary>Launch in pass-through mode so the overlay does not capture the desktop's input.</summary>
    public void StartInClickThrough()
    {
        if (Overlay.ClickThrough) return;
        ToggleClickThrough();
    }

    public void PptNext() => NavigatePpt(next: true);

    public void PptPrevious() => NavigatePpt(next: false);

    private void NavigatePpt(bool next)
    {
        long now = Environment.TickCount64;
        if (!_pptGuard.TryEnter(now, out long retryAfter))
        {
            if (retryAfter > 0) SchedulePptNavigationRetry(next, retryAfter);
            return;
        }
        _pptNavigationRetry?.Stop();
        _pendingPptNavigation = null;
        try
        {
            // The generation guards the screenshot request raised synchronously by the session.
            int generation = _pptGate.NextGeneration();
            _pptCaptureSession = _pptGate.Session;
            _pptCaptureGeneration = generation;

            if (_board is not null) ToggleBoard();
            if (_lastSlideShowState) _ = SaveScreenArchiveAsync(Loc.T("app.archiveReason.pptPage"));
            bool moved = NavigateThroughSources(next);
            QueuePresentationRefresh();

            // The host receives its own simulated navigation back as a slide change; remember
            // that it was ours so the poll loop does not treat it as an external event.
            if (moved) _pptGuard.SuppressExternal(now);
        }
        catch (Exception ex)
        {
            Core.Diagnostics.FileLog.WriteLogToFile($"PPT navigation: {ex}", Core.Diagnostics.LogType.Error);
        }
        finally
        {
            _pptGuard.Exit(now);
        }
    }

    private void SchedulePptNavigationRetry(bool next, long delay)
    {
        if (_pptNavigationRetry is null)
        {
            _pptNavigationRetry = _dispatcher.CreateTimer();
            _pptNavigationRetry.IsRepeating = false;
            _pptNavigationRetry.Tick += (_, _) =>
            {
                var pending = _pendingPptNavigation;
                _pendingPptNavigation = null;
                pending?.Invoke();
            };
        }
        int showSession = _pptGate.Session;
        bool isShow = _lastSlideShowState;
        string presentation = _pptSession.Snapshot.Presentation?.Identity;
        _pendingPptNavigation = () =>
        {
            if (!_disposed && !_exiting && showSession == _pptGate.Session && isShow == _lastSlideShowState
                && presentation == _pptSession.Snapshot.Presentation?.Identity)
                NavigatePpt(next);
        };
        _pptNavigationRetry.Stop();
        _pptNavigationRetry.Interval = TimeSpan.FromMilliseconds(delay + 1);
        _pptNavigationRetry.Start();
    }

    /// <summary>
    /// COM → full-screen window → raw keys. Outside a slide show only COM is attempted, which
    /// preserves the previous behaviour and avoids injecting Page Down into unrelated apps.
    /// Each failure is recorded once per show via <see cref="PresentationSourceSelector"/>.
    /// </summary>
    private bool NavigateThroughSources(bool next)
    {
        PresentationSourceLevel level = _pptSources.Active;
        while (level != PresentationSourceLevel.None)
        {
            bool moved;
            switch (level)
            {
                case PresentationSourceLevel.Com:
                    moved = next ? _pptComSource.Next() : _pptComSource.Previous();
                    if (moved) return true;
                    if (!_lastSlideShowState) return false;
                    DegradePptSource(level);
                    break;
                case PresentationSourceLevel.Window:
                    if (!_pptWindowSource.IsAvailable)
                    {
                        DegradePptSource(level);
                        break;
                    }
                    moved = next ? _pptWindowSource.Next() : _pptWindowSource.Previous();
                    if (moved) return true;
                    DegradePptSource(level);
                    break;
                case PresentationSourceLevel.Keys:
                    moved = next ? _pptKeySource.Next() : _pptKeySource.Previous();
                    if (moved) return true;
                    DegradePptSource(level);
                    return false;
                default:
                    return false;
            }
            level = _pptSources.Active;
        }
        return false;
    }

    private void DegradePptSource(PresentationSourceLevel failed)
    {
        PresentationSourceLevel previous = _pptSources.Active;
        _pptSources.ReportFailure(failed);
        Core.Diagnostics.FileLog.WriteLogToFile(
            $"PPT 翻页降级：{previous} → {_pptSources.Active}（{_pptSources.LastReason}）",
            Core.Diagnostics.LogType.Info);
    }

    public void ToggleBlackScreen()
    {
        if (_blackScreen is not null)
        {
            CloseBlackScreen();
            return;
        }
        _blackScreen = new BlackScreenWindow();
        _blackScreen.Closed += (_, _) =>
        {
            _blackScreen = null;
            RefreshShortcutRegistration();
        };
        _blackScreen.Activate();
        // The window can show without owning focus, so cover that case with a global Esc that
        // only exists while the black screen is up. The window also handles Esc itself.
        RefreshShortcutRegistration();
        Core.Diagnostics.FileLog.WriteLogToFile("黑屏已开启", Core.Diagnostics.LogType.Info);
    }

    private void CloseBlackScreen()
    {
        var window = _blackScreen;
        _blackScreen = null;
        window?.Close();
        RefreshShortcutRegistration();
    }

    public void RotatePptNavigationCorner()
    {
        // Kept for shell action compatibility. All enabled corners are displayed together.
        UpdatePptNavigation(_pptShowSnapshot ?? PptSnapshot.Detached);
    }

    public void CollapsePptNavigation()
    {
        _pptNavCollapsed = !_pptNavCollapsed;
        var snapshot = _pptShowSnapshot;
        UpdatePptNavigation(snapshot ?? PptSnapshot.Detached);
    }

    public void TogglePptNavigationWindow()
    {
        if (_manualPptNav)
        {
            _manualPptNav = false;
            ClosePptNavigationWindows();
            _pptNavCollapsed = false;
            return;
        }

        _manualPptNav = true;
        _pptNavCollapsed = false;
        UpdatePptNavigation(_pptSession.Snapshot ?? PptSnapshot.Detached);
    }

    // ---- 课件页导航（批注/收藏索引） ------------------------------------

    public void ToggleSlideNavigator()
    {
        _slideNav ??= CreateSlideNavigator();
        _slideNav.Toggle();
        if (_slideNav.IsVisible) RefreshSlideIndex(_pptSession.Snapshot);
    }

    public void PptGotoSlide(int oneBasedIndex)
    {
        if (oneBasedIndex <= 0) return;
        if (_pptSession.GoToSlide(oneBasedIndex)) return;
        _ = NotifyAsync(Loc.T("app.notice.cannotNavigate.title"), Loc.T("app.notice.cannotNavigate.message"));
    }

    private SlideNavigatorWindow CreateSlideNavigator()
    {
        var window = new SlideNavigatorWindow(Services.Settings.Appearance.Theme);
        window.SlideActivated += index => PptGotoSlide(index);
        window.FavoriteToggled += OnSlideFavoriteToggled;
        window.AiReviewRequested += OnSlideAiReviewRequested;
        return window;
    }

    private void OnSlideFavoriteToggled(int slideId)
    {
        if (slideId <= 0 || !HasCurrentSlideIndex(_pptSession.Snapshot?.Presentation)) return;
        if (!_slideIndex.ToggleFavorite(slideId)) return;

        SaveSlideIndex();
        _slideNav?.Update(_slideIndex, _pptSession.Snapshot?.Slide?.SlideId ?? 0);
    }

    /// <summary>翻到有 AI 讲解的页时，从页索引取出已保存讲解并重新显示在浮窗里。</summary>
    private void OnSlideAiReviewRequested(int slideId)
    {
        if (!HasCurrentSlideIndex(_pptSession.Snapshot?.Presentation)) return;
        var entry = _slideIndex.Find(slideId);
        if (entry is not null) Assistant?.Review(slideId, entry.Index, entry.AnimationStep, entry.Text);
    }

    private bool HasCurrentSlideIndex(PptPresentationInfo presentation) => _slideIndex is not null &&
        presentation is not null && _slideIndexPresentation?.SlideCount == presentation.SlideCount &&
        PptInkSession.SamePresentation(_slideIndexPresentation, presentation);

    /// <summary>Keep the current slide current, reading a full inventory only while the legacy index is visible.</summary>
    private void RefreshSlideIndex(PptSnapshot snapshot)
    {
        if (snapshot?.IsSlideShowRunning != true || snapshot.Presentation is null) return;

        if (!HasCurrentSlideIndex(snapshot.Presentation))
        {
            _slideIndexPresentation = snapshot.Presentation;
            _lastSlideIndexRefreshUtc = DateTime.MinValue;
            _slideIndex = LoadSlideIndexSidecar(snapshot.Presentation) ?? new SlideContentIndex();
            _slideIndex.Identity = snapshot.Presentation.Identity;
            _slideIndex.Name = snapshot.Presentation.Name;
        }
        int currentSlideId = snapshot.Slide?.SlideId ?? 0;
        int animationStep = Services.Ppt.GetAnimationStep();
        if (snapshot.Slide is { } activeSlide)
        {
            var active = _slideIndex.Find(activeSlide.SlideId);
            if (active is null)
            {
                active = new SlideContentEntry { SlideId = activeSlide.SlideId, Index = activeSlide.Index, Name = activeSlide.Name };
                _slideIndex.Slides.Add(active);
            }
            active.Index = activeSlide.Index;
            active.HasInk = Services.OverlayInk.Document.Count > 0;
            active.InkStrokeCount = Services.OverlayInk.Document.Count;
            active.AnimationStep = animationStep;
        }
        if (_slideNav?.IsVisible != true) return;

        DateTime now = DateTime.UtcNow;
        if (now - _lastSlideIndexRefreshUtc < TimeSpan.FromSeconds(2)) return;
        _lastSlideIndexRefreshUtc = now;

        try
        {
            PptPresentationDetails details = Services.Ppt.GetPresentationDetails();
            if (!HasCurrentSlideIndex(details?.Presentation)) return;

            SlideContentIndex sidecar = LoadSlideIndexSidecar(details.Presentation);
            SlideContentIndex previous = sidecar ?? _slideIndex;
            _slideIndex = SlideContentIndex.Build(
                details, _pptSession.CreateIndexArchive(), previous,
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

            string directory = _pptStore.GetPresentationDirectory(details.Presentation);
            foreach (SlideContentEntry entry in _slideIndex.Slides)
            {
                if (entry.SlideId <= 0 || !string.IsNullOrEmpty(entry.ThumbnailPath)) continue;
                string thumb = Path.Combine(directory, "thumb-" + entry.SlideId + ".png");
                if (File.Exists(thumb)) entry.ThumbnailPath = thumb;
            }

            SlideContentEntry current = _slideIndex.Find(currentSlideId);
            if (current is not null && string.IsNullOrEmpty(current.Text))
            {
                string text = SafeSlideText(currentSlideId);
                if (!string.IsNullOrWhiteSpace(text)) current.Text = text;
            }

            if (current is not null) current.AnimationStep = animationStep;

            _slideNav?.Update(_slideIndex, currentSlideId);
        }
        catch (Exception ex)
        {
            Core.Diagnostics.FileLog.WriteLogToFile(
                $"课件页索引刷新失败：{ex.Message}", Core.Diagnostics.LogType.Error);
        }
    }

    private string SlideIndexPath(PptPresentationInfo presentation)
        => Path.Combine(_pptStore.GetPresentationDirectory(presentation), "SlideIndex.json");

    private SlideContentIndex LoadSlideIndexSidecar(PptPresentationInfo presentation)
    {
        try
        {
            string path = SlideIndexPath(presentation);
            return File.Exists(path) ? SlideContentIndex.Deserialize(File.ReadAllText(path)) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Save navigation metadata only for the deck from which the index was loaded.</summary>
    private void SaveSlideIndex()
    {
        PptPresentationInfo presentation = _pptSession.Snapshot?.Presentation;
        if (!HasCurrentSlideIndex(presentation)) return;

        try
        {
            string path = SlideIndexPath(presentation);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, _slideIndex.Serialize());
        }
        catch (Exception ex)
        {
            Core.Diagnostics.FileLog.WriteLogToFile(
                $"课件页索引保存失败：{ex.Message}", Core.Diagnostics.LogType.Error);
        }
    }

    /// <summary>把当页截图另存为固定缩略图（thumb-{slideId}.png），供课件页导航复用。</summary>
    private void SaveSlideNavigatorThumbnail(
        PptPresentationInfo presentation, int slideId, byte[] pixels, int width, int height)
    {
        if (presentation is null || slideId <= 0) return;

        try
        {
            string directory = _pptStore.GetPresentationDirectory(presentation);
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "thumb-" + slideId + ".png");
            if (!File.Exists(path)) _ = ScreenshotService.SavePngAsync(path, pixels, width, height);
        }
        catch (Exception ex)
        {
            Core.Diagnostics.FileLog.WriteLogToFile(
                $"课件页缩略图保存失败：{ex.Message}", Core.Diagnostics.LogType.Error);
        }
    }

    private void OnPptInkTransition(PptInkTransition transition)
    {
        if (transition is null) return;

        if (transition.Kind == PptInkTransitionKind.End)
        {
            // A→B can keep IsSlideShowRunning true and never hit the normal end-of-show branch.
            _pptGate.BeginSession();
            _pptCaptureSession = _pptGate.Session;
            _pptCaptureGeneration = _pptGate.Generation;
            _pptNavigationRetry?.Stop();
            _pendingPptNavigation = null;
            _slideIndex = null;
            _slideIndexPresentation = null;
            RememberPptScreenshot(null, 0, 0);
        }

        // A slide change invalidates any selection made on the previous slide.
        if (transition.Kind != PptInkTransitionKind.Slide) return;
        Services.OverlayInk.Selection.Clear();
        _bar?.Bar.RefreshSelection();
    }

    private void RememberPptScreenshot(string path, int slideIndex, int slideId)
    {
        _pptScreenshotPath = path;
        _pptScreenshotSlideIndex = slideIndex;
        _pptScreenshotSlideId = slideId;
    }

    public void PptExit()
    {
        _pptSession.ExitSlideShow();
        QueuePresentationRefresh();
        // MW_PPT.cs:685 HideSubPanels("cursor") after View.Exit.
        _bar?.ClosePanels();
        _palette?.Close();
        _shapePicker?.Close();
    }

    public void PptOpenNavigation()
    {
        if (!_lastSlideShowState) return;
        var window = _pptNavigations.GetValueOrDefault(PptNavigationPlacement.BottomLeft)
            ?? _pptNavigations.Values.FirstOrDefault();
        window?.SetPreviewOpen(!window.PreviewOpen);
    }

    private string SafeSlideText(int slideId)
    {
        if (slideId <= 0) return "";
        try
        {
            return Services.Ppt.GetSlideText(slideId) ?? "";
        }
        catch (Exception)
        {
            return "";
        }
    }


    private string CurrentPresentationName()
    {
        try
        {
            return _pptSession.Snapshot?.Presentation?.Name ?? "";
        }
        catch (Exception)
        {
            return "";
        }
    }


    private double CurrentDpi()
    {
        double dpi = Overlay.Window.DpiScale;
        return dpi > 0 ? dpi : 1.0;
    }


    public void Exit() => _ = ExitAsync(restart: false);
    public void Restart() => _ = ExitAsync(restart: true);

    private async Task ExitAsync(bool restart)
    {
        if (_exiting || _exitPromptOpen) return;
        _exitPromptOpen = true;
        try
        {
            if (Services.Settings.Advanced.IsSecondConfimeWhenShutdownApp && !_installingUpdate
                && !await ConfirmAsync(restart ? Loc.T("dialogs.shell.exit.restartTitle") : Loc.T("dialogs.shell.exit.exitTitle"),
                    restart ? Loc.T("dialogs.shell.exit.restartMessage") : Loc.T("dialogs.shell.exit.exitMessage"))) return;
            if (Services.Settings.Archive.ScreenCapture.SaveOnExit)
            {
                await SaveScreenArchiveAsync(restart ? Loc.T("app.archiveReason.restartScreen") : Loc.T("app.archiveReason.exitScreen"));
                await WaitForScreenArchivesAsync();
                if (Services.ScreenArchives.LastError is { } captureError && Services.ScreenArchives.IsEnabled(_lastSlideShowState)
                    && Services.OverlayInk.Document.Count > 0 && _board is null)
                { await NotifyAsync(Loc.T("app.notice.screenArchiveFailed.title"), captureError); return; }
            }
            if (_documentWorkspace is not null && !await _documentWorkspace.CloseAsync()) return;
            if (!await SaveResumeAsync(force: true))
            {
                await NotifyAsync(Loc.T("app.notice.resumeSaveFailed.title"), Loc.T("app.notice.resumeSaveFailed.message"));
                return;
            }
            if (Services.Settings.Archive.SaveOnExit)
            {
                try
                {
                    if (_board is not null) await _board.SaveArchiveBeforeCloseAsync(restart ? Loc.T("app.archiveReason.restartApp") : Loc.T("app.archiveReason.exitApp"));
                    else await Services.Archives.SaveAutomaticAsync(restart ? Loc.T("app.archiveReason.restartApp") : Loc.T("app.archiveReason.exitApp"));
                }
                catch (Exception ex)
                {
                    await NotifyAsync(Loc.T("app.notice.archiveOnExitFailed.title"), Loc.T("app.notice.archiveOnExitFailed.message", ex.GetBaseException().Message));
                    return;
                }
            }
            if (Services.Settings.Automation.IsAutoSaveStrokesAtClear)
                await Services.AutoSave.SaveSnapshotAsync(Services.OverlayInk.Document.Strokes, "exit");
            await Services.AutoSave.WaitForPendingAsync();
            await Services.Archives.WaitForPendingAsync();
            await WaitForScreenArchivesAsync();
            Services.SaveSettings();
            if (restart) { using var helper = Features.Update.UpdateService.LaunchRestart(); }
            _exiting = true;
            await FinishExitAsync();
        }
        catch (Exception ex)
        {
            Core.Diagnostics.FileLog.WriteLogToFile("退出 Ink Canvas：" + ex, Core.Diagnostics.LogType.Error);
            if (!_exiting) await NotifyAsync(restart ? Loc.T("app.notice.restartFailed.title") : Loc.T("app.notice.exitFailed.title"), ex.GetBaseException().Message);
        }
        finally { _exitPromptOpen = false; }
    }

    private async Task FinishExitAsync()
    {
        _pollTimer.Stop();
        _resumeTimer?.Stop();
        try
        {
            CloseBoardsForShutdown();
            // Closing a whiteboard queues its final ink snapshot.
            await Services.AutoSave.WaitForPendingAsync();
        }
        catch (Exception ex) { Core.Diagnostics.FileLog.WriteLogToFile("退出时保存白板笔迹失败：" + ex, Core.Diagnostics.LogType.Error); }

        // Run independently of the UI dispatcher once the final ink snapshot has finished writing.
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
            Core.Diagnostics.FileLog.WriteLogToFile("Ink Canvas 关闭超时，结束当前进程。", Core.Diagnostics.LogType.Error);
            Environment.Exit(0);
        });
        try
        {
            var stopMcp = Services.Modules.GetExport<IMcpService>()?.StopAsync() ?? Task.CompletedTask;
            await Task.WhenAll(stopMcp, Services.Plugins.StopAsync());
        }
        catch (Exception ex) { Core.Diagnostics.FileLog.WriteLogToFile("后台服务关闭失败：" + ex, Core.Diagnostics.LogType.Error); }
        finally
        {
            try { Dispose(); }
            finally { Application.Current.Exit(); }
        }
    }

    private void CloseBoardsForShutdown()
    {
        CloseSideBoard();
        _board?.CloseForShutdown();
        _cachedBoard?.CloseForShutdown();
        _cachedBoard = null;
    }

    public void Dispose()
    {
        if (_disposed) return; _disposed = true;
        Overlay.Window.InputBegan -= OnOverlayInputBegan;
        _palette?.FlushSliderChanges();
        foreach (var palette in _detachedPalettes.ToArray()) palette.FlushSliderChanges();
        _bar?.GetOpenPanel(BarPanelKind.Eraser)?.FlushSettingsChanges();
        _resumeTimer?.Stop();
        _pptNavigationRetry?.Stop();
        _pendingPptNavigation = null;
        foreach (var reminder in _resumeReminders.ToArray()) reminder.Close();
        _pptPreviewSource?.Dispose();
        CloseBoardsForShutdown();
        _documentAi?.Dispose();
        _colorEditor?.Close();
        _spotlight?.Close();
        _magnifier?.Close();
        _slideNav?.Close();
        CloseBlackScreen();
        _pptSession.InkTransition -= OnPptInkTransition;
        StopShortcutTracking();
        Overlay.InteractionChanged -= RefreshShortcutRegistration;
        StopDocumentForegroundTracking();
        _pptPrompt?.Close();
        foreach (var notice in _notices.ToArray()) notice.Close();
        _updateWindow?.Close();
        foreach (var palette in _detachedPalettes.ToArray()) palette.Close();
        _imageImportCancellation?.Cancel();
        _videoImportCancellation?.Cancel();
        Services.Plugins.Changed -= OnExtensionCommandsChanged;
        Services.Modules.Changed -= OnExtensionCommandsChanged;
        Services.SettingsApplied -= ApplyDocumentSettings;
        Services.SettingsApplied -= ApplyApplicationShortcuts;
        Services.SettingsApplied -= RefreshIconFonts;
        Services.SettingsApplied -= ApplyArchivePaths;
        Services.SettingsApplied -= ApplyDisplaySettings;
        Services.SettingsApplied -= RefreshPaletteNibModes;
        Services.Plugins.Dispose();
        Services.Modules.Dispose();
        Services.OverlayInk.Invalidated -= QueueDesktopSelection;
        Services.OverlayInk.Invalidated -= QueueDesktopMedia;
        Services.ScreenImages.ImagesChanged -= QueueDesktopMedia;
        Services.ScreenImages.PageChanged -= QueueDesktopMedia;
        Services.ScreenImages.MediaPlacementChanged -= OnDesktopMediaPlacement;
        foreach (var video in _desktopVideos.Values) video.Close();
        _desktopVideos.Clear();
        Services.OverlayInk.SelectionChanged -= QueueDesktopSelection;
        if (_bar is not null) _bar.AppWindow.Changed -= OnBarWindowChanged;
        if (_bar is not null) _bar.Bar.LayoutChanged -= OnBarLayoutChanged;
        _selectionToolbar?.Close();
        _selectionToolbar = null;
        _replay?.Close();
        _pollTimer.Stop();
        _countdown?.Dispose();
        ClosePptNavigationWindows();
        _wordTeaching.Dispose();
        _pptSession.Dispose();
        Services.Ppt.RefreshRequested -= QueuePresentationRefresh;
        Services.Ppt.Dispose();
        Updater.Dispose();
        foreach (var window in _ownedWindows.ToArray())
        {
            if (!_ownedWindows.Contains(window)) continue;
            try { window.Close(); }
            catch (Exception ex) { Core.Diagnostics.FileLog.WriteLogToFile("窗口关闭失败：" + ex, Core.Diagnostics.LogType.Error); }
        }
        Overlay.Window.DisplaySettingsChanged -= QueueDisplayRefresh;
        Overlay.Window.PowerStateChanged -= CancelWindowDrags;
        Overlay.Dispose();
        Services.Dispose();
    }
}

