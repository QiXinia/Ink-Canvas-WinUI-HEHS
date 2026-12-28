using InkCanvas.Core.Localization;
using InkCanvas.Extensibility;
using InkCanvas.Host.Contracts;

namespace InkCanvas.Modules.CloudSync;

public sealed class CloudSyncModule : IApplicationModule
{
    private CloudSyncService _service;
    public void Start(IModuleContext context)
    {
        _service = new CloudSyncService(context.GetService<ICloudSyncHost>());
        context.RegisterCleanup(_service.Dispose);
        context.Export<ICloudSyncService>(_service);
        context.Export<ICloudPresentationService>(_service);
        _service.RegisterAssistant(context);
        context.RegisterCleanup(context.GetService<IModuleSettingsRegistry>().Register(new(
            "inkcanvas.cloud-sync.settings", Loc.T("modules.other.cloudSync.module.name"), "\uE3C4", Loc.T("modules.other.cloudSync.settings.keywords"),
            builder =>
            {
                builder.AddSection(Loc.T("modules.other.cloudSync.settings.sectionAccount"));
                builder.AddView(Loc.T("modules.other.cloudSync.settings.view.title"), _service.CreateSettingsView, Loc.T("modules.other.cloudSync.settings.view.aliases"));
            })).Dispose);
    }
    public void Stop() { _service?.Dispose(); _service = null; }
}
