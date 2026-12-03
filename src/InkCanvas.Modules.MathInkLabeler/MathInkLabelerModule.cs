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
        var labeler = factory.Create(host, out _lifetime);
        context.Export<IMathInkLabelerService>(labeler);
        context.RegisterCommand(new("open", "手写数据标注", "采集、标注和合并数学公式矢量手写样本", "\uF3DD", CommandPlacement.Secondary), () =>
        {
            labeler.Open();
            return Task.CompletedTask;
        });
        context.RegisterCleanup(_lifetime.Dispose);
    }

    public void Stop()
    {
        _lifetime?.Dispose();
        _lifetime = null;
    }
}
