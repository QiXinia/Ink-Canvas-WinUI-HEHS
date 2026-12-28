using System.Numerics;
using System.Runtime.InteropServices.WindowsRuntime;
using InkCanvas.Controls.Controls;
using InkCanvas.Controls.Theming;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Localization;
using InkCanvas.Host.Contracts;
using InkCanvas.Ink;
using InkCanvas.Ink.Rendering;
using Microsoft.Graphics.Canvas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.DirectX;
using Windows.Graphics.Imaging;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using WinRT.Interop;

namespace InkCanvas.Modules.InkCast;

internal sealed class InkCastPresentationWindow : Window
{
    private readonly ICanvasToolsHost _host;
    private readonly CanvasToolTarget _target;
    private readonly IInkCastPresentationHost _actions;
    private readonly InkController _controller = new();
    private readonly InkSurface _ink;
    private readonly Grid _stage = new();
    private readonly Image _image = new() { Stretch = Stretch.Fill };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly WrapPanel _tools = new() { Spacing = 8 };
    private readonly CancellationTokenSource _lifetime = new();
    private readonly TouchIconButton _freeze, _pen, _marker, _eraser, _undo;
    private readonly Button _insert, _insertAnnotations, _openPdf, _insertPdf;
    private readonly Button _disconnect, _fullScreen;
    private readonly bool _screen;
    private readonly Func<bool> _hasRoute;
    private readonly InkCastRemoteImageState _remote;
    private InkCastPresentation _pdf;
    private ImageFrame _frame;
    private string _name;
    private bool _frozen, _closed, _busy, _annotationsOnly;

    private sealed record ImageFrame(byte[] Pixels, int Width, int Height);
    internal bool HasDetachedAnnotations => _annotationsOnly && (_controller.Document.Strokes.Count > 0 || _controller.HasActiveInteraction);

    internal InkCastPresentationWindow(ICanvasToolsHost host, CanvasToolTarget target, bool live, bool screen = false,
        Action disconnect = null, Func<bool> hasRoute = null)
    {
        _host = host;
        _target = target;
        _actions = host as IInkCastPresentationHost;
        _screen = screen;
        _hasRoute = hasRoute;
        _remote = new(live ? (screen ? InkCastContent.ScreenJpeg : InkCastContent.LiveJpeg) : null);
        Title = Loc.T(screen ? "app.presentation.screenShare" : live ? "app.inkCast.live" : "app.inkCast.media");
        _controller.ConfigurePenColors(new InkColor(255, 237, 53, 48), new InkColor(255, 255, 216, 48));
        _controller.ConfigureGestures(zoom: false, translate: false, rotate: false);
        _controller.CurrentAttributes.BaseWidth = 4;
        _ink = new InkSurface { Controller = _controller };
        _stage.Children.Add(_image);
        _stage.Children.Add(_ink);
        _freeze = AddTool(Glyphs.Pause, "modules.other.visualizer.toolbar.freeze", ToggleFreezeAsync);
        _pen = AddTool(Glyphs.Pen, "board.dock.pen", () => SetTool(InkTool.Pen));
        _marker = AddTool(Glyphs.Highlight, "controls.boardPenPalette.highlighter", () => SetTool(InkTool.Highlighter));
        _eraser = AddTool(Glyphs.Eraser, "board.toolbar.eraser", () => SetTool(InkTool.Eraser));
        _undo = AddTool(Glyphs.Undo, "board.toolbar.undo", () => { _controller.Undo(); return Task.CompletedTask; });
        _insert = Add("app.construction.insertBoard", InsertImageAsync);
        _insertAnnotations = Add("app.inkCast.insertAnnotations", InsertAnnotationsAsync);
        _openPdf = Add("app.inkCast.openReceivedPdf", OpenPdfAsync);
        _insertPdf = Add("app.inkCast.insertReceivedPdf", ImportPdfAsync);
        if (disconnect is not null)
        {
            _disconnect = new Button { Content = Loc.T("controls.desktopMcp.disconnect"), MinHeight = 44 };
            _disconnect.Click += (_, _) => disconnect();
            _tools.Children.Add(_disconnect);
        }
        if (screen)
        {
            _fullScreen = new Button { MinHeight = 44 };
            _tools.Children.Add(_fullScreen);
        }
        var layout = new Grid { Padding = new Thickness(18), RowSpacing = 12 };
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        var preview = new Viewbox { Child = _stage, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
        Grid.SetRow(preview, 1);
        Grid.SetRow(_status, 2);
        layout.Children.Add(_tools);
        layout.Children.Add(preview);
        layout.Children.Add(_status);
        void ApplyTheme()
        {
            var theme = layout.ActualTheme == ElementTheme.Dark ? 2 : 1;
            layout.Background = PopupBrushes.WindowSurface(theme);
            _status.Foreground = PopupBrushes.Foreground(theme);
        }
        layout.ActualThemeChanged += (_, _) => ApplyTheme();
        layout.Loaded += (_, _) => ApplyTheme();
        Content = layout;
        host.ConfigureNormalWindow(this, 1040, 780);
        var frame = WindowFrame.Attach(this, layout).UseMica();
        if (_fullScreen is not null)
            PresentationFullScreen.Attach(this, frame, _fullScreen,
                fullScreen => preview.StretchDirection = fullScreen ? StretchDirection.Both : StretchDirection.DownOnly);
        _controller.Document.Changed += Refresh;
        Closed += (_, _) =>
        {
            _closed = true;
            _controller.Document.Changed -= Refresh;
            _lifetime.Cancel();
            _lifetime.Dispose();
            _pdf = null;
            _frame = null;
            _image.Source = null;
            _ink.Dispose();
        };
        _status.Text = Loc.T(_screen ? "app.presentation.noData" : "app.inkCast.waitingMedia");
        Refresh();
    }

    private Button Add(string key, Func<Task> action)
    {
        var button = new Button { Content = Loc.T(key), MinHeight = 44 };
        AddAction(button, action);
        return button;
    }

    private TouchIconButton AddTool(string glyph, string key, Func<Task> action)
    {
        var button = new TouchIconButton { Glyph = glyph, Label = Loc.T(key), MinHeight = 48, MinWidth = 60 };
        AutomationProperties.SetName(button, button.Label);
        AddAction(button, action);
        return button;
    }

    private void AddAction(Button button, Func<Task> action)
    {
        button.Click += async (_, _) =>
        {
            if (_busy || _controller.HasActiveInteraction) return;
            _busy = true;
            Refresh();
            try { await action(); }
            catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException
                or System.Runtime.InteropServices.COMException or ArgumentException)
            {
                if (!_closed && !_lifetime.IsCancellationRequested) _status.Text = Loc.T("app.inkCast.failed");
            }
            finally
            {
                _busy = false;
                if (!_closed) Refresh();
            }
        };
        _tools.Children.Add(button);
    }

