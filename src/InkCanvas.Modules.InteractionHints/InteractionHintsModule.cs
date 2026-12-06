using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Localization;
using InkCanvas.Extensibility;
using InkCanvas.Host.Contracts;
using InkCanvas.Ink;
using InkCanvas.Platform.System;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace InkCanvas.Modules.InteractionHints;

public sealed class InteractionHintsModule : IApplicationModule
{
    private sealed record Options(bool AnnotationDots = true, bool EdgeSpace = true);
    private readonly List<InkStroke> _dots = new(3);
    private Options _options = new();
    private ICanvasToolsHost _canvas;
    private IInteractionHintsHost _actions;
    private CanvasToolTarget _target;
    private Window _hint;
    private DispatcherQueueTimer _hide;
    private string _path;
    private long _lastLongStroke, _dotTime, _lastHint;
    private bool _stopped;

    public void Start(IModuleContext context)
    {
        _canvas = context.GetService<ICanvasToolsHost>();
        _actions = context.GetService<IInteractionHintsHost>();
        _path = Path.Combine(_canvas.DataDirectory, "PluginData", "inkcanvas.interaction-hints", "settings.json");
        try
        {
            if (File.Exists(_path) && new FileInfo(_path).Length < 1024)
                _options = JsonSerializer.Deserialize<Options>(File.ReadAllBytes(_path)) ?? new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        _canvas.TargetChanged += Bind;
        Bind();
        context.RegisterCleanup(context.GetService<IModuleSettingsRegistry>().Register(new(
            "inkcanvas.interaction-hints.settings", Loc.T("modules.other.interactionHints.module.name"), "\uEA8F", Loc.T("modules.other.interactionHints.settings.keywords"),
            builder =>
            {
                builder.AddToggle(Loc.T("modules.other.interactionHints.settings.dots"), () => _options.AnnotationDots, enabled => Save(_options with { AnnotationDots = enabled }));
                builder.AddToggle(Loc.T("modules.other.interactionHints.settings.edge"), () => _options.EdgeSpace, enabled => Save(_options with { EdgeSpace = enabled }));
            })).Dispose);
    }

    private void Save(Options options)
    {
        _options = options;
        CloseHint();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path + ".tmp", JsonSerializer.Serialize(options));
            File.Move(_path + ".tmp", _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Core.Diagnostics.FileLog.WriteLogToFile("交互提醒设置保存失败 " + ex.GetType().Name); }
    }

    private void Bind()
    {
        if (_target is not null) _target.Controller.StrokeCommitted -= OnStroke;
        CloseHint();
        _dots.Clear();
        _lastLongStroke = Environment.TickCount64;
        _target = _canvas.CaptureTarget();
        if (_target.CanEdit) _target.Controller.StrokeCommitted += OnStroke;
    }

