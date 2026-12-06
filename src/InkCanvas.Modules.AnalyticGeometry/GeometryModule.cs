using InkCanvas.Core.Localization;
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
        var labeler = new MathInkDataLabelerService(host);
        context.Export<IMathInkLabelerService>(labeler);
        context.RegisterCleanup(labeler.Dispose);
        context.Export<InkCanvas.Ink.IInlineShapeProvider>(new InlineConstructionEditing(display));
        context.RegisterCleanup(_service.Dispose); context.Export<IAnalyticGeometryService>(_service);
        context.RegisterCommand(new("open", Loc.T("modules.geometry.module.name"), Loc.T("modules.geometry.module.description"), "\uE247"), () => { _service.Open(); return Task.CompletedTask; });
        context.RegisterCommand(new("label-data", Loc.T("modules.geometry.module.handwritingLabel"), Loc.T("modules.geometry.module.handwritingDescription"), "\uF3DD", CommandPlacement.Secondary), () => { labeler.Open(); return Task.CompletedTask; });
        _service.RegisterAssistant(context);
        context.RegisterCleanup(context.GetService<IModuleSettingsRegistry>().Register(new(
            "inkcanvas.analytic-geometry.settings", GeometryDisplaySettings.Page, "\uE8EF", Loc.T("modules.geometry.module.settingsKeywords"),
            builder =>
            {
                builder.AddSection(Loc.T("modules.geometry.module.displaySection"));
                builder.AddView(Loc.T("modules.geometry.module.labelSection"), display.CreateView, Loc.T("modules.geometry.module.labelSectionKeywords"));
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
