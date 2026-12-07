using System.Numerics;
using InkCanvas.Controls.Controls;
using InkCanvas.Controls.Lifecycle;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Localization;
using InkCanvas.Core.Settings;
using InkCanvas.Features.Board;
using InkCanvas.Host.Contracts;
using InkCanvas.Ink;
using InkCanvas.Controls.Theming;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Storage.Pickers;
using Windows.System;
using WinRT.Interop;

namespace InkCanvas.Modules.InfiniteBoard;

internal sealed partial class InfiniteBoardWindow : Window, IInfiniteBoardWorkspace
{
    private const string Extension = ".icboard";
    private const float MinZoom = .0001f;
    private const float MaxZoom = 8;
    private readonly IDocumentWorkspaceHost _host;
    private readonly InfiniteBoardPreferences _preferences;
    private readonly Grid _root = new();
    private readonly InkSurface _surface = new() { CacheZoomLevels = true, UseSmallerInkTiles = true };
    private readonly PrecisionTouchpad _touchpad;
    private readonly TextBlock _zoom = new() { VerticalAlignment = VerticalAlignment.Center, MinWidth = 54, TextAlignment = TextAlignment.Center };
    private readonly InfoBar _notice = new() { IsClosable = true, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(16) };
    private readonly CancellationTokenSource _lifetime = new();

    private BoardService _board;
    private InkTool _drawingTool = InkTool.Pen;
    private string _path;
    private long _revision, _savedRevision;
    private bool _busy, _switching, _closed, _allowClose;

    public InfiniteBoardWindow(IDocumentWorkspaceHost host)
    {
        _host = host;
        _preferences = new(host.DataDirectory);
        ApplyInputPreferences();
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _root.Children.Add(CreateCommands());
        Grid.SetRow(_navigation, 1);
        _root.Children.Add(_navigation);
        var viewport = new Grid { Children = { _surface, CreateViewControls(), _notice } };
        ConfigureNavigation(viewport);
        AutomationProperties.SetName(_surface, Loc.T("modules.infinite.module.name"));
        _surface.InputBegan += () => InputBegan?.Invoke();
        _surface.DrawBackground += DrawPaper;
        _surface.PointerWheelChanged += Wheel;
        _surface.ContextRequested += ShowCanvasMenu;
        AddShortcut(VirtualKey.S, VirtualKeyModifiers.Control, async () => await SaveAsync());
        AddShortcut(VirtualKey.S, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, async () => await SaveAsync(true));
        AddShortcut(VirtualKey.O, VirtualKeyModifiers.Control, async () => await SwitchAsync(open: true));
        AddShortcut(VirtualKey.N, VirtualKeyModifiers.Control, async () => await SwitchAsync(open: false));
        AddCanvasShortcuts();
        Content = _root;
        LocalizedTypography.ApplyToWindow(this);
        Bind(NewBoard(), null);
        SetMinimap(_preferences.Options.ShowMinimap);
        if (_preferences.Options.Pens.FirstOrDefault(pen => pen.Id == _preferences.Options.StartupPen) is { } startup)
            UsePen(startup.Highlighter, startup.Brush, startup.Id);
        _touchpad = new PrecisionTouchpad(this, _surface, () => CanEdit ? Controller : null, MinZoom, MaxZoom);
        AppWindow.Closing += (sender, args) =>
        {
            if (_allowClose) return;
            args.Cancel = true;
            _ = CloseAsync();
        };
        Closed += (_, _) => Release();
        _ = new WindowIdleResources(this, _surface.SuspendRendering, _surface.ResumeRendering);
    }

    public Window Window => this;
    public InkController Controller => _board.Current;
    public GestureSettings Gestures { get; } = new() { IsEnableMultiTouchMode = false };
    public bool SupportsViewRotation => true;
    public bool CanEdit => !_busy && !_switching && !_editing && !_closed;
    private bool CanChangeCanvas => CanEdit && !Controller.HasActiveInteraction;
    public event Action ControllerChanged;
    public event Action InputBegan;

