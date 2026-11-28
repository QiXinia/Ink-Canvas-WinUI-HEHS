using System.Diagnostics;
using System.Runtime.InteropServices;
using InkCanvas.Extensibility;
using InkCanvas.Host.Contracts;
using InkCanvas.Ink;
using InkCanvas.Ink.Rendering;
using InkCanvas.Platform.System;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace InkCanvas.Modules.RenderHud;

public sealed class RenderHudModule : IApplicationModule
{
    private ICanvasToolsHost _host;
    private InkController _current;
    private DispatcherQueueTimer _timer;
    private Window _window;
    private TextBlock _metrics;
    private long _interval;
    private int _frames;
    private double _total, _maximum;

    public void Start(IModuleContext context)
    {
        _host = context.GetService<ICanvasToolsHost>();
        context.RegisterCleanup(context.GetService<IModuleSettingsRegistry>().Register(new(
            "inkcanvas.render-hud.settings", "调试浮窗", "\uE9D9", "性能 掉帧 GPU FPS 渲染 耗时",
            builder => builder.AddToggle("显示渲染性能浮窗", () => _window is not null, enabled =>
            {
                if (enabled) Show();
                else Stop();
            }, "显示当前画布每秒实际绘制次数及 CPU 绘制耗时。空闲时按需停帧。"))).Dispose);
    }

    private void Show()
    {
        if (_window is not null) return;
        _metrics = new TextBlock
        {
            Text = "空闲 · 等待画布绘制", FontFamily = new FontFamily("Consolas"), FontSize = 14,
            Foreground = new SolidColorBrush(Microsoft.UI.Colors.White)
        };
        var window = new Window
        {
            Title = "Ink Canvas 渲染诊断",
            Content = new Border
            {
                Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 28, 36, 48)),
                Padding = new(12), Child = _metrics
            }
        };
        _window = window;
        window.Closed += (_, _) => { if (_window == window) Release(); };
        var presenter = OverlappedPresenter.Create();
        presenter.SetBorderAndTitleBar(false, false);
        presenter.IsResizable = false;
        presenter.IsAlwaysOnTop = true;
        window.AppWindow.SetPresenter(presenter);
        window.AppWindow.IsShownInSwitchers = false;
        var handle = WinRT.Interop.WindowNative.GetWindowHandle(window);
        nint styles = GetWindowLongPtrW(handle, -20);
        SetWindowLongPtrW(handle, -20, styles | 0x080800A0);
        SetLayeredWindowAttributes(handle, 0, 255, 2);
        var screen = ScreenService.AtCursor();
        int width = (int)(284 * screen.DpiScale), height = (int)(88 * screen.DpiScale);
        window.AppWindow.MoveAndResize(new(screen.WorkArea.X + screen.WorkArea.Width - width - 16,
            screen.WorkArea.Y + 16, width, height));
        window.AppWindow.Show(activateWindow: false);

        RefreshTarget();
        _host.TargetChanged += RefreshTarget;
        InkRenderTelemetry.Frame += Sample;
        _timer = window.DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(1);
        _timer.Tick += (_, _) => Refresh();
        _timer.Start();
    }

    private void RefreshTarget()
    {
        _current = _host.CaptureTarget().Controller;
        _frames = 0; _total = _maximum = 0;
        _interval = Stopwatch.GetTimestamp();
    }

    private void Sample(InkController controller, double milliseconds)
    {
        if (!ReferenceEquals(controller, _current)) return;
        _frames++; _total += milliseconds; _maximum = Math.Max(_maximum, milliseconds);
    }

    private void Refresh()
    {
        long now = Stopwatch.GetTimestamp();
        var seconds = Stopwatch.GetElapsedTime(_interval, now).TotalSeconds;
        _metrics.Text = _frames == 0 ? "空闲 · 无帧提交"
            : $"绘制 {_frames / Math.Max(.01, seconds):F1} 帧/秒\n平均 {_total / _frames:F2} ms\n最慢 {_maximum:F2} ms";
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
        _metrics = null;
        _host.TargetChanged -= RefreshTarget;
        InkRenderTelemetry.Frame -= Sample;
    }

    [DllImport("user32.dll")] private static extern nint GetWindowLongPtrW(nint hWnd, int index);
    [DllImport("user32.dll")] private static extern nint SetWindowLongPtrW(nint hWnd, int index, nint value);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(nint hWnd, uint color, byte alpha, uint flags);
}
