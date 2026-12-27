using System.Runtime.InteropServices;
using InkCanvas.Controls.Animation;
using InkCanvas.Controls.Controls;
using InkCanvas.Controls.Lifecycle;
using InkCanvas.Core.Localization;
using Microsoft.UI.Windowing;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using InkCanvas.Platform.System;

namespace InkCanvas.Modules.AiAssistant;

public sealed partial class AssistantWindow
{
    private Button _pinButton;
    private Button _exitFullScreen;
    private WindowFrame _frame;
    private Window _edgeHandle;
    private bool _collapsed, _pinned = true, _dockedRight = true, _positioned;
    private bool _sizeConstraintQueued;
    private Window _fullScreenWindow;
    private bool _enteringFullScreen;
    private Func<ScreenRect?> _placementBounds;
    public event Action<Window, bool> ConfigureEdgeHandle;
    public event Action<Window> ConfigureFullScreenWindow;
    public void SetPlacementBounds(Func<ScreenRect?> placementBounds) => _placementBounds = placementBounds;
    private Window PresentationWindow => _fullScreenWindow ?? this;
    private nint Handle => WinRT.Interop.WindowNative.GetWindowHandle(PresentationWindow);
    private bool IsFullScreen => _fullScreenWindow is not null;
    private ScreenRect WindowBounds
    {
        get
        {
            var appWindow = PresentationWindow.AppWindow;
            return new(appWindow.Position.X, appWindow.Position.Y, appWindow.Size.Width, appWindow.Size.Height);
        }
    }