    public void ApplySettings()
    {
        _host.ConfigureController(Controller);
        UpdateHostBrushes();
        Controller.PanZoomEnabled = true;
        UpdateGestures();
        Controller.ConfigureViewScaleLimits(MinZoom, MaxZoom);
        ((FrameworkElement)Content).RequestedTheme = _host.Settings.Appearance.Theme switch { 1 => ElementTheme.Light, 2 => ElementTheme.Dark, _ => ElementTheme.Default };
        UpdatePaper();
    }

    private BoardService NewBoard(bool opening = false)
    {
        var paper = opening ? new CanvasPaper() : _preferences.Options.NewCanvasPaper;
        var board = new BoardService();
        board.SetBackground(paper.Background);
        board.GridSpacing = paper.Spacing;
        if (paper.Colors is not null) WritePaperColors(board, paper.Colors);
        return board;
    }

    private void Bind(BoardService board, string path)
    {
        var old = _board;
        if (old is not null) Unsubscribe(old);
        _board = board;
        _path = path;
        _revision = _savedRevision = 0;
        _drawingTool = InkTool.Pen;
        LoadPaper(board);
        ApplySettings();
        Controller.Document.Changed += MarkChanged;
        Controller.ElementsChanged += MarkChanged;
        Controller.ToolChanged += UpdateTool;
        Controller.History.Changed += UpdateHistory;
        Controller.ViewChanged += UpdateView;
        _surface.Controller = Controller;
        _minimap.Controller = _minimap.Visibility == Visibility.Visible ? Controller : null;
        if (_surface.ActualWidth > 0 && _surface.ActualHeight > 0)
            Controller.ViewCenter = new((float)_surface.ActualWidth / 2, (float)_surface.ActualHeight / 2);
        LoadLocations();
        UpdateHistory();
        UpdateTool();
        UpdateView(Controller.ViewTransform);
        UpdateTitle();
        ControllerChanged?.Invoke();
        old?.Current.Dispose();
    }

    private void Unsubscribe(BoardService board)
    {
        board.Current.Document.Changed -= MarkChanged;
        board.Current.ElementsChanged -= MarkChanged;
        board.Current.ToolChanged -= UpdateTool;
        board.Current.History.Changed -= UpdateHistory;
        board.Current.ViewChanged -= UpdateView;
    }

    private void UpdatePaper()
    {
        _surface.ClearColor = WindowsColor(CurrentPaperColor(_paper.Background, _paper.Colors));
        _patternColor = WindowsColor(_paper.Colors?.Pattern ?? DefaultPatternColor(_surface.ClearColor));
        ApplyBrushConfiguration();
        _surface.InvalidateDrawing();
    }

    private bool IsDarkPaper => IsDark(_surface.ClearColor);

    private static float ViewScale(Matrix3x2 view) => MathF.Sqrt(MathF.Abs(view.GetDeterminant()));

    private void Zoom(float factor, Vector2 anchor)
    {
        if (!CanChangeCanvas) return;
        var view = Controller.ViewTransform;
        float current = ViewScale(view);
        if (!float.IsFinite(current) || current <= 0) return;
        factor = Math.Clamp(current * factor, MinZoom, MaxZoom) / current;
        Controller.SetView(view * Matrix3x2.CreateScale(factor, anchor));
    }

    private void Wheel(object sender, PointerRoutedEventArgs args)
    {
        if (_touchpad?.IsActive == true) { args.Handled = true; return; }
        var point = args.GetCurrentPoint(_surface);
        if (point.Properties.MouseWheelDelta == 0) return;
        float factor = 1 + _preferences.Options.WheelZoomPercent / 100f;
        Zoom(MathF.Pow(factor, point.Properties.MouseWheelDelta / 120f), new((float)point.Position.X, (float)point.Position.Y));
        args.Handled = true;
    }

    private void FitContent()
    {
        if (!CanChangeCanvas) return;
        FitBounds(ContentBounds());
    }