    private void OnStroke(InkStroke stroke)
    {
        if (_stopped || _target is not { CanEdit: true } target || stroke.ShapeSource is not null
            || stroke.Attributes.IsHighlighter || target.Controller.Tool != InkTool.Pen) return;
        var controller = target.Controller;
        var view = controller.ViewTransform;
        long now = Environment.TickCount64;
        float scale = MathF.Sqrt(MathF.Abs(view.GetDeterminant()));
        if (!float.IsFinite(scale) || scale <= 0) return;
        float pathLength = stroke.ArcLength() * scale;
        bool dot = pathLength < 12 && Math.Max(stroke.Bounds.Width, stroke.Bounds.Height) * scale < 28;
        if (!dot) { _lastLongStroke = now; _dots.Clear(); }
        if (now - _lastHint < 10_000 || !_canvas.IsCurrent(target)) return;
        if (target.Kind == "screen" && _options.AnnotationDots && dot && now - _lastLongStroke >= 10_000)
        {
            if (_dots.Count > 0 && (now - _dotTime > 1700
                || Vector2.Distance(stroke.Bounds.Center, _dots[^1].Bounds.Center) * scale > 32)) _dots.Clear();
            _dots.Add(stroke);
            _dotTime = now;
            if (_dots.Count < 3) return;
            var dots = _dots.ToArray();
            _dots.Clear();
            QueueHint(Loc.T("modules.other.interactionHints.hint.dotsMessage"), Loc.T("modules.other.interactionHints.hint.dotsAction"), () => _actions.SwitchToMouse(target, dots));
        }
        else if (_options.EdgeSpace && target.Kind is "board" or "sideboard" && !dot && pathLength >= 35)
        {
            var size = controller.ViewCenter * 2;
            if (size.X < 400 || size.Y < 300) return;
            var endpoint = Vector2.Transform(stroke.Points[^1].Position, view);
            if (endpoint.X < 0 || endpoint.Y < 0 || endpoint.X > size.X || endpoint.Y > size.Y || endpoint.Y > size.Y - 68) return;
            float x = endpoint.X < 34 ? size.X * .23f : endpoint.X > size.X - 34 ? -size.X * .23f : 0;
            float y = endpoint.Y < 34 ? size.Y * .23f : endpoint.Y > size.Y - 100 ? -size.Y * .23f : 0;
            if (x == 0 && y == 0) return;
            QueueHint(Loc.T("modules.other.interactionHints.hint.edgeMessage"), Loc.T("modules.other.interactionHints.hint.edgeAction"), () =>
            {
                if (controller.HasActiveInteraction) return;
                controller.SetView(controller.ViewTransform * Matrix3x2.CreateTranslation(x, y));
            });
        }

        void QueueHint(string message, string action, Action invoked)
        {
            _lastHint = now;
            DispatcherQueue.GetForCurrentThread().TryEnqueue(() =>
            {
                if (_stopped || !_canvas.IsCurrent(target)) return;
                ShowHint(message, action, () => { if (_canvas.IsCurrent(target)) invoked(); });
            });
        }
    }

    private void ShowHint(string message, string action, Action apply)
    {
        CloseHint();
        var accept = new Button { Content = action, MinHeight = 36 };
        var dismiss = new Button { Content = Loc.T("modules.other.interactionHints.hint.dismiss"), MinHeight = 36 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { accept, dismiss } };
        var window = new Window
        {
            Title = Loc.T("modules.other.interactionHints.hint.title"),
            SystemBackdrop = new MicaBackdrop(),
            Content = new StackPanel { Padding = new(12), Spacing = 6, Children = { new TextBlock { Text = message }, buttons } }
        };
        _hint = window;
        accept.Click += (_, _) => { CloseHint(); apply(); };
        dismiss.Click += (_, _) => CloseHint();
        window.Closed += (_, _) => { if (_hint == window) { _hint = null; _hide?.Stop(); } };
        var presenter = OverlappedPresenter.Create();
        presenter.SetBorderAndTitleBar(false, false);
        presenter.IsResizable = false;
        presenter.IsAlwaysOnTop = true;
        window.AppWindow.SetPresenter(presenter);
        window.AppWindow.IsShownInSwitchers = false;
        var handle = WinRT.Interop.WindowNative.GetWindowHandle(window);
        SetWindowLongPtrW(handle, -20, GetWindowLongPtrW(handle, -20) | 0x08000080);
        var screen = ScreenService.AtCursor();
        int width = (int)(356 * screen.DpiScale), height = (int)(95 * screen.DpiScale);
        window.AppWindow.MoveAndResize(new(screen.WorkArea.X + screen.WorkArea.Width - width - 20,
            screen.WorkArea.Y + 20, width, height));
        window.AppWindow.Show(false);
        _hide = window.DispatcherQueue.CreateTimer();
        _hide.Interval = TimeSpan.FromSeconds(5);
        _hide.IsRepeating = false;
        _hide.Tick += (_, _) => CloseHint();
        _hide.Start();
    }

    private void CloseHint()
    {
        _hide?.Stop();
        _hide = null;
        var window = _hint;
        _hint = null;
        window?.Close();
    }

    public void Stop()
    {
        _stopped = true;
        _canvas.TargetChanged -= Bind;
        if (_target is not null) _target.Controller.StrokeCommitted -= OnStroke;
        CloseHint();
    }

    [DllImport("user32.dll")] private static extern nint GetWindowLongPtrW(nint hWnd, int index);
    [DllImport("user32.dll")] private static extern nint SetWindowLongPtrW(nint hWnd, int index, nint value);
}
