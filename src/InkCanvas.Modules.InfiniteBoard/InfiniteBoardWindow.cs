using System.Numerics;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Settings;
using InkCanvas.Features.Board;
using InkCanvas.Host.Contracts;
using InkCanvas.Ink;
using Microsoft.Graphics.Canvas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Storage.Pickers;
using Windows.System;
using WinRT.Interop;

namespace InkCanvas.Modules.InfiniteBoard;

internal sealed class InfiniteBoardWindow : Window, IInfiniteBoardWorkspace
{
    private const string Extension = ".icboard";
    private const float MinZoom = .0001f;
    private const float MaxZoom = 8;
    private readonly IDocumentWorkspaceHost _host;
    private readonly Grid _root = new();
    private readonly InkSurface _surface = new() { CacheZoomLevels = true };
    private readonly TextBlock _zoom = new() { VerticalAlignment = VerticalAlignment.Center, MinWidth = 54, TextAlignment = TextAlignment.Center };
    private readonly InfoBar _notice = new() { IsClosable = true, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(16) };
    private readonly CancellationTokenSource _lifetime = new();
    private readonly TouchIconButton _pen, _eraser, _select, _hand, _paper;
    private BoardService _board;
    private InkTool _drawingTool = InkTool.Pen;
    private string _path;
    private long _revision, _savedRevision;
    private bool _busy, _switching, _closed, _allowClose;

