using InkCanvas.Extensibility;

namespace InkCanvas.PluginFixture;

public sealed class GatedStartup : IInkCanvasPlugin
{
    public async ValueTask InitializeAsync(IPluginContext context, CancellationToken token)
    {
        File.WriteAllText(Path.Combine(context.DataDirectory, "startup-waiting"), "");
        while (!File.Exists(Path.Combine(context.DataDirectory, "resume-startup")))
            await Task.Delay(20, token);
    }
}

public sealed class GatedCommand : IInkCanvasPlugin
{
    public ValueTask InitializeAsync(IPluginContext context, CancellationToken token)
    {
        context.RegisterCommand(new("hold", "Hold synthetic result"), async (_, cancellation) =>
        {
            File.WriteAllText(Path.Combine(context.DataDirectory, "command-waiting"), "");
            while (!File.Exists(Path.Combine(context.DataDirectory, "resume-command"))) await Task.Delay(20, cancellation);
            return new PluginCommandResult();
        });
        context.RegisterCommand(new("next", "Next synthetic result"), (_, _) =>
        {
            File.WriteAllText(Path.Combine(context.DataDirectory, "next-invoked"), "");
            return ValueTask.FromResult(new PluginCommandResult());
        });
        return ValueTask.CompletedTask;
    }
}