    private Task SetTool(InkTool tool)
    {
        _controller.Tool = tool;
        return Task.CompletedTask;
    }

    private void Refresh()
    {
        bool annotate = _annotationsOnly || (_frame is not null && (!_remote.IsLive || _frozen));
        _ink.IsHitTestVisible = annotate && !_busy;
        _freeze.Visibility = _remote.IsLive ? Visibility.Visible : Visibility.Collapsed;
        _freeze.Glyph = _frozen ? Glyphs.Play : Glyphs.Pause;
        _freeze.Label = Loc.T(_frozen ? "modules.other.visualizer.toolbar.resumeLive" : "modules.other.visualizer.toolbar.freeze");
        AutomationProperties.SetName(_freeze, _freeze.Label);
        _freeze.IsEnabled = _frame is not null && !_busy;
        if (_disconnect is not null) _disconnect.IsEnabled = _remote.IsLive;
        _pen.IsSelected = annotate && _controller.Tool == InkTool.Pen;
        _marker.IsSelected = annotate && _controller.Tool == InkTool.Highlighter;
        _eraser.IsSelected = annotate && _controller.Tool == InkTool.Eraser;
        foreach (var button in new Button[] { _pen, _marker, _eraser, _undo })
        {
            button.Visibility = _pdf is null ? Visibility.Visible : Visibility.Collapsed;
            button.IsEnabled = annotate && !_busy;
        }
        foreach (var button in new[] { _openPdf, _insertPdf })
        {
            button.Visibility = _pdf is not null ? Visibility.Visible : Visibility.Collapsed;
            button.IsEnabled = !_busy && _actions is not null;
        }
        _insert.Visibility = _pdf is null && !_remote.Discarded ? Visibility.Visible : Visibility.Collapsed;
        _insert.IsEnabled = _frame is not null && annotate && !_busy && _actions is not null && _target?.Kind == "board";
        _insertAnnotations.Visibility = _annotationsOnly && _target?.Kind == "board" ? Visibility.Visible : Visibility.Collapsed;
        _insertAnnotations.IsEnabled = !_busy && _controller.Document.Strokes.Count > 0;
    }

