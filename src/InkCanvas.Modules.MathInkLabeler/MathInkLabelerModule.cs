using InkCanvas.Extensibility;
using InkCanvas.Host.Contracts;

namespace InkCanvas.Modules.MathInkLabeler;

public sealed class MathInkLabelerModule : IApplicationModule
{
    private IDisposable _lifetime;

    public void Start(IModuleContext context)
    {
        var host = context.GetService<ICanvasToolsHost>();
        var factory = context.GetService<IMathInkLabelerFactory>();
        context.Export<IMathInkLabelerService>(factory.Create(host, out _lifetime));
        context.RegisterCleanup(_lifetime.Dispose);
    }

    public void Stop()
    {
        _lifetime?.Dispose();
        _lifetime = null;
    }
}
