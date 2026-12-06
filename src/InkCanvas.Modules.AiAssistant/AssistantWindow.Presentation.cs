using System.Runtime.InteropServices;
using InkCanvas.Controls.Animation;
using InkCanvas.Controls.Controls;
using InkCanvas.Controls.Lifecycle;
using InkCanvas.Core.Localization;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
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
    private (OverlappedPresenter Presenter, ScreenRect Bounds, bool Maximized)? _windowed;
    private Func<ScreenRect?> _placementBounds;
    public event Action<Window, bool> ConfigureEdgeHandle;
    public void SetPlacementBounds(Func<ScreenRect?> placementBounds) => _placementBounds = placementBounds;
    private nint Handle => WinRT.Interop.WindowNative.GetWindowHandle(this);
    private bool IsFullScreen => AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen;
    private ScreenRect WindowBounds => new(AppWindow.Position.X, AppWindow.Position.Y, AppWindow.Size.Width, AppWindow.Size.Height);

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
                if (!_closed && AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Restored })
                    DockPanel(true);
            });
        };
        AppWindow.Changed += (_, args) =>
        {
            if (_closed || _collapsed || !args.DidSizeChange || _sizeConstraintQueued
                || AppWindow.Presenter is not OverlappedPresenter { State: OverlappedPresenterState.Restored }) return;
            _sizeConstraintQueued = true;
            if (!DispatcherQueue.TryEnqueue(() =>
            {
                _sizeConstraintQueued = false;
                // A pending resize from windowed mode must not overwrite a later maximize or full-screen transition.
                if (_closed || _collapsed || AppWindow.Presenter is not OverlappedPresenter { State: OverlappedPresenterState.Restored }) return;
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
        if (_closed || _collapsed) return;
        if (IsFullScreen)
        {
            ExitFullScreen();
            return;
        }
        if (AppWindow.Presenter is not OverlappedPresenter presenter) return;
        bool maximized = presenter.State == OverlappedPresenterState.Maximized;
        if (maximized) presenter.Restore();
        _windowed = (presenter, WindowBounds, maximized);
        AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
        _frame.Header.Visibility = Visibility.Collapsed;
        _pinButton.Visibility = Visibility.Collapsed;
        _exitFullScreen.Visibility = Visibility.Visible;
        _root.Padding = new Thickness(16, 12, 16, 16);
        ScrollToEnd();
    }

    private void ExitFullScreen(bool restoreMaximized = true)
    {
        if (_windowed is not { } previous) return;
        _windowed = null;
        AppWindow.SetPresenter(previous.Presenter);
        _frame.Header.Visibility = Visibility.Visible;
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(_frame.Header);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        _pinButton.Visibility = Visibility.Visible;
        _exitFullScreen.Visibility = Visibility.Collapsed;
        _root.Padding = new Thickness(16, 4, 16, 16);
        previous.Presenter.IsAlwaysOnTop = _pinned;
        var bounds = previous.Bounds.FitInside(ScreenService.FromRect(previous.Bounds).Bounds);
        AppWindow.MoveAndResize(new(bounds.X, bounds.Y, bounds.Width, bounds.Height));
        if (restoreMaximized && previous.Maximized) previous.Presenter.Maximize();
        ScrollToEnd();
    }

    private void TogglePin()
    {
        _pinned = !_pinned;
        if (AppWindow.Presenter is OverlappedPresenter presenter) presenter.IsAlwaysOnTop = _pinned;
        _pinButton.Opacity = _pinned ? 1 : .55;
        AutomationProperties.SetName(_pinButton, _pinned ? Loc.T("modules.ai.presentation.unpin") : Loc.T("modules.ai.presentation.pin"));
        ToolTipService.SetToolTip(_pinButton, _pinned ? Loc.T("modules.ai.presentation.unpin") : Loc.T("modules.ai.presentation.pin"));
    }

    public void DockPanel(bool right)
    {
        if (_closed || _collapsed) return;
        if (IsFullScreen) ExitFullScreen(restoreMaximized: false);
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
        AutomationProperties.SetName(button, Loc.T("modules.ai.presentation.expand")); ToolTipService.SetToolTip(button, Loc.T("modules.ai.presentation.expand"));
        button.Click += (_, _) => ShowPanel();
        handle.Content = new Grid { RequestedTheme = _frame.RequestedTheme, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), Children = { button } };
        var presenter = (OverlappedPresenter)handle.AppWindow.Presenter;
        presenter.SetBorderAndTitleBar(false, false); presenter.IsAlwaysOnTop = _pinned; presenter.IsResizable = false;
        var screen = ScreenService.FromWindow(Handle);
        var area = PlacementArea(screen, _placementBounds?.Invoke());
        int width = Math.Min((int)(52 * screen.DpiScale), area.Width);
        int height = Math.Min((int)(80 * screen.DpiScale), area.Height);
        int x = _dockedRight ? area.X + area.Width - width : area.X;
        int y = Math.Clamp(expandedBounds.Y + expandedBounds.Height / 2 - height / 2, area.Y, area.Y + area.Height - height);
        ConfigureEdgeHandle?.Invoke(handle, _pinned);
        handle.AppWindow.MoveAndResize(new(x, y, width, height));
        AppWindow.Hide();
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
        WindowActivation.Show(this);
        foreach (var turn in _turns) turn.Refresh();
        Motion.PlayEntrance(_root, 0);
    }

    internal void SetCanvasVisible(bool visible)
    {
        var window = _collapsed ? _edgeHandle : this;
        if (window is null || _closed) return;
        if (visible) window.AppWindow.Show(activateWindow: false);
        else window.AppWindow.Hide();
    }

    private void CloseEdgeHandle()
    { var handle = _edgeHandle; _edgeHandle = null; handle?.Close(); }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);
}
