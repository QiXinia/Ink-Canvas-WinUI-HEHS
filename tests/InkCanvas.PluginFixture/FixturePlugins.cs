using InkCanvas.Extensibility;

namespace InkCanvas.PluginFixture;

public sealed class DescribeDependencies : IInkCanvasPlugin
{
    public ValueTask InitializeAsync(IPluginContext context, CancellationToken token)
    {
        string Describe() => string.Join(",", context.Dependencies.Select(x =>
            x.Id + "/" + x.Version + "/" + x.State + "/" + x.Capability));
        var initial = Describe();
        context.RegisterCommand(new PluginCommand("status", "Describe dependencies"), (canvas, cancellation) =>
            ValueTask.FromResult(new PluginCommandResult { Notification = initial + "|" + Describe() }));
        return ValueTask.CompletedTask;
    }
}

public sealed class GoodPlugin : IInkCanvasPlugin
{
    public ValueTask InitializeAsync(IPluginContext context, CancellationToken token)
    {
        context.RegisterCommand(new PluginCommand("run", "Healthy command"), (canvas, cancellation) =>
        {
            File.WriteAllText(Path.Combine(context.DataDirectory, "invoked.txt"), context.PluginId);
            return ValueTask.FromResult(new PluginCommandResult { Notification = context.PluginId + ":" + Environment.ProcessId });
        });
        return ValueTask.CompletedTask;
    }
}
public sealed class FailingStartup : IInkCanvasPlugin
{
    public ValueTask InitializeAsync(IPluginContext context, CancellationToken token) => throw new InvalidOperationException("fixture startup failed");
}
public sealed class CrashingPlugin : IInkCanvasPlugin
{
    public ValueTask InitializeAsync(IPluginContext context, CancellationToken token)
    {
        context.RegisterCommand(new PluginCommand("run", "Exit worker"), (canvas, cancellation) =>
        { Environment.Exit(23); return ValueTask.FromResult(new PluginCommandResult()); });
        return ValueTask.CompletedTask;
    }
}
public sealed class HangingPlugin : IInkCanvasPlugin
{
    public ValueTask InitializeAsync(IPluginContext context, CancellationToken token)
    {
        context.RegisterCommand(new PluginCommand("run", "Ignore cancellation"), async (canvas, cancellation) =>
        { await Task.Delay(Timeout.Infinite); return new PluginCommandResult(); });
        return ValueTask.CompletedTask;
    }
}
public sealed class InvalidOutputPlugin : IInkCanvasPlugin
{
    public ValueTask InitializeAsync(IPluginContext context, CancellationToken token)
    {
        context.RegisterCommand(new PluginCommand("run", "Invalid output"), (canvas, cancellation) => ValueTask.FromResult(new PluginCommandResult
        { Strokes = new[] { new PluginStroke { Width = float.NaN, Points = new[] { new PluginPoint(1, 2) } } } }));
        return ValueTask.CompletedTask;
    }
}
public sealed class SlowStartup : IInkCanvasPlugin
{
    public async ValueTask InitializeAsync(IPluginContext context, CancellationToken token)
    {
        await Task.Delay(500);
        context.RegisterCommand(new PluginCommand("run", "Slow startup command"), (canvas, cancellation) => ValueTask.FromResult(new PluginCommandResult()));
    }
}

public sealed class RecoverableCommandPlugin : IInkCanvasPlugin
{
    public ValueTask InitializeAsync(IPluginContext context, CancellationToken token)
    {
        context.RegisterCommand(new PluginCommand("fail", "Command failure"), (_, _) =>
            throw new InvalidOperationException("command failed"));
        context.RegisterCommand(new PluginCommand("slow", "Slow command"), async (_, _) =>
        {
            File.WriteAllText(Path.Combine(context.DataDirectory, "started.txt"), "");
            await Task.Delay(300);
            return new PluginCommandResult { Notification = "slow" };
        });
        context.RegisterCommand(new PluginCommand("next", "Next command"), (_, _) =>
            ValueTask.FromResult(new PluginCommandResult { Notification = "next" }));
        return ValueTask.CompletedTask;
    }
}
