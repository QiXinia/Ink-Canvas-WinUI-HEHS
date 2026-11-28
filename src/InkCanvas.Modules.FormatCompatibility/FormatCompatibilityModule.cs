using InkCanvas.Extensibility;
using InkCanvas.Host.Contracts;

namespace InkCanvas.Modules.FormatCompatibility;

public sealed class FormatCompatibilityModule : IApplicationModule
{
    public void Start(IModuleContext context) => context.Export<IBoardFormatExtension>(new UInkFormat());
    public void Stop() { }
}