    internal async Task ShowAsync(InkCastPresentation item, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (_closed || !_remote.Accepts(item.Kind) || !CheckRemoteRoute()) return;
        if (item.Kind == InkCastContent.Pdf)
        {
            _pdf = item;
            _status.Text = item.Name;
            Refresh();
            return;
        }
        if (_frozen || _busy) return;
        using var work = CancellationTokenSource.CreateLinkedTokenSource(token, _lifetime.Token);
        var frame = await DecodeAsync(item, work.Token);
        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(frame.Pixels.AsBuffer(),
            BitmapPixelFormat.Bgra8, frame.Width, frame.Height, BitmapAlphaMode.Premultiplied);
        var source = new SoftwareBitmapSource();
        await source.SetBitmapAsync(bitmap).AsTask(work.Token);
        work.Token.ThrowIfCancellationRequested();
        if (_closed || _frozen || _busy || !_remote.Accepts(item.Kind) || !CheckRemoteRoute()) return;
        _frame = frame;
        _name = _remote.IsLive ? Title : Path.GetFileNameWithoutExtension(item.Name);
        _stage.Width = 960f * frame.Width / Math.Max(frame.Width, frame.Height);
        _stage.Height = 960f * frame.Height / Math.Max(frame.Width, frame.Height);
        _image.Source = source;
        _status.Text = _remote.IsLive ? Loc.T(_screen ? "app.presentation.screenShare" : "app.inkCast.liveRunning") : item.Name;
        Refresh();
    }

    internal void StreamEnded(string status = null, bool discard = false)
    {
        if (_closed || !_remote.End(discard)) return;
        if (discard)
        {
            _annotationsOnly = _frame is not null || _controller.Document.Strokes.Count > 0 || _controller.HasActiveInteraction;
            _pdf = null;
            _frame = null;
            _name = null;
            _image.Source = null;
            _lifetime.Cancel();
        }
        _status.Text = Loc.T(status ?? "app.inkCast.liveEnded");
        Refresh();
    }

    private bool CheckRemoteRoute()
    {
        if (_remote.Discarded) return false;
        if (_hasRoute is null || _hasRoute()) return true;
        StreamEnded("app.easyTier.routeLost", discard: true);
        return false;
    }

    private async Task ToggleFreezeAsync()
    {
        if (_frozen && _controller.Document.Strokes.Count > 0)
        {
            var confirm = new ContentDialog
            {
                XamlRoot = _stage.XamlRoot,
                Title = Loc.T("app.inkCast.resumeTitle"),
                Content = Loc.T("app.inkCast.resumeHint"),
                PrimaryButtonText = Loc.T("modules.other.visualizer.toolbar.resumeLive"),
                CloseButtonText = Loc.T("dialogs.common.cancel"),
                DefaultButton = ContentDialogButton.Close
            };
            if (await confirm.ShowAsync() != ContentDialogResult.Primary || _closed || !_remote.IsLive) return;
            _controller.ClearHandwriting();
            _controller.History.Clear();
        }
        _frozen = !_frozen;
        _status.Text = Loc.T(_frozen ? "app.inkCast.frozen" : _screen ? "app.presentation.screenShare" : "app.inkCast.liveRunning");
    }

    private async Task InsertImageAsync()
    {
        var frame = _frame;
        if (frame is null || _actions is null || (_remote.IsLive && !_frozen) || !CheckRemoteRoute()) return;
        var token = _lifetime.Token;
        var device = CanvasDevice.GetSharedDevice();
        using var image = CanvasBitmap.CreateFromBytes(device, frame.Pixels, frame.Width, frame.Height,
            DirectXPixelFormat.B8G8R8A8UIntNormalized, 96, CanvasAlphaMode.Premultiplied);
        using var canvas = new CanvasRenderTarget(device, frame.Width, frame.Height, 96);
        using var renderer = new StrokeRenderer();
        var inkTransform = Matrix3x2.CreateScale(frame.Width / (float)_stage.Width, frame.Height / (float)_stage.Height);
        using (var draw = canvas.CreateDrawingSession())
        {
            draw.DrawImage(image);
            foreach (var stroke in _controller.Document.Strokes) renderer.Draw(draw, stroke, inkTransform);
        }
        using var output = new InMemoryRandomAccessStream();
        await canvas.SaveAsync(output, CanvasBitmapFileFormat.Png).AsTask(token);
        using var stream = output.AsStreamForRead();
        stream.Position = 0;
        byte[] bytes = new byte[stream.Length];
        await stream.ReadExactlyAsync(bytes, token);
        token.ThrowIfCancellationRequested();
        if (!_closed && CheckRemoteRoute())
            _status.Text = Loc.T(_actions.InsertPresentationImage(_target, _name + ".png", bytes, frame.Width, frame.Height)
                ? "app.inkCast.insertedMedia" : "app.inkCast.boardChanged");
    }

