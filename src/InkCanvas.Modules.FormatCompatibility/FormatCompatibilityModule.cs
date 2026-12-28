using InkCanvas.Extensibility;
using InkCanvas.Host.Contracts;

namespace InkCanvas.Modules.FormatCompatibility;

public sealed class FormatCompatibilityModule : IApplicationModule
{
    public void Start(IModuleContext context)
    {
        var uink = new UInkFormat();
        var enb = new EnbFormat();
        context.Export<IBoardFormatExtension>(uink);
        context.Export<IBoardFormatCatalog>(new FormatCatalog(new IBoardFormatExtension[] { uink, enb }));
    }
    public void Stop() { }

    private sealed class FormatCatalog(IReadOnlyList<IBoardFormatExtension> formats) : IBoardFormatCatalog
    {
        public IReadOnlyList<IBoardFormatExtension> Formats { get; } = formats;
    }
}
