using System.Numerics;
using InkCanvas.Core.History;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Localization;
using InkCanvas.Extensibility;
using InkCanvas.Host.Contracts;

namespace InkCanvas.App.Services;

public sealed partial class ShellController
{
    private IReadOnlyList<ExtensionCommand> _displayedExtensionCommands = Array.Empty<ExtensionCommand>();

    private IReadOnlyList<ExtensionCommand> _moduleCommands;
    private IReadOnlyList<ExtensionCommand> _pluginCommands;
    private IReadOnlyList<ExtensionCommand> _extensionCommands = Array.Empty<ExtensionCommand>();

    public IReadOnlyList<ExtensionCommand> ExtensionCommands
    {
        get
        {
            var modules = Services.Modules.Commands;
            var plugins = Services.Plugins.Commands;
            if (!ReferenceEquals(modules, _moduleCommands) || !ReferenceEquals(plugins, _pluginCommands))
            {
                _moduleCommands = modules;
                _pluginCommands = plugins;
                _extensionCommands = Array.AsReadOnly(plugins.Concat(modules).ToArray());
            }
            return _extensionCommands;
        }
    }

    private async Task StartPluginsAsync()
    {
        try { await Services.Plugins.StartAuthorizedAsync(Services.ExtensionPreferences, Services.Modules); }
        catch (Exception ex) { Core.Diagnostics.FileLog.WriteLogToFile("Plugin startup: " + ex.Message, Core.Diagnostics.LogType.Error); }
    }
    private void OnExtensionCommandsChanged()
    {
        _dispatcher.TryEnqueue(() =>
        {
            if (_disposed) return;
            _bar?.InvalidateSelectionPanel();
            var commands = ExtensionCommands;
            if (_displayedExtensionCommands.SequenceEqual(commands, ReferenceEqualityComparer.Instance)) return;
            _displayedExtensionCommands = commands;
            _spotlight?.SetAiAvailable(AiAssistantAvailable);
            _magnifier?.SetAiAvailable(AiAssistantAvailable);
            _bar?.ClosePanels(); _bar?.Bar.RefreshExtensionCommands();
            _board?.RefreshExtensionCommands();
        });
    }
    public async Task ExecuteExtensionCommandAsync(ExtensionCommand command)
    {
        if (Services.Modules.TryExecuteCommand(command, out var execution))
        {
            try { await execution; }
            catch (Exception ex)
            {
                Core.Diagnostics.FileLog.WriteLogToFile("Module command " + command.PluginId + "/" + command.CommandId + ": " + ex.Message);
                if (!_disposed) await NotifyAsync(command.Title, ex.GetBaseException().Message);
            }
            return;
        }
        if (!Services.Plugins.Commands.Any(available => ReferenceEquals(available, command))) return;
        var controller = ActiveController;
        if (controller.HasActiveInteraction || controller.Playback is not null) return;
        if (!Matrix3x2.Invert(controller.ViewTransform, out var inverse)) return;
        var originalView = controller.ViewTransform;
        bool canvasChanged = false;
        void InvalidateCanvas() => canvasChanged = true;
        controller.Document.Changed += InvalidateCanvas;
        controller.ElementsChanged += InvalidateCanvas;
        controller.PlaybackChanged += InvalidateCanvas;
        var context = new PluginCommandContext(controller.ViewCenter.X * 2, controller.ViewCenter.Y * 2, _board is null ? "screen" : "board");
        try
        {
            var executionResult = await Services.Plugins.ExecuteAuthorizedAsync(command, context);
            if (_disposed || ActiveController != controller || canvasChanged || controller.ViewTransform != originalView
                || controller.HasActiveInteraction || controller.Playback is not null) return;
            var strokes = new List<InkStroke>();
            foreach (var item in executionResult.Result.Strokes)
            {
                var stroke = new InkStroke(new StrokeAttributes { BaseWidth = item.Width, Color = InkColor.FromPackedArgb(item.Argb), TaperKind = TaperKind.None });
                foreach (var point in item.Points) stroke.AddPoint(point.X, point.Y);
                stroke.Complete(); stroke.Transform(inverse); strokes.Add(stroke);
            }
            Task notification = Task.CompletedTask;
            if (!executionResult.Authorization.TryApply(() =>
            {
                if (strokes.Count > 0)
                {
                    long layer = controller.NextLayerOrder();
                    foreach (var stroke in strokes) stroke.LayerOrder = layer++;
                    controller.Document.AddRange(strokes);
                    controller.History.Push(new DelegateAction(command.Title, () => controller.Document.AddRange(strokes), () => controller.Document.RemoveAll(strokes)));
                }
                if (!string.IsNullOrWhiteSpace(executionResult.Result.Notification))
                    notification = NotifyAsync(command.Title, executionResult.Result.Notification);
            })) return;
            await notification;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Core.Diagnostics.FileLog.WriteLogToFile("Plugin command " + command.PluginId + "/" + command.CommandId + ": " + ex.Message, Core.Diagnostics.LogType.Error);
            if (!_disposed) await NotifyAsync(Loc.T("app.notice.pluginFailed.title"), ex.GetBaseException().Message);
        }
        finally
        {
            controller.Document.Changed -= InvalidateCanvas;
            controller.ElementsChanged -= InvalidateCanvas;
            controller.PlaybackChanged -= InvalidateCanvas;
        }
    }
}