    public void UseNativeFrame()
    {
        _frame = WindowFrame.Attach(this, _root).UseMica();
        _frame.Header.IconSource = null;
        Activated += (_, args) =>
        {
            if (_positioned || args.WindowActivationState == WindowActivationState.Deactivated) return;
            _positioned = true;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (!_closed && !IsFullScreen && AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Restored })
                    DockPanel(true);
            });
        };
        AppWindow.Changed += (_, args) =>
        {
            if (_closed || _collapsed || IsFullScreen ||
                AppWindow.Presenter is not OverlappedPresenter { State: OverlappedPresenterState.Restored }) return;
            if (!args.DidSizeChange || _sizeConstraintQueued) return;
            _sizeConstraintQueued = true;
            if (!DispatcherQueue.TryEnqueue(() =>
            {
                _sizeConstraintQueued = false;
                // A pending resize from windowed mode must not overwrite a later maximize or full-screen transition.
                if (_closed || _collapsed || IsFullScreen || AppWindow.Presenter is not OverlappedPresenter { State: OverlappedPresenterState.Restored }) return;
                var screen = ScreenService.FromWindow(Handle);
                double dpi = Math.Max(1, GetDpiForWindow(Handle) / 96d);
                var size = AppWindow.Size;
                int width = Math.Max(size.Width, Math.Min(screen.WorkArea.Width, (int)(360 * dpi)));
                int height = Math.Max(size.Height, Math.Min(screen.WorkArea.Height, (int)(480 * dpi)));
                if (width != size.Width || height != size.Height) AppWindow.Resize(new(width, height));
            })) _sizeConstraintQueued = false;
        };
    }

    private void ToggleFullScreen()
    {
        if (_closed || _collapsed || _enteringFullScreen) return;
        if (IsFullScreen) { ExitFullScreen(); return; }

        _enteringFullScreen = true;
        // Let the title-bar menu finish closing before moving the XAML tree.
        if (!DispatcherQueue.TryEnqueue(() =>
        {
            _enteringFullScreen = false;
            if (!_closed && !_collapsed && !IsFullScreen) EnterFullScreen();
        })) _enteringFullScreen = false;
    }

    private void EnterFullScreen()
    {
        var bounds = ScreenService.FromWindow(Handle).Bounds;
        var window = new Window { Title = Title };
        try
        {
            // Updating a live window's presenter after attaching a custom
            // WinUI title bar can corrupt the native frame heap. Initialize a
            // full-screen presenter on a fresh window before attaching XAML.
            window.AppWindow.Move(new(bounds.X, bounds.Y));
            window.AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
            window.SystemBackdrop = new MicaBackdrop();
            window.AppWindow.Closing += OnFullScreenClosing;
            var focus = _root.XamlRoot is { } root ? FocusManager.GetFocusedElement(root) as Control : null;
            _fullScreenWindow = window;
            _root.RequestedTheme = _frame.RequestedTheme;
            _frame.Children.Remove(_root);
            window.Content = _root;
            ConfigureFullScreenWindow?.Invoke(window);
            _pinButton.Visibility = Visibility.Collapsed;
            _exitFullScreen.Visibility = Visibility.Visible;
            _root.Padding = new Thickness(16, 12, 16, 16);
            WindowActivation.Show(window);
            AppWindow.Hide();
            RestoreFocus(focus, window);
        }
        catch (Exception ex)
        {
            if (ReferenceEquals(_fullScreenWindow, window)) ExitFullScreen();
            else window.Close();
            Core.Diagnostics.FileLog.WriteLogToFile(ex.ToString(), Core.Diagnostics.LogType.Error);
            ReportError(ex.GetBaseException().Message);
        }
    }

    private void ExitFullScreen()
    {
        if (_fullScreenWindow is not { } window) return;
        var focus = _root.XamlRoot is { } root ? FocusManager.GetFocusedElement(root) as Control : null;
        CloseFullScreen();
        if (_closed) return;
        _frame.Children.Add(_root);
        _root.ClearValue(FrameworkElement.RequestedThemeProperty);
        _pinButton.Visibility = Visibility.Visible;
        _exitFullScreen.Visibility = Visibility.Collapsed;
        _root.Padding = new Thickness(16, 4, 16, 16);
        WindowActivation.Show(this);
        RestoreFocus(focus, this);
    }

    private void CloseFullScreen()
    {
        if (_fullScreenWindow is not { } window) return;
        _fullScreenWindow = null;
        window.AppWindow.Closing -= OnFullScreenClosing;
        window.Content = null;
        window.Close();
    }

    private void OnFullScreenClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        args.Cancel = true;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!_closed && _fullScreenWindow?.AppWindow == sender) ExitFullScreen();
        });
    }

    private void RestoreFocus(Control focus, Window window)
    {
        if (focus is null) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!_closed && ReferenceEquals(window, PresentationWindow) &&
                ReferenceEquals(focus.XamlRoot, _root.XamlRoot) && focus.Visibility == Visibility.Visible)
                focus.Focus(FocusState.Programmatic);
        });
    }

    private void TogglePin()
    {
        _pinned = !_pinned;
        if (AppWindow.Presenter is OverlappedPresenter presenter) presenter.IsAlwaysOnTop = _pinned;
        _pinButton.Opacity = _pinned ? 1 : .55;
        AutomationProperties.SetName(_pinButton, _pinned ? Loc.T("modules.ai.presentation.unpin") : Loc.T("modules.ai.presentation.pin"));
        SetToolTip(_pinButton, _pinned ? Loc.T("modules.ai.presentation.unpin") : Loc.T("modules.ai.presentation.pin"));
    }

    public void DockPanel(bool right)
    {
        if (_closed || _collapsed) return;
        if (IsFullScreen) ExitFullScreen();
        if (AppWindow.Presenter is not OverlappedPresenter presenter) return;
        if (presenter.State != OverlappedPresenterState.Restored) presenter.Restore();
        _dockedRight = right;
        var canvas = _placementBounds?.Invoke();
        var screen = canvas is { Width: > 0, Height: > 0 } owner ? ScreenService.FromRect(owner) : ScreenService.FromWindow(Handle);
        var area = PlacementArea(screen, canvas);
        int margin = Math.Min((int)(12 * screen.DpiScale), Math.Min(area.Width, area.Height) / 20);
        int width = Math.Min(Math.Max(1, area.Width - margin * 2), (int)(380 * screen.DpiScale));
        int height = Math.Max(1, area.Height - margin * 2);
        AppWindow.MoveAndResize(new(right ? area.X + area.Width - width - margin : area.X + margin,
            area.Y + margin, width, height));
    }

    public void CollapseToEdge()
    {
        if (_collapsed || _closed) return;
        var expandedBounds = WindowBounds;
        _collapsed = true;
        var handle = new Window { Title = Loc.T("modules.ai.presentation.expand"), SystemBackdrop = new DesktopAcrylicBackdrop() };
        _edgeHandle = handle;
        var button = new TouchIconButton { Width = 44, Height = 64, Content = AiGlyph.CreateFramed(24, 24),
            CornerRadius = new CornerRadius(12), Padding = new Thickness(0), BorderThickness = new Thickness(0) };
        AutomationProperties.SetName(button, Loc.T("modules.ai.presentation.expand")); SetToolTip(button, Loc.T("modules.ai.presentation.expand"));
        button.Click += (_, _) => ShowPanel();
        handle.Content = new Grid { RequestedTheme = _frame.RequestedTheme, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), Children = { button } };
        var screen = ScreenService.FromWindow(Handle);
        var area = PlacementArea(screen, _placementBounds?.Invoke());
        int width = Math.Min((int)(52 * screen.DpiScale), area.Width);
        int height = Math.Min((int)(80 * screen.DpiScale), area.Height);
        int x = _dockedRight ? area.X + area.Width - width : area.X;
        int y = Math.Clamp(expandedBounds.Y + expandedBounds.Height / 2 - height / 2, area.Y, area.Y + area.Height - height);
        ConfigureEdgeHandle?.Invoke(handle, _pinned);
        // Current hosts configure the edge HWND. Older hosts use the module
        // fallback, which sets the frame on an unattached presenter first.
        if (handle.AppWindow.Presenter is OverlappedPresenter { HasTitleBar: true })
        {
            var presenter = OverlappedPresenter.Create();
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsResizable = false;
            presenter.IsAlwaysOnTop = _pinned;
            handle.AppWindow.SetPresenter(presenter);
            WindowActivation.Show(handle);
        }
        handle.AppWindow.MoveAndResize(new(x, y, width, height));
        PresentationWindow.AppWindow.Hide();
    }

    private static ScreenRect PlacementArea(ScreenInfo screen, ScreenRect? canvas)
    {
        var work = screen.WorkArea;
        if (canvas is not { Width: > 0, Height: > 0 } bounds) return work;
        var monitor = screen.Bounds;
        if (bounds.X <= monitor.X && bounds.Y <= monitor.Y && bounds.X + bounds.Width >= monitor.X + monitor.Width
            && bounds.Y + bounds.Height >= monitor.Y + monitor.Height) return monitor;
        int left = Math.Max(work.X, bounds.X), top = Math.Max(work.Y, bounds.Y);
        int right = Math.Min(work.X + work.Width, bounds.X + bounds.Width);
        int bottom = Math.Min(work.Y + work.Height, bounds.Y + bounds.Height);
        return right > left && bottom > top ? new(left, top, right - left, bottom - top) : work;
    }

    public void ShowPanel()
    {
        if (_closed) return;
        if (_collapsed)
        {
            _collapsed = false; CloseEdgeHandle();
        }
        WindowActivation.Show(PresentationWindow);
        foreach (var turn in _turns) turn.Refresh();
        Motion.PlayEntrance(_root, 0);
    }

    internal void SetCanvasVisible(bool visible)
    {
        var window = _collapsed ? _edgeHandle : PresentationWindow;
        if (window is null || _closed) return;
        if (visible) window.AppWindow.Show(activateWindow: false);
        else window.AppWindow.Hide();
    }

    private void CloseEdgeHandle()
    { var handle = _edgeHandle; _edgeHandle = null; handle?.Close(); }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);
}
