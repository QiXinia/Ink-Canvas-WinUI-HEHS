using System.Diagnostics;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Localization;
using InkCanvas.Modules.AiAssistant.Mermaid;
using InkCanvas.Controls.Theming;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;
using Windows.UI.ViewManagement;

namespace InkCanvas.Modules.AiAssistant;

internal sealed class AssistantMermaidView : StackPanel
{
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, FontSize = 13 };
    private readonly Border _preview = new() { CornerRadius = new CornerRadius(8), Visibility = Visibility.Collapsed };
    private CanvasRenderTarget _previewTarget;
    private Action _redrawPreview;
    private MermaidScene _scene;
    private readonly Button _zoom = AssistantWindow.IconButton(Loc.T("modules.ai.mermaidView.zoomInChart"), Symbol.ZoomIn);
    private readonly AssistantMermaidRenderer _renderer;
    private readonly string _source;
    private readonly Expander _sourcePanel;
    private CancellationTokenSource _loading;
    private DispatcherQueueTimer _previewMotion;
    private static readonly Lazy<UISettings> MotionSettings = new(() => new());
    public event Action SizeReady;

    public AssistantMermaidView(string source, AssistantMermaidRenderer renderer)
    {
        _source = source;
        _renderer = renderer;
        Spacing = 4;
        Children.Add(_status);
        Children.Add(_preview);
        _sourcePanel = new Expander
        {
            Header = Loc.T("modules.ai.mermaidView.source"), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = new TextBlock { Text = source, FontFamily = new FontFamily("Consolas"), FontSize = 13, IsTextSelectionEnabled = true },
            },
        };
        var tools = new Grid { ColumnSpacing = 4 };
        tools.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        tools.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        Grid.SetColumn(_zoom, 1);
        _zoom.Visibility = Visibility.Collapsed;
        _zoom.Click += async (_, _) => await ZoomAsync();
        tools.Children.Add(_sourcePanel);
        tools.Children.Add(_zoom);
        Children.Add(tools);
        Loaded += (_, _) => _ = RefreshAsync();
        Unloaded += (_, _) =>
        {
            _loading?.Cancel();
            ReleasePreview();
            _scene = null;
        };
        ActualThemeChanged += (_, _) => RefreshTheme();
    }

    private async Task RefreshAsync()
    {
        _loading?.Cancel();
        using var loading = new CancellationTokenSource();
        _loading = loading;
        _status.Text = Loc.T("modules.ai.mermaidView.layingOut");
        _status.Visibility = Visibility.Visible;
        _status.Foreground = ThemeBrushes.Resolve(this, "IcModuleTextSecondaryBrush");
        try
        {
            var scene = await _renderer.RenderAsync(_source, loading.Token);
            if (loading.IsCancellationRequested || !IsLoaded) return;
            _scene = scene;
            float scale = Math.Min(1, Math.Min(740 / scene.Width, 370 / scene.Height));
            float width = Math.Max(1, scene.Width * scale), height = Math.Max(1, scene.Height * scale);
            float dpi = 96 * (float)Math.Clamp(XamlRoot?.RasterizationScale ?? 1, 1, 2);
            var time = scene.HasMotion ? Stopwatch.StartNew() : null;
            // The virtual list can unload a thumbnail during XAML teardown.
            // Paint into a standalone target and let WinUI own the bitmap shown by the card.
            ReleasePreview();
            var target = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), width, height, dpi);
            _previewTarget = target;
            var size = target.SizeInPixels;
            var bitmap = new WriteableBitmap((int)size.Width, (int)size.Height);
            var diagram = new Image { Width = width, Height = height, Source = bitmap };
            Describe(diagram, scene);
            _redrawPreview = () =>
            {
                bool dark = ActualTheme == ElementTheme.Dark;
                using (var draw = target.CreateDrawingSession())
                {
                    draw.Clear(MermaidPainter.ColorOf(Mark.Surface, dark, scene.Settings));
                    MermaidPainter.Draw(draw, scene, dark, scale, seconds: MotionTime(time));
                }
                target.GetPixelBytes(bitmap.PixelBuffer);
                bitmap.Invalidate();
            };
            _previewMotion = scene.HasMotion ? CreateMotionTimer(RefreshTheme) : null;
            if (_previewMotion is { } motion)
                diagram.EffectiveViewportChanged += (_, args) =>
                {
                    var viewport = args.EffectiveViewport;
                    bool visible = ReferenceEquals(_previewMotion, motion) && IsLoaded
                        && viewport.Right > 0 && viewport.Bottom > 0 && viewport.Left < diagram.Width && viewport.Top < diagram.Height;
                    if (visible && !motion.IsRunning) motion.Start();
                    else if (!visible) motion.Stop();
                };
            _preview.Child = new Viewbox
            {
                StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, Child = diagram,
            };
            _preview.Visibility = Visibility.Visible;
            _redrawPreview();
            _zoom.Visibility = Visibility.Visible;
            _status.Visibility = Visibility.Collapsed;
            SizeReady?.Invoke();
        }
        catch (OperationCanceledException) when (loading.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (loading.IsCancellationRequested || !IsLoaded) return;
            ReleasePreview();
            if (error is not FormatException)
                Core.Diagnostics.FileLog.WriteLogToFile("Mermaid 图表预览失败。" + error.GetBaseException().Message, Core.Diagnostics.LogType.Info);
            _preview.Visibility = Visibility.Collapsed;
            _zoom.Visibility = Visibility.Collapsed;
            _status.Text = error is FormatException ? error.Message
                : Loc.T("modules.ai.mermaidView.previewUnavailable");
            _sourcePanel.IsExpanded = true;
            SizeReady?.Invoke();
        }
        finally { if (ReferenceEquals(_loading, loading)) _loading = null; }
    }

    private void ReleasePreview()
    {
        _previewMotion?.Stop();
        _previewMotion = null;
        _redrawPreview = null;
        _previewTarget?.Dispose();
        _previewTarget = null;
    }

    private async Task ZoomAsync()
    {
        if (_scene is not { } scene || XamlRoot is not { } root) return;
        bool dark = ActualTheme == ElementTheme.Dark;
        double width = Math.Max(160, root.Size.Width - 88), height = Math.Max(120, root.Size.Height - 200);
        float fitScale = (float)Math.Min(width / scene.Width, height / scene.Height);
        float scale = Math.Min(1, fitScale * 4);
        var diagram = new CanvasVirtualControl
        {
            Width = scene.Width * scale, Height = scene.Height * scale,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            ClearColor = MermaidPainter.ColorOf(Mark.Surface, dark, scene.Settings),
        };
        var time = scene.HasMotion ? Stopwatch.StartNew() : null;
        Describe(diagram, scene);
        diagram.RegionsInvalidated += (surface, args) =>
        {
            foreach (var region in args.InvalidatedRegions)
            {
                using var draw = surface.CreateDrawingSession(region);
                MermaidPainter.Draw(draw, scene, dark, scale, region, MotionTime(time));
            }
        };
        var scroll = new ScrollViewer
        {
            Content = diagram, ZoomMode = ZoomMode.Enabled, MinZoomFactor = .15f, MaxZoomFactor = 5f,
            MaxWidth = width, MaxHeight = height,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        scroll.ViewChanged += (_, args) =>
        {
            if (args.IsIntermediate) return;
            float dpi = Math.Clamp(scroll.ZoomFactor, 1, 3);
            if (Math.Abs(diagram.DpiScale - dpi) > .1f) diagram.DpiScale = dpi;
        };
        var zoomOut = AssistantWindow.IconButton(Loc.T("modules.ai.mermaidView.zoomOut"), Symbol.ZoomOut);
        var zoomIn = AssistantWindow.IconButton(Loc.T("modules.ai.mermaidView.zoomIn"), Symbol.ZoomIn);
        var fit = new Button { Content = Loc.T("modules.ai.mermaidView.fitWindow"), MinHeight = 36 };
        zoomOut.Click += (_, _) => scroll.ChangeView(null, null, Math.Max(scroll.MinZoomFactor, scroll.ZoomFactor / 1.25f));
        zoomIn.Click += (_, _) => scroll.ChangeView(null, null, Math.Min(scroll.MaxZoomFactor, scroll.ZoomFactor * 1.25f));
        fit.Click += (_, _) => Fit();
        scroll.Loaded += (_, _) => Fit();
        void Fit()
        {
            float zoom = (float)Math.Min(scroll.ViewportWidth / diagram.Width, scroll.ViewportHeight / diagram.Height);
            if (zoom > 0) scroll.ChangeView(0, 0, Math.Clamp(zoom, scroll.MinZoomFactor, 1), disableAnimation: true);
        }

        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = scene.Name ?? Loc.T("modules.ai.mermaidView.title"),
            CloseButtonText = Loc.T("modules.ai.mermaidView.close"),
            Content = new StackPanel
            {
                Spacing = 8, Children = { new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { zoomOut, zoomIn, fit } }, scroll },
            },
        };
        var motion = scene.HasMotion ? CreateMotionTimer(() =>
        {
            float zoom = scroll.ZoomFactor;
            double x = scroll.HorizontalOffset / zoom, y = scroll.VerticalOffset / zoom;
            double w = Math.Min(diagram.Width - x, scroll.ViewportWidth / zoom), h = Math.Min(diagram.Height - y, scroll.ViewportHeight / zoom);
            if (w > 0 && h > 0) diagram.Invalidate(new Rect(x, y, w, h));
        }) : null;
        dialog.Opened += (_, _) => motion?.Start();
        LocalizedTypography.Apply(dialog);
        try { await dialog.ShowAsync(); }
        catch (Exception error) when (error is InvalidOperationException or System.Runtime.InteropServices.COMException) { }
        finally
        {
            motion?.Stop();
            DispatcherQueue.TryEnqueue(() =>
            {
                scroll.Content = null;
                diagram.RemoveFromVisualTree();
            });
        }
    }

    private DispatcherQueueTimer CreateMotionTimer(Action invalidate)
    {
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(50);
        bool wasEnabled = MotionSettings.Value.AnimationsEnabled;
        timer.Tick += (_, _) =>
        {
            bool enabled = MotionSettings.Value.AnimationsEnabled;
            if (enabled || wasEnabled) invalidate();
            wasEnabled = enabled;
        };
        return timer;
    }

    private static double? MotionTime(Stopwatch time) => time is not null && MotionSettings.Value.AnimationsEnabled ? time.Elapsed.TotalSeconds : null;

    private void RefreshTheme()
    {
        try { _redrawPreview?.Invoke(); }
        catch (System.Runtime.InteropServices.COMException)
        {
            // A device reset can invalidate the target while the workbook is open.
            // Keep the last frame visible until the refreshed target is ready.
            ReleasePreview();
            if (IsLoaded && _loading is null) _ = RefreshAsync();
        }
    }

    private static void Describe(FrameworkElement element, MermaidScene scene)
    {
        AutomationProperties.SetName(element, scene.Name is { Length: > 0 } ? Loc.T("modules.ai.mermaidView.titlePrefix") + scene.Name : Loc.T("modules.ai.mermaidView.title"));
        if (!string.IsNullOrEmpty(scene.Description)) AutomationProperties.SetHelpText(element, scene.Description);
    }
}