    public InfiniteBoardWindow(IDocumentWorkspaceHost host)
    {
        _host = host;
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var commands = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, Padding = new(12, 4, 12, 4) };
        commands.Children.Add(Command("新建", Glyphs.Add, async () => await SwitchAsync(open: false)));
        commands.Children.Add(Command("打开", Glyphs.OpenStrokes, async () => await SwitchAsync(open: true)));
        commands.Children.Add(Command("保存", Glyphs.SaveStrokes, async () => await SaveAsync()));
        commands.Children.Add(Command("另存为", Glyphs.SaveCopy, async () => await SaveAsync(saveAs: true)));
        commands.Children.Add(Command("插入图片", Glyphs.InsertMedia, async () => await InsertImageAsync()));
        _pen = Command("画笔", Glyphs.PenWpf, () => Controller.Tool = InkTool.Pen);
        _eraser = Command("橡皮", Glyphs.EraserOverlayCircle, () => Controller.Tool = InkTool.Eraser);
        _select = Command("选择", Glyphs.SelectWpf, () => Controller.Tool = InkTool.Select);
        commands.Children.Add(_pen);
        commands.Children.Add(_eraser);
        commands.Children.Add(_select);
        _hand = Command("平移", Glyphs.Hand, ToggleHand);
        commands.Children.Add(_hand);
        _paper = Command("点阵", Glyphs.Settings, TogglePaper);
        commands.Children.Add(_paper);
        commands.Children.Add(Command("缩小", Glyphs.ZoomOut, () => Zoom(1 / 1.25f, Controller.ViewCenter)));
        commands.Children.Add(_zoom);
        commands.Children.Add(Command("放大", Glyphs.ZoomIn, () => Zoom(1.25f, Controller.ViewCenter)));
        commands.Children.Add(Command("适合内容", Glyphs.FitPage, FitContent));
        commands.Children.Add(Command("复位视图", Glyphs.Restart, () => Controller.SetView(Matrix3x2.Identity)));
        var strip = new ScrollViewer { Content = commands, HorizontalScrollMode = ScrollMode.Enabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollMode = ScrollMode.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, IsTabStop = false };
        _root.Children.Add(strip);
        Grid.SetRow(_surface, 1);
        Grid.SetRow(_notice, 1);
        _root.Children.Add(_surface);
        _root.Children.Add(_notice);
        AutomationProperties.SetName(_surface, "无边画布");
        _surface.InputBegan += () => InputBegan?.Invoke();
        _surface.DrawBackground += DrawPaper;
        _surface.PointerWheelChanged += Wheel;
        AddShortcut(VirtualKey.S, VirtualKeyModifiers.Control, async () => await SaveAsync());
        AddShortcut(VirtualKey.S, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, async () => await SaveAsync(true));
        AddShortcut(VirtualKey.O, VirtualKeyModifiers.Control, async () => await SwitchAsync(open: true));
        AddShortcut(VirtualKey.N, VirtualKeyModifiers.Control, async () => await SwitchAsync(open: false));
        Content = _root;
        SystemBackdrop = new Microsoft.UI.Xaml.Media.MicaBackdrop();
        Bind(NewBoard(), null);
        AppWindow.Closing += (sender, args) =>
        {
            if (_allowClose) return;
            args.Cancel = true;
            _ = CloseAsync();
        };
        Closed += (_, _) => Release();
    }

    public Window Window => this;
    public InkController Controller => _board.Current;
    public GestureSettings Gestures { get; } = new() { IsEnableMultiTouchMode = false };
    public bool SupportsViewRotation => true;
    public event Action ControllerChanged;
    public event Action InputBegan;

    public void ApplySettings()
    {
        _host.ConfigureController(Controller);
        Controller.PanZoomEnabled = true;
        Controller.TouchGesturesEnabled = Gestures.IsEnableTwoFingerGesture;
        Controller.MultiTouchEnabled = Gestures.IsEnableMultiTouchMode;
        Controller.ConfigureGestures(Gestures.IsEnableTwoFingerZoom, Gestures.IsEnableTwoFingerTranslate, Gestures.IsEnableTwoFingerRotation);
        Controller.ConfigureViewScaleLimits(MinZoom, MaxZoom);
        _root.RequestedTheme = _host.Settings.Appearance.Theme switch { 1 => ElementTheme.Light, 2 => ElementTheme.Dark, _ => ElementTheme.Default };
        UpdatePaper();
    }

    private static BoardService NewBoard()
    {
        var board = new BoardService();
        board.SetBackground(BoardBackground.Grid);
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
        ApplySettings();
        Controller.Document.Changed += MarkChanged;
        Controller.ElementsChanged += MarkChanged;
        Controller.ToolChanged += UpdateTool;
        Controller.ViewChanged += UpdateView;
        board.BackgroundChanged += OnBackgroundChanged;
        board.ImagesChanged += OnImagesChanged;
        _surface.Controller = Controller;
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
        board.Current.ViewChanged -= UpdateView;
        board.BackgroundChanged -= OnBackgroundChanged;
        board.ImagesChanged -= OnImagesChanged;
    }

    private void OnImagesChanged()
    {
        Controller.NotifyElementsChanged();
        _surface.InvalidateDrawing();
    }

    private void OnBackgroundChanged()
    {
        UpdatePaper();
        MarkChanged();
    }

    private void UpdatePaper()
    {
        bool dark = IsDarkPaper;
        _paper.IsSelected = _board.Background == BoardBackground.Grid;
        _surface.ClearColor = dark ? Windows.UI.Color.FromArgb(255, 27, 31, 36) : Windows.UI.Color.FromArgb(255, 250, 251, 253);
        if (_host.Settings.Canvas.PenColor is null)
            Controller.ConfigurePenColors(dark ? InkColor.White : InkColor.Red,
                _host.Settings.Canvas.HighlighterColor is uint color ? InkColor.FromPackedArgb(color) : null);
        _surface.InvalidateDrawing();
    }

    private bool IsDarkPaper => _board.Background == BoardBackground.Black;

    private void TogglePaper()
    {
        if (_busy || Controller.HasActiveInteraction) return;
        _board.SetBackground(_board.Background == BoardBackground.Grid ? BoardBackground.White : BoardBackground.Grid);
    }

    private void DrawPaper(CanvasDrawingSession session)
    {
        if (_board.Background != BoardBackground.Grid) return;
        var view = Controller.ViewTransform;
        var viewport = Controller.ViewCenter * 2;
        if (!Matrix3x2.Invert(view, out var inverse)) return;
        var a = Vector2.Transform(Vector2.Zero, inverse);
        var b = Vector2.Transform(new(viewport.X, 0), inverse);
        var c = Vector2.Transform(viewport, inverse);
        var d = Vector2.Transform(new(0, viewport.Y), inverse);
        var min = Vector2.Min(Vector2.Min(a, b), Vector2.Min(c, d));
        var max = Vector2.Max(Vector2.Max(a, b), Vector2.Max(c, d));
        float step = 36;
        float scale = ViewScale(view);
        if (!float.IsFinite(scale) || scale <= 0) return;
        while (step * scale < 23) step *= 2;
        double left = Math.Floor(min.X / step) * step, top = Math.Floor(min.Y / step) * step;
        int columns = (int)Math.Clamp(Math.Ceiling((max.X - left) / step), 0, 1024);
        int rows = (int)Math.Clamp(Math.Ceiling((max.Y - top) / step), 0, 1024);
        var color = Windows.UI.Color.FromArgb(255, 195, 204, 216);
        for (int row = 0; row < rows; row++)
        for (int column = 0; column < columns; column++)
        {
            var dot = Vector2.Transform(new((float)(left + column * step), (float)(top + row * step)), view);
            if (dot.X >= 0 && dot.Y >= 0 && dot.X <= viewport.X && dot.Y <= viewport.Y) session.FillCircle(dot, .8f, color);
        }
    }

    private static float ViewScale(Matrix3x2 view) => MathF.Sqrt(MathF.Abs(view.GetDeterminant()));

    private void Zoom(float factor, Vector2 anchor)
    {
        if (_busy || Controller.HasActiveInteraction) return;
        var view = Controller.ViewTransform;
        float current = ViewScale(view);
        if (!float.IsFinite(current) || current <= 0) return;
        factor = Math.Clamp(current * factor, MinZoom, MaxZoom) / current;
        Controller.SetView(view * Matrix3x2.CreateScale(factor, anchor));
    }

    private void Wheel(object sender, PointerRoutedEventArgs args)
    {
        var point = args.GetCurrentPoint(_surface);
        if (point.Properties.MouseWheelDelta == 0) return;
        Zoom(MathF.Pow(1.2f, point.Properties.MouseWheelDelta / 120f), new((float)point.Position.X, (float)point.Position.Y));
        args.Handled = true;
    }

    private void FitContent()
    {
        if (_busy || Controller.HasActiveInteraction) return;
        var bounds = Controller.Document.Bounds;
        foreach (var element in _board.GetSelectionElements()) if (element.IsPresent) bounds = bounds.Union(element.Bounds);
        var viewport = Controller.ViewCenter * 2;
        if (bounds.IsEmpty || viewport.X <= 80 || viewport.Y <= 80) { Controller.SetView(Matrix3x2.Identity); return; }
        float scale = Math.Clamp(Math.Min((viewport.X - 80) / bounds.Width, (viewport.Y - 80) / bounds.Height), MinZoom, 1);
        Controller.SetView(Matrix3x2.CreateScale(scale) * Matrix3x2.CreateTranslation(Controller.ViewCenter - bounds.Center * scale));
    }

    private void UpdateView(Matrix3x2 view)
    {
        float scale = ViewScale(view);
        _zoom.Text = scale >= .01f ? $"{scale:P0}" : $"{scale:P2}";
        _surface.InvalidateDrawing();
    }

    private void ToggleHand()
    {
        if (_busy || Controller.HasActiveInteraction) return;
        Controller.Tool = Controller.Tool == InkTool.Pan ? _drawingTool : InkTool.Pan;
    }

    private void UpdateTool()
    {
        _pen.IsSelected = Controller.Tool == InkTool.Pen;
        _eraser.IsSelected = Controller.Tool == InkTool.Eraser;
        _select.IsSelected = Controller.Tool == InkTool.Select;
        _hand.IsSelected = Controller.Tool == InkTool.Pan;
        if (!_hand.IsSelected) _drawingTool = Controller.Tool;
    }

    public void ClearCanvas(bool inkOnly)
    {
        if (_busy || _switching) return;
        if (inkOnly) Controller.ClearHandwriting();
        else _board.ClearCurrentPage();
    }

    private void MarkChanged()
    {
        if (_revision++ == _savedRevision) UpdateTitle();
    }

    private void UpdateTitle() => Title = $"{(_path is null ? "未命名" : Path.GetFileNameWithoutExtension(_path))}{(_revision != _savedRevision ? " *" : "")} · 无边画布";

    private TouchIconButton Command(string label, string glyph, Action click)
    {
        var button = new TouchIconButton { Label = label, Glyph = glyph, MinWidth = 54, MinHeight = 48 };
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => click();
        return button;
    }

    private void AddShortcut(VirtualKey key, VirtualKeyModifiers modifiers, Action action)
    {
        var shortcut = new KeyboardAccelerator { Key = key, Modifiers = modifiers };
        shortcut.Invoked += (_, args) => { args.Handled = true; action(); };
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
        if (_busy || _closed || Controller.HasActiveInteraction) return false;
        var token = _lifetime.Token;
        SetBusy(true);
        try
        {
            if (path is null)
            {
                var picker = new FileSavePicker { SuggestedFileName = _path is null ? "未命名" : Path.GetFileNameWithoutExtension(_path) };
                picker.FileTypeChoices.Add("无边画布", new List<string> { Extension });
                picker.FileTypeChoices.Add("Ink Canvas 白板", new List<string> { ".icink" });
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
        catch (Exception ex) { Error("保存失败", ex); return false; }
        finally { SetBusy(false); }
    }

    internal async Task SwitchAsync(bool open, string path = null)
    {
        if (_closed || _busy || _switching || Controller.HasActiveInteraction) return;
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
                next = NewBoard();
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
        catch (Exception ex) { Error("打开画布失败", ex); }
        finally { next?.Current.Dispose(); SetBusy(false); _switching = false; }
    }

    public async Task InsertImageAsync()
    {
        if (_closed || _busy || _switching || Controller.HasActiveInteraction) return;
        var token = _lifetime.Token;
        SetBusy(true);
        try
        {
            var image = await _host.PickImageAsync(this, Controller.ViewCenter * 2, Controller.ViewTransform, token);
            if (_closed || image is null) return;
            _board.AddImage(image);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { Error("插入图片失败", ex); }
        finally { SetBusy(false); }
    }

    private async Task<bool> ConfirmDiscardAsync()
    {
        if (_revision == _savedRevision) return true;
        Activate();
        var dialog = new ContentDialog { Title = "保存无边画布？", Content = "当前画布有未保存的更改。",
            PrimaryButtonText = "保存", SecondaryButtonText = "不保存", CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary, XamlRoot = _root.XamlRoot };
        var result = await dialog.ShowAsync();
        return !_closed && (result == ContentDialogResult.Secondary || result == ContentDialogResult.Primary && await SaveAsync());
    }

    public async Task<bool> CloseAsync()
    {
        if (_closed) return true;
        if (_busy || _switching || Controller.HasActiveInteraction) return false;
        _switching = true;
        try
        {
            if (!await ConfirmDiscardAsync()) return false;
            ForceClose();
            return true;
        }
        catch (Exception ex) { Error("关闭失败", ex); return false; }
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
        _surface.Dispose();
        Controller.Dispose();
    }
}
