using InkCanvas.Extensibility;
using InkCanvas.Host.Contracts;

namespace InkCanvas.Modules.Visualizer;

public sealed class VisualizerModule : IApplicationModule, IVisualizerService
{
    private IDocumentWorkspaceHost _board;
    private ICanvasToolsHost _windows;
    private VisualizerWindow _window;

    public void Start(IModuleContext context)
    {
        _board = context.GetService<IDocumentWorkspaceHost>();
        _windows = context.GetService<ICanvasToolsHost>();
        context.Export<IVisualizerService>(this);
        context.RegisterCleanup(context.GetService<IModuleSettingsRegistry>().Register(new(
            "inkcanvas.visualizer.settings", "视频展台", "\uE8B8", "摄像头 展台 扫描 透视 矫正",
            builder => builder.AddButton("打开视频展台", "预览摄像头、拍摄资料或扫描现有图片。", Open))).Dispose);
    }

    public void Open()
    {
        if (_window is null)
        {
            _window = new VisualizerWindow(_board);
            _window.Closed += (_, _) => _window = null;
            _windows.ConfigureNormalWindow(_window, 1020, 760);
        }
        _window.Activate();
    }

    public void Stop() => _window?.Close();
}
