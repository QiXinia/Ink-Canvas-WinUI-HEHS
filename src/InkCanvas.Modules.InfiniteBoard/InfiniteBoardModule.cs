using InkCanvas.Controls.Lifecycle;
using InkCanvas.Core.Localization;
using InkCanvas.Extensibility;
using InkCanvas.Host.Contracts;

namespace InkCanvas.Modules.InfiniteBoard;

public sealed class InfiniteBoardModule : IApplicationModule
{
    public void Start(IModuleContext context)
    {
        var workspace = new InfiniteBoardService(context.GetService<IDocumentWorkspaceHost>());
        context.RegisterCleanup(workspace.Dispose);
        context.Export<IInfiniteBoardService>(workspace);
        var host = context.GetService<IDocumentWorkspaceHost>();
        context.RegisterCommand(new("open", Loc.T("modules.infinite.module.name"), Loc.T("modules.infinite.command.open.description"), "\uF160", CommandPlacement.CanvasView), async () =>
        {
            if (!await host.CloseActiveBoardAsync()) return;
            if (workspace.ActivateExisting()) return;
            if (await host.CloseActiveDocumentAsync()) workspace.Open();
        });
        workspace.RegisterAssistantTools(context);
    }

    public void Stop() { }
}

internal sealed partial class InfiniteBoardService(IDocumentWorkspaceHost host) : IInfiniteBoardService, IDisposable
{
    private InfiniteBoardWindow _window;
    private bool _disposed;

    public bool ActivateExisting()
    {
        if (_window is not { } window) return false;
        WindowActivation.Show(window);
        return true;
    }

    public void Open()
    {
        if (_disposed || ActivateExisting()) return;
        var window = new InfiniteBoardWindow(host);
        _window = window;
        window.Closed += (_, _) => _window = null;
        try
        {
            host.ConfigureWindow(window, 1180, 810, topmost: false);
            window.ConfigureFrame();
            host.Attach(window);
            WindowActivation.Show(window);
        }
        catch
        {
            window.ForceClose();
            throw;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _window?.ForceClose();
    }
}
