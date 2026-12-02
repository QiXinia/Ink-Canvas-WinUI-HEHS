using InkCanvas.Extensibility;
using InkCanvas.Host.Contracts;

namespace InkCanvas.Modules.MathInkLabeler;

public sealed class MathInkLabelerModule : IApplicationModule
{
    private MathInkDataLabelerService _service;

    public void Start(IModuleContext context)
    {
        var host = context.GetService<ICanvasToolsHost>();
        var padProvider = context.GetService<IMathInkHandwritingPadProvider>();
        _service = new MathInkDataLabelerService(host, padProvider);
        context.Export<IMathInkLabelerService>(_service);
        context.RegisterCleanup(_service.Dispose);
    }

    public void Stop()
    {
        _service?.Dispose();
        _service = null;
    }
}
