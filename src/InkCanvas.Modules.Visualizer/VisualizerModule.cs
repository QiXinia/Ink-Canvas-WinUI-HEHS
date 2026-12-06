using System.Text.Json;
using InkCanvas.Controls.Lifecycle;
using InkCanvas.Core.Localization;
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
        context.RegisterCommand(new("open", Loc.T("modules.other.visualizer.module.name"), Loc.T("modules.other.visualizer.command.description"), "\uF865"), () => { Open(); return Task.CompletedTask; });
        RegisterAssistantTools(context);
        context.RegisterCleanup(context.GetService<IModuleSettingsRegistry>().Register(new(
            "inkcanvas.visualizer.settings", Loc.T("modules.other.visualizer.module.name"), "\uE8B8", Loc.T("modules.other.visualizer.settings.keywords"),
            builder => builder.AddButton(Loc.T("modules.other.visualizer.settings.open"), Loc.T("modules.other.visualizer.settings.openNote"), Open))).Dispose);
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
        AssistantPlugin.Tool(context, new("visualizer_open_image", Loc.T("modules.other.visualizer.assistant.openImageDescription"),
            """{"type":"object","properties":{"path":{"type":"string"}},"required":["path"],"additionalProperties":false}""")
            { Owner = owner, ChangesTarget = true }, async (args, token) =>
        {
            token.ThrowIfCancellationRequested();
            string path = args.GetProperty("path").GetString();
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || !File.Exists(path))
                throw new ArgumentException(Loc.T("modules.other.visualizer.assistant.pathRequired"));
            Open();
            var window = _window;
            await window.Initialization.WaitAsync(token);
            return await window.RunAssistantScanAsync("open_image", null, path, token);
        });
        AssistantPlugin.Tool(context, new("visualizer_scan_read", Loc.T("modules.other.visualizer.assistant.readDescription"),
            """{"type":"object","properties":{"preview":{"type":"boolean"}},"additionalProperties":false}""")
            { Owner = owner, ReadOnly = true }, async (args, token) =>
        {
            token.ThrowIfCancellationRequested();
            if (!args.TryGetProperty("preview", out var preview) || !preview.GetBoolean()) return new(State());
            var window = _window ?? throw new InvalidOperationException(Loc.T("modules.other.visualizer.assistant.openFirst"));
            return await window.RunAssistantScanAsync("preview", null, null, token);
        });
        AssistantPlugin.Tool(context, new("visualizer_scan_edit", Loc.T("modules.other.visualizer.assistant.editDescription"),
            """
            {"type":"object","properties":{"action":{"type":"string","enum":["correct","insert"]},"scanId":{"type":"string"},"style":{"type":"string","enum":["original","color","mono"]}},"required":["action","scanId"],"additionalProperties":false}
            """) { Owner = owner, ChangesTarget = true }, (args, token) =>
        {
            var window = _window ?? throw new InvalidOperationException(Loc.T("modules.other.visualizer.assistant.openFirst"));
            string action = args.GetProperty("action").GetString();
            if (action is not ("correct" or "insert")) throw new ArgumentException(Loc.T("modules.other.visualizer.assistant.invalidAction"));
            return window.RunAssistantScanAsync(action, args.GetProperty("scanId").GetGuid(),
                args.TryGetProperty("style", out var style) ? style.GetString() : null, token);
        });
    }
}
