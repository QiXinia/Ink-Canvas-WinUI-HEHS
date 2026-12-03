using System.Text.Json;
using InkCanvas.Controls.Lifecycle;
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
        context.RegisterCommand(new("open", "视频展台", "预览摄像头、拍摄与扫描讲义", "\uF865"), () => { Open(); return Task.CompletedTask; });
        RegisterAssistantTools(context);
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
            _window.Initialize(startPreview: true);
        }
        WindowActivation.Show(_window);
    }

    public void Stop() => _window?.Close();

    private void RegisterAssistantTools(IModuleContext context)
    {
        const string owner = "inkcanvas.visualizer";
        string State() => JsonSerializer.Serialize(_window?.AssistantScanState() ?? new { open = false });
        AssistantPlugin.Context(context, owner, token => { token.ThrowIfCancellationRequested(); return Task.FromResult(State()); });
        AssistantPlugin.Tool(context, new("visualizer_open_image", "在视频展台打开指定的本地讲义图片，自动检测纸张边缘并返回 scanId。path 为图片的完整路径。",
            """{"type":"object","properties":{"path":{"type":"string"}},"required":["path"],"additionalProperties":false}""")
            { Owner = owner, ChangesTarget = true }, async (args, token) =>
        {
            token.ThrowIfCancellationRequested();
            string path = args.GetProperty("path").GetString();
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || !File.Exists(path))
                throw new ArgumentException("请提供存在的本地图片完整路径。");
            Open();
            var window = _window;
            await window.Initialization.WaitAsync(token);
            return await window.RunAssistantScanAsync("open_image", null, path, token);
        });
        AssistantPlugin.Tool(context, new("visualizer_scan_read", "读取视频展台扫描状态及当前图像 scanId。可指定 preview 获取已拍摄或导入的图片预览。",
            """{"type":"object","properties":{"preview":{"type":"boolean"}},"additionalProperties":false}""")
            { Owner = owner, ReadOnly = true }, async (args, token) =>
        {
            token.ThrowIfCancellationRequested();
            if (!args.TryGetProperty("preview", out var preview) || !preview.GetBoolean()) return new(State());
            var window = _window ?? throw new InvalidOperationException("请先打开视频展台并准备图像。");
            return await window.RunAssistantScanAsync("preview", null, null, token);
        });
        AssistantPlugin.Tool(context, new("visualizer_scan_edit", "对视频展台已拍摄或导入的图像应用纸张透视矫正 correct，或将当前图像插入白板 insert。需提供读取返回的 scanId。style 可选 original、color、mono。",
            """
            {"type":"object","properties":{"action":{"type":"string","enum":["correct","insert"]},"scanId":{"type":"string"},"style":{"type":"string","enum":["original","color","mono"]}},"required":["action","scanId"],"additionalProperties":false}
            """) { Owner = owner, ChangesTarget = true }, (args, token) =>
        {
            var window = _window ?? throw new InvalidOperationException("请先打开视频展台并准备图像。");
            string action = args.GetProperty("action").GetString();
            if (action is not ("correct" or "insert")) throw new ArgumentException("扫描操作无效。");
            return window.RunAssistantScanAsync(action, args.GetProperty("scanId").GetGuid(),
                args.TryGetProperty("style", out var style) ? style.GetString() : null, token);
        });
    }
}