    private void FitBounds(Rect bounds)
    {
        var viewport = Controller.ViewCenter * 2;
        if (bounds.IsEmpty || viewport.X <= 80 || viewport.Y <= 80) { Controller.SetView(Matrix3x2.Identity); return; }
        float scale = Math.Clamp(Math.Min((viewport.X - 80) / bounds.Width, (viewport.Y - 80) / bounds.Height), MinZoom, 1);
        Controller.SetView(Matrix3x2.CreateScale(scale) * Matrix3x2.CreateTranslation(Controller.ViewCenter - bounds.Center * scale));
    }

    private void UpdateView(Matrix3x2 view)
    {
        _surface.InvalidateDrawing();
        float scale = ViewScale(view);
        int precision = scale >= .01f ? 0 : 2;
        int display = (int)MathF.Round(scale * (precision == 0 ? 100 : 10_000));
        if (_zoomDisplay == (display, precision)) return;
        _zoomDisplay = (display, precision);
        _zoom.Text = precision == 0 ? $"{scale:P0}" : $"{scale:P2}";
    }

    private void ToggleHand()
    {
        if (!CanChangeCanvas) return;
        Controller.Tool = Controller.Tool == InkTool.Pan ? _drawingTool : InkTool.Pan;
    }

    private void UpdateTool()
    {
        ApplyBrushDetails();
        _syncingTools = true;
        try
        {
            foreach (var (tool, button) in _toolButtons) button.IsChecked = Controller.Tool == tool;
            if (Controller.Tool != InkTool.Pan) _drawingTool = Controller.Tool;
        }
        finally { _syncingTools = false; }
    }

    public void ClearCanvas(bool inkOnly)
    {
        if (!CanChangeCanvas) return;
        if (inkOnly) Controller.ClearHandwriting();
        else _board.ClearCurrentPage();
    }

    private void MarkChanged()
    {
        if (_revision++ == _savedRevision) UpdateTitle();
    }

    private void UpdateTitle()
    {
        string name = _path is null ? Loc.T("modules.infinite.window.untitled") : Path.GetFileNameWithoutExtension(_path);
        Title = Loc.T("modules.infinite.window.titleFormat", name + (_revision != _savedRevision ? " *" : ""));
        if (Content is WindowFrame frame)
        {
            frame.Header.Title = name;
            frame.Header.Subtitle = _revision == _savedRevision ? Loc.T("modules.infinite.module.name") : Loc.T("modules.infinite.window.unsaved");
            ToolTipService.SetToolTip(frame.Header, _path);
        }
    }

    private void AddShortcut(VirtualKey key, VirtualKeyModifiers modifiers, Action action, bool canvasOnly = false)
    {
        var shortcut = new KeyboardAccelerator { Key = key, Modifiers = modifiers };
        shortcut.Invoked += (_, args) =>
        {
            if (_editing || canvasOnly && KeyboardShortcutScope.HasTextInputFocus(_root)) return;
            args.Handled = true;
            action();
        };
        _root.KeyboardAccelerators.Add(shortcut);
    }

    private void Error(string title, Exception ex)
    {
        if (_closed) return;
        _notice.Title = title;
        _notice.Message = ex.GetBaseException().Message;
        _notice.Severity = InfoBarSeverity.Error;
        _notice.IsOpen = true;
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        if (!_closed) _surface.IsHitTestVisible = !busy;
    }

    public Task<bool> SaveAsync(bool saveAs = false) => SaveToAsync(saveAs ? null : _path);

