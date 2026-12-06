using System.Text.Json;
using InkCanvas.Core.Localization;
using InkCanvas.Extensibility;
using InkCanvas.Host.Contracts;

namespace InkCanvas.Modules.ScreenTracking;

internal static class ScreenTrackingAssistantAdapter
{
    internal static void Register(IModuleContext context, IScreenTrackingHost host, ScreenAnnotationCoordinator coordinator)
    {
        const string owner = "inkcanvas.screen-tracking";
        string State() => JsonSerializer.Serialize(new { enabled = host.Settings.ScreenContentTracking, host.Status,
            host.BoardOpen, followScroll = host.Settings.FollowScroll, followZoom = host.Settings.FollowZoom, rememberPages = host.Settings.RememberPages });
        AssistantPlugin.Context(context, owner, _ => Task.FromResult(State()));
        AssistantPlugin.Tool(context, new("screen_tracking_state", Loc.T("modules.other.screenTracking.assistant.readDescription"), AssistantPlugin.EmptyParameters)
            { Owner = owner, ReadOnly = true }, (_, token) => { token.ThrowIfCancellationRequested(); return Task.FromResult(new AssistantToolResult(State())); });
        AssistantPlugin.Tool(context, new("screen_tracking_reanchor", Loc.T("modules.other.screenTracking.assistant.reanchorDescription"), AssistantPlugin.EmptyParameters)
            { Owner = owner }, (_, token) =>
        {
            token.ThrowIfCancellationRequested();
            if (!host.Settings.ScreenContentTracking) throw new InvalidOperationException(Loc.T("modules.other.screenTracking.assistant.notEnabled"));
            if (host.BoardOpen) throw new InvalidOperationException(Loc.T("modules.other.screenTracking.assistant.switchToScreen"));
            coordinator.Reanchor(); return Task.FromResult(new AssistantToolResult(State()));
        });
    }
}
