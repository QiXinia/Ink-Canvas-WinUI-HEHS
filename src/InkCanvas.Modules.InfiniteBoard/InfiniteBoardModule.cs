using InkCanvas.Extensibility;
using InkCanvas.Host.Contracts;
using Microsoft.UI.Windowing;

namespace InkCanvas.Modules.InfiniteBoard;

public sealed class InfiniteBoardModule : IApplicationModule
{
    public void Start(IModuleContext context)
    {
        var workspace = new InfiniteBoardService(context.GetService<IDocumentWorkspaceHost>());
        context.RegisterCleanup(workspace.Dispose);
        context.Export<IInfiniteBoardService>(workspace);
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
        if (window.AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
            presenter.Restore();
        window.Activate();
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
            window.Activate();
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
