using System.Text.Json;
using InkCanvas.Core.Localization;
using InkCanvas.Extensibility;
using InkCanvas.Host.Contracts;

namespace InkCanvas.Modules.CloudSync;

internal sealed partial class CloudSyncService
{
    internal void RegisterAssistant(IModuleContext context)
    {
        const string owner = "inkcanvas.cloud-sync";
        string State() => JsonSerializer.Serialize(new { signedIn = !string.IsNullOrWhiteSpace(_state.UserId), enabled = _state.Enabled,
            preferences = _state.SyncPreferences, lastSync = _state.LastSyncUtc, pending = _state.Pending.Count, status = _status });
        AssistantPlugin.Context(context, owner, _ => Task.FromResult(State()));
        AssistantPlugin.Tool(context, new("cloud_sync_state", Loc.T("modules.other.cloudSync.assistant.stateDescription"), AssistantPlugin.EmptyParameters)
            { Owner = owner, ReadOnly = true }, (_, token) => { token.ThrowIfCancellationRequested(); return Task.FromResult(new AssistantToolResult(State())); });
        AssistantPlugin.Tool(context, new("cloud_sync_run", Loc.T("modules.other.cloudSync.assistant.runDescription"), AssistantPlugin.EmptyParameters)
            { Owner = owner }, async (_, token) =>
        {
            token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(_state.UserId)) throw new InvalidOperationException(Loc.T("modules.other.cloudSync.assistant.loginRequired"));
            if (!_state.Enabled && !_state.SyncPreferences) throw new InvalidOperationException(Loc.T("modules.other.cloudSync.assistant.enableRequired"));
            await SyncAsync(); return new(State());
        });
    }
}