    internal async Task<bool> SaveToAsync(string path)
    {
        if (_busy || _closed || _editing || Controller.HasActiveInteraction) return false;
        var token = _lifetime.Token;
        SetBusy(true);
        try
        {
            if (path is null)
            {
                var picker = new FileSavePicker { SuggestedFileName = _path is null ? Loc.T("modules.infinite.window.untitled") : Path.GetFileNameWithoutExtension(_path) };
                picker.FileTypeChoices.Add(Loc.T("modules.infinite.module.name"), new List<string> { Extension });
                picker.FileTypeChoices.Add(Loc.T("modules.infinite.window.boardFileType"), new List<string> { ".icink" });
                InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
                path = (await picker.PickSaveFileAsync())?.Path;
            }
            if (path is null || _closed) return false;
            long revision = _revision;
            await _board.SavePageAsync(path, token);
            if (_closed) return false;
            _path = path;
            _savedRevision = revision;
            UpdateTitle();
            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return false; }
        catch (Exception ex) { Error(Loc.T("modules.infinite.window.saveFailed"), ex); return false; }
        finally { SetBusy(false); }
    }

    internal async Task SwitchAsync(bool open, string path = null)
    {
        if (!CanChangeCanvas) return;
        _switching = true;
        var token = _lifetime.Token;
        BoardService next = null;
        try
        {
            if (open)
            {
                if (path is null)
                {
                    var picker = new FileOpenPicker();
                    picker.FileTypeFilter.Add(Extension);
                    picker.FileTypeFilter.Add(".icink");
                    InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
                    path = (await picker.PickSingleFileAsync())?.Path;
                }
                if (path is null || _closed) return;
                SetBusy(true);
                next = NewBoard(opening: true);
                var apply = await next.PrepareSingleCanvasAsync(path, token);
                apply();
                SetBusy(false);
            }
            if (!await ConfirmDiscardAsync() || _closed) return;
            bool importing = path is not null && !Path.GetExtension(path).Equals(Extension, StringComparison.OrdinalIgnoreCase);
            Bind(next ?? NewBoard(), importing ? null : path);
            next = null;
            if (importing) MarkChanged();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { Error(Loc.T("modules.infinite.window.openFailed"), ex); }
        finally { next?.Current.Dispose(); SetBusy(false); _switching = false; }
    }

    public async Task InsertImageAsync()
    {
        if (!CanChangeCanvas) return;
        var token = _lifetime.Token;
        SetBusy(true);
        try
        {
            var image = await _host.PickImageAsync(this, Controller.ViewCenter * 2, Controller.ViewTransform, token);
            if (_closed || image is null) return;
            _board.AddImage(image);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { Error(Loc.T("modules.infinite.window.insertImageFailed"), ex); }
        finally { SetBusy(false); }
    }

    private async Task<bool> ConfirmDiscardAsync()
    {
        if (_revision == _savedRevision) return true;
        Activate();
        var dialog = new ContentDialog { Title = Loc.T("modules.infinite.window.savePrompt"), Content = Loc.T("modules.infinite.window.unsavedMessage"),
            PrimaryButtonText = Loc.T("modules.infinite.command.save"), SecondaryButtonText = Loc.T("modules.infinite.window.dontSave"), CloseButtonText = Loc.T("modules.infinite.objects.cancel"),
            DefaultButton = ContentDialogButton.Primary, XamlRoot = _root.XamlRoot };
        LocalizedTypography.Apply(dialog);
        var result = await dialog.ShowAsync();
        return !_closed && (result == ContentDialogResult.Secondary || result == ContentDialogResult.Primary && await SaveAsync());
    }

    public async Task<bool> CloseAsync()
    {
        if (_closed) return true;
        if (!CanChangeCanvas) return false;
        _switching = true;
        try
        {
            if (!await ConfirmDiscardAsync()) return false;
            ForceClose();
            return true;
        }
        catch (Exception ex) { Error(Loc.T("modules.infinite.window.closeFailed"), ex); return false; }
        finally { _switching = false; }
    }

    internal void ForceClose()
    {
        if (_closed) return;
        _allowClose = true;
        Close();
    }

    private void Release()
    {
        if (_closed) return;
        _closed = true;
        _host.Detach(this);
        _lifetime.Cancel();
        _lifetime.Dispose();
        Unsubscribe(_board);
        _minimap.Dispose();
        _touchpad.Dispose();
        _surface.Dispose();
        Controller.Dispose();
    }
}

