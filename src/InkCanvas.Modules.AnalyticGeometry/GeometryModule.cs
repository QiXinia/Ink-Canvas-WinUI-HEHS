using InkCanvas.Extensibility;
using InkCanvas.Host.Contracts;
using InkCanvas.Platform.Interop;
using Microsoft.UI.Windowing;
using WinRT.Interop;

namespace InkCanvas.Modules.AnalyticGeometry;

public sealed class GeometryModule : IApplicationModule
{
    private GeometryService _service;
    public void Start(IModuleContext context)
    {
        var host = context.GetService<ICanvasToolsHost>();
        var display = new GeometryDisplaySettings(host.DataDirectory);
        _service = new GeometryService(host, display);
        context.Export<IMathInkHandwritingPadProvider>(new MathInkHandwritingPadProvider());
        context.Export<IMathInkLabelerFactory>(new MathInkLabelerFactory());
        context.Export<InkCanvas.Ink.IInlineShapeProvider>(new InlineConstructionEditing(display));
        context.RegisterCleanup(_service.Dispose); context.Export<IAnalyticGeometryService>(_service);
        context.RegisterCommand(new("open", "解析几何", "数学工作区、代数计算、二维与三维联动作图", "\uE247"), () => { _service.Open(); return Task.CompletedTask; });
        _service.RegisterAssistant(context);
        context.RegisterCleanup(context.GetService<IModuleSettingsRegistry>().Register(new(
            "inkcanvas.analytic-geometry.settings", GeometryDisplaySettings.Page, "\uE8EF", "解析几何 图形 标签 文字 字号 坐标轴",
            builder =>
            {
                builder.AddSection("图形视图");
                builder.AddView("标签与文字字号", display.CreateView, "对象标签 文字对象 坐标轴刻度 字号");
            })).Dispose);
    }
    public void Stop() { _service?.Dispose(); _service = null; }
}

internal sealed partial class GeometryService(ICanvasToolsHost host, GeometryDisplaySettings display) : IAnalyticGeometryService, IDisposable
{
    private GeometryWorkbenchWindow _window;
    private bool _disposed;
    public void Open()
    {
        if (_disposed) return;
        if (_window is null)
        {
            var created = new GeometryWorkbenchWindow(host, display);
            created.Closed += (_, _) => { if (ReferenceEquals(_window, created)) _window = null; };
            _window = created;
        }

        // Standalone plugin packages can run on hosts that predate WindowActivation.
        var window = _window;
        if (window.AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
            presenter.Restore();
        window.Activate();
        nint handle = WindowNative.GetWindowHandle(window);
        if (NativeMethods.GetForegroundWindow() != handle) NativeMethods.SetForegroundWindow(handle);
    }
    public void Dispose() { if (_disposed) return; _disposed = true; _window?.Close(); _window = null; }
}
