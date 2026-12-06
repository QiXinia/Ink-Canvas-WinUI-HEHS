using System.Diagnostics;
using InkCanvas.Core.Localization;
using InkCanvas.Extensibility;
using InkCanvas.Host.Contracts;
using InkCanvas.Ink;
using InkCanvas.Ink.Rendering;
using Microsoft.UI.Dispatching;

namespace InkCanvas.Modules.RenderHud;

public sealed class RenderHudModule : IApplicationModule
{
    private ICanvasToolsHost _host;
    private IDocumentWorkspaceHost _workspace;
    private IScreenTrackingHost _settingsEvents;
    private InkController _current;
    private DispatcherQueueTimer _timer;
    private RenderHudWindow _window;
    private long _interval;
    private int _frames;
    private double _total, _maximum;

    public void Start(IModuleContext context)
    {
        _host = context.GetService<ICanvasToolsHost>();
        _workspace = context.GetService<IDocumentWorkspaceHost>();
        _settingsEvents = context.GetService<IScreenTrackingHost>();
        context.RegisterCleanup(context.GetService<IModuleSettingsRegistry>().Register(new(
            "inkcanvas.render-hud.settings", Loc.T("modules.other.renderHud.module.name"), "\uE9D9", Loc.T("modules.other.renderHud.settings.keywords"),
            builder => builder.AddToggle(Loc.T("modules.other.renderHud.settings.toggle"), () => _window is not null, enabled =>
            {
                if (enabled) Show();
                else Stop();
            }, Loc.T("modules.other.renderHud.settings.note")))).Dispose);
    }

    private void Show()
    {
        if (_window is not null) return;
        var window = new RenderHudWindow();
        _window = window;
        window.Closed += (_, _) => { if (_window == window) Release(); };
        ApplyTheme();
        _settingsEvents.SettingsApplied += ApplyTheme;
        window.ShowInCorner();

        RefreshTarget();
        _host.TargetChanged += RefreshTarget;
        InkRenderTelemetry.Frame += Sample;
        _timer = window.DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(1);
        _timer.Tick += (_, _) => { if (_window == window) Refresh(); };
        _timer.Start();
    }

    private void RefreshTarget()
    {
        _current = _host.CaptureTarget().Controller;
        _frames = 0; _total = _maximum = 0;
        _interval = Stopwatch.GetTimestamp();
    }

    private void ApplyTheme() => _window?.ApplyTheme(_workspace.Settings.Appearance.Theme);

    private void Sample(InkController controller, double milliseconds)
    {
        if (!ReferenceEquals(controller, _current)) return;
        _frames++; _total += milliseconds; _maximum = Math.Max(_maximum, milliseconds);
    }

    private void Refresh()
    {
        long now = Stopwatch.GetTimestamp();
        var seconds = Stopwatch.GetElapsedTime(_interval, now).TotalSeconds;
        if (_frames == 0) _window.ShowIdle();
        else _window.ShowSample(_frames / Math.Max(.01, seconds), _total / _frames, _maximum);
        _frames = 0; _total = _maximum = 0; _interval = now;
    }

    public void Stop()
    {
        var window = _window;
        if (window is null) return;
        Release();
        window.Close();
    }

    private void Release()
    {
        _timer?.Stop();
        _timer = null;
        _window = null;
        _current = null;
        _settingsEvents.SettingsApplied -= ApplyTheme;
        _host.TargetChanged -= RefreshTarget;
        InkRenderTelemetry.Frame -= Sample;
    }
}
