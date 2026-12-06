using InkCanvas.Core.Localization;
using InkCanvas.Extensibility;
using InkCanvas.Host.Contracts;

namespace InkCanvas.Modules.ScreenTracking;

public sealed class ScreenTrackingModule : IApplicationModule
{
    private ScreenAnnotationCoordinator _coordinator;
    public void Start(IModuleContext context)
    {
        var host = context.GetService<IScreenTrackingHost>();
        _coordinator = new ScreenAnnotationCoordinator(host, context.Protect);
        context.RegisterCleanup(_coordinator.Dispose);
        context.Export<IScreenTrackingService>(_coordinator);
        ScreenTrackingAssistantAdapter.Register(context, host, _coordinator);
        context.RegisterCleanup(context.GetService<IModuleSettingsRegistry>().Register(new(
            "inkcanvas.screen-tracking.settings", Loc.T("modules.other.screenTracking.module.name"), "\uF6B3",
            Loc.T("modules.other.screenTracking.settings.keywords"),
            builder => BuildSettings(builder, host, context.Protect(_coordinator.Reanchor)))
            { Aliases = new[] { Loc.T("modules.other.screenTracking.settings.aliasExperimental"), Loc.T("modules.other.screenTracking.settings.aliasExperimentalSettings") } }).Dispose);
    }
    public void Stop() { _coordinator?.Dispose(); _coordinator = null; }

    private static void BuildSettings(IModuleSettingsPageBuilder builder, IScreenTrackingHost host, Action reanchor)
    {
        string Requirement() => host.Settings.ScreenContentTracking ? null : Loc.T("modules.other.screenTracking.settings.requireEnabled");
        builder.AddInfo(Loc.T("modules.other.screenTracking.settings.info"));
        builder.AddToggle(Loc.T("modules.other.screenTracking.settings.enable"), () => host.Settings.ScreenContentTracking,
            value => host.Settings.ScreenContentTracking = value);
        builder.AddSection(Loc.T("modules.other.screenTracking.settings.sectionFollowing"));
        builder.AddToggle(Loc.T("modules.other.screenTracking.settings.followScroll"), () => host.Settings.FollowScroll, value => host.Settings.FollowScroll = value,
            unavailableReason: Requirement);
        builder.AddToggle(Loc.T("modules.other.screenTracking.settings.followZoom"), () => host.Settings.FollowZoom, value => host.Settings.FollowZoom = value,
            unavailableReason: Requirement);
        builder.AddToggle(Loc.T("modules.other.screenTracking.settings.maskFixed"), () => host.Settings.MaskFixedRegions, value => host.Settings.MaskFixedRegions = value,
            note: Loc.T("modules.other.screenTracking.settings.maskFixedNote"), unavailableReason: Requirement);
        builder.AddToggle(Loc.T("modules.other.screenTracking.settings.rememberPages"), () => host.Settings.RememberPages, value => host.Settings.RememberPages = value,
            note: Loc.T("modules.other.screenTracking.settings.rememberPagesNote"), unavailableReason: Requirement);
        builder.AddToggle(Loc.T("modules.other.screenTracking.settings.preserveRegions"), () => host.Settings.PreserveUnchangedRegions,
            value => host.Settings.PreserveUnchangedRegions = value,
            note: Loc.T("modules.other.screenTracking.settings.preserveRegionsNote"),
            unavailableReason: () => Requirement() ?? (host.Settings.RememberPages ? null : Loc.T("modules.other.screenTracking.settings.rememberRequired")));
        builder.AddSection(Loc.T("modules.other.screenTracking.settings.sectionApps"));
        builder.AddToggle(Loc.T("modules.other.screenTracking.settings.word"), () => host.Settings.Word, value => host.Settings.Word = value, unavailableReason: Requirement);
        builder.AddToggle(Loc.T("modules.other.screenTracking.settings.powerPoint"), () => host.Settings.PowerPoint, value => host.Settings.PowerPoint = value, unavailableReason: Requirement);
        builder.AddToggle(Loc.T("modules.other.screenTracking.settings.edge"), () => host.Settings.Edge, value => host.Settings.Edge = value, unavailableReason: Requirement);
        builder.AddStatus(Loc.T("modules.other.screenTracking.settings.statusTitle"), () => host.Status);
        builder.AddButton(Loc.T("modules.other.screenTracking.settings.reanchor"), Loc.T("modules.other.screenTracking.settings.reanchorNote"), reanchor, Requirement);
        builder.AddInfo(Loc.T("modules.other.screenTracking.settings.infoFooter"));
    }
}
