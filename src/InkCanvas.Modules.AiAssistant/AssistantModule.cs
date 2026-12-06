using InkCanvas.Core.Localization;
using InkCanvas.Extensibility;
using InkCanvas.Host.Contracts;
using InkCanvas.Modules.AiAssistant.Providers;

namespace InkCanvas.Modules.AiAssistant;

public sealed class AssistantModule : IApplicationModule
{
    private AssistantService _service;
    private DocumentAiService _documents;
    private AiConnectionStore _connections;

    public void Start(IModuleContext context)
    {
        string connectionDirectory = Path.Combine(context.GetService<IAiDocumentHost>().DataDirectory, "Connections");
        try { _connections = new AiConnectionStore(connectionDirectory); }
        catch (Exception) { _connections = null; }
        _service = new AssistantService(context.GetService<IAiAssistantHost>(), context.GetService<ICanvasToolsHost>(), _connections,
            context.GetService<IAiDocumentHost>().DataDirectory);
        context.RegisterCleanup(_service.Dispose);
        context.Export<IAiAssistantService>(_service);
        context.RegisterCommand(new("open", Loc.T("modules.ai.module.name"), Loc.T("modules.ai.module.description"), "\uEB3D", CommandPlacement.QuickTool, false), () => { _service.Open(); return Task.CompletedTask; });
        context.Export<IAiConnectionSettings>(_service);
        _service.RegisterAgentTools(context);
        _documents = new DocumentAiService(context.GetService<IAiAssistantHost>(), context.GetService<IAiDocumentHost>(), _connections);
        context.RegisterCleanup(_documents.Dispose);
        context.Export<IAiDocumentService>(_documents);
        context.RegisterCleanup(context.GetService<IModuleSettingsRegistry>().Register(new(
            "inkcanvas.ai-assistant.settings", Loc.T("modules.ai.module.name"), "\uEB3D",
            Loc.T("modules.ai.module.keywords"),
            builder =>
            {
                builder.AddSection(Loc.T("modules.ai.module.settingsTitle"));
                builder.AddView(Loc.T("modules.ai.module.connectionsTitle"), _service.CreateSettingsView, Loc.T("modules.ai.module.connectionsKeywords"));
                builder.AddView(Loc.T("modules.ai.module.toolsTitle"), _service.CreateBehaviorSettingsView, Loc.T("modules.ai.module.toolsKeywords"));
                builder.AddSection(Loc.T("modules.ai.module.archiveTitle"));
                builder.AddView(Loc.T("modules.ai.module.archiveViewTitle"), _documents.CreateSettingsView, Loc.T("modules.ai.module.archiveKeywords"));
            })).Dispose);
    }

    public void Stop()
    {
        _service?.Dispose();
        _service = null;
        _documents?.Dispose(); _documents = null;
    }
}