    private Task InsertAnnotationsAsync()
    {
        if (!_annotationsOnly || _target?.Kind != "board") return Task.CompletedTask;
        if (!_host.IsCurrent(_target))
        {
            _status.Text = Loc.T("app.inkCast.boardChanged");
            return Task.CompletedTask;
        }
        var strokes = InkStroke.CloneObjects(_controller.Document.Strokes);
        if (strokes.Count == 0) return Task.CompletedTask;
        var viewCentre = _target.Controller.ViewCenter;
        if (!Matrix3x2.Invert(_target.Controller.ViewTransform, out var inverse) || !(viewCentre.X > 0 && viewCentre.Y > 0))
            return Task.CompletedTask;
        var bounds = _controller.Document.Bounds;
        float scale = Math.Min(1f, 1.6f * Math.Min(viewCentre.X / Math.Max(1f, bounds.Width), viewCentre.Y / Math.Max(1f, bounds.Height)));
        var placement = Matrix3x2.CreateTranslation(-bounds.Center) * Matrix3x2.CreateScale(scale)
            * Matrix3x2.CreateTranslation(viewCentre) * inverse;
        foreach (var stroke in strokes) stroke.Transform(placement);
        bool inserted = _host.CommitShape(_target, strokes);
        _status.Text = Loc.T(inserted ? "app.inkCast.insertedMedia" : "app.inkCast.boardChanged");
        if (inserted) _host.EnsureVisible(_target);
        return Task.CompletedTask;
    }

    private async Task OpenPdfAsync()
    {
        var pdf = _pdf;
        if (pdf is null || _actions is null || !CheckRemoteRoute()) return;
        var picker = new FileSavePicker { SuggestedFileName = Path.GetFileNameWithoutExtension(pdf.Name) };
        picker.FileTypeChoices.Add("PDF", new List<string> { ".pdf" });
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        var file = await picker.PickSaveFileAsync();
        if (file is null || _closed || !CheckRemoteRoute()) return;
        await File.WriteAllBytesAsync(file.Path, pdf.Bytes, _lifetime.Token);
        if (!_closed && CheckRemoteRoute()) await _actions.OpenPresentationPdfAsync(file.Path);
    }

    private async Task ImportPdfAsync()
    {
        var pdf = _pdf;
        if (pdf is null || _actions is null || !CheckRemoteRoute()) return;
        string path = Path.Combine(Path.GetTempPath(), $"InkCanvas-{Guid.NewGuid():N}.pdf");
        bool created = false;
        try
        {
            await using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, true))
            {
                created = true;
                await file.WriteAsync(pdf.Bytes, _lifetime.Token);
            }
            if (!_closed && CheckRemoteRoute()) await _actions.ImportPresentationPdfAsync(path);
        }
        finally
        {
            if (created)
                try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static async Task<ImageFrame> DecodeAsync(InkCastPresentation item, CancellationToken token)
    {
        using var input = new MemoryStream(item.Bytes, writable: false);
        using var stream = input.AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(stream).AsTask(token);
        uint max = Math.Max(decoder.PixelWidth, decoder.PixelHeight);
        if (max == 0 || max > 16000 || (ulong)decoder.PixelWidth * decoder.PixelHeight > 48_000_000)
            throw new InvalidDataException("InkCast image size exceeded.");
        double scale = Math.Min(1, (item.Kind is InkCastContent.LiveJpeg or InkCastContent.ScreenJpeg ? 960d : 2200d) / max);
        var transform = new BitmapTransform
        {
            ScaledWidth = Math.Max(1u, (uint)(decoder.PixelWidth * scale)),
            ScaledHeight = Math.Max(1u, (uint)(decoder.PixelHeight * scale)),
            InterpolationMode = BitmapInterpolationMode.Fant
        };
        using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            transform, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb).AsTask(token);
        byte[] data = new byte[checked(bitmap.PixelWidth * bitmap.PixelHeight * 4)];
        bitmap.CopyToBuffer(data.AsBuffer());
        return new(data, bitmap.PixelWidth, bitmap.PixelHeight);
    }
}
