using System.Numerics;
using InkCanvas.Core.History;
using InkCanvas.Core.Ink;
using InkCanvas.Extensibility;
using InkCanvas.Host.Contracts;

namespace InkCanvas.App.Services;

public sealed partial class ShellController
{
    private IReadOnlyList<ExtensionCommand> _displayedExtensionCommands = Array.Empty<ExtensionCommand>();

    public IReadOnlyList<ExtensionCommand> ExtensionCommands
    {
        get
        {
            var commands = Services.Plugins.Commands.ToList();
            if (Services.Modules.HasExport<IVisualizerService>())
                commands.Add(new ExtensionCommand("inkcanvas.visualizer", "open", "视频展台", "预览摄像头、拍摄与扫描讲义"));
            if (Services.ModuleSettings.Pages.Any(page => page.Id == "inkcanvas.tool-profiles.settings"))
                commands.Add(new ExtensionCommand("inkcanvas.tool-profiles", "open", "工具方案", "保存和热切换书写配置"));
            if (Services.Modules.HasExport<Host.Contracts.IBoardLibraryService>()) commands.Add(new ExtensionCommand("inkcanvas.library", "open", "文稿库", "浏览文件夹、预览与打开白板文稿"));
            if (Services.Modules.HasExport<IInfiniteBoardService>()) commands.Add(new ExtensionCommand("inkcanvas.infinite-board", "open", "无边画布", "打开可自由平移和缩放的连续白板"));
            if (Services.Modules.HasExport<Host.Contracts.IPdfWorkspaceService>()) commands.AddRange(new[] {
            new ExtensionCommand("inkcanvas.pdf", "open", "打开 PDF", "查看 PDF 并将墨迹批注保存到文件"),
            new ExtensionCommand("inkcanvas.pdf", "import", "PDF 导入画板", "选择 PDF 页码并导入新画板页") });
            if (Services.Modules.HasExport<Host.Contracts.IAnalyticGeometryService>()) commands.Add(new ExtensionCommand("inkcanvas.analytic-geometry", "open", "解析几何", "数学工作区、代数计算、二维与三维联动作图"));
            if (Services.Settings.Advanced.EnableDeveloperOptions
                && Services.Modules.HasExport<Host.Contracts.IMathInkLabelerService>())
                commands.Add(new ExtensionCommand("inkcanvas.math-ink-labeler", "open", "手写数据标注", "采集、标注和合并数学公式矢量手写样本"));
            if (AiAssistantAvailable) commands.Add(new ExtensionCommand("inkcanvas.ai-assistant", "open", "AI 助手", "面向教师的通用 AI 助手与课堂工具调用"));
            return commands;
        }
    }

    private async Task StartPluginsAsync()
    {
        try { await Services.Plugins.StartEnabledAsync(new HashSet<string>(Services.ExtensionPreferences.EnabledPlugins)); }
        catch (Exception ex) { Core.Diagnostics.FileLog.WriteLogToFile("Plugin startup: " + ex.Message, Core.Diagnostics.LogType.Error); }
    }
    private void OnExtensionCommandsChanged()
    {
        _dispatcher.TryEnqueue(() =>
        {
            if (_disposed) return;
            _bar?.InvalidateSelectionPanel();
            var commands = ExtensionCommands.ToArray();
            if (_displayedExtensionCommands.SequenceEqual(commands)) return;
            _displayedExtensionCommands = commands;
            _spotlight?.SetAiAvailable(AiAssistantAvailable);
            _magnifier?.SetAiAvailable(AiAssistantAvailable);
            _bar?.ClosePanels(); _bar?.Bar.RefreshExtensionCommands();
            _board?.RefreshExtensionCommands();
        });
    }
    public async Task ExecuteExtensionCommandAsync(ExtensionCommand command)
    {
        // A menu or detached panel may outlive a module that stopped after it opened.
        if (!ExtensionCommands.Any(available => available.PluginId == command.PluginId && available.CommandId == command.CommandId))
        { OnExtensionCommandsChanged(); return; }
        if (command.PluginId == "inkcanvas.tool-profiles") { OpenSettingsPage("工具方案"); return; }
        if (command.PluginId == "inkcanvas.visualizer")
        {
            try { Services.Modules.GetExport<IVisualizerService>()?.Open(); }
            catch (Exception ex) { await NotifyAsync("视频展台", ex.GetBaseException().Message); }
            return;
        }
        if (command.PluginId == "inkcanvas.library")
        {
            Services.Modules.Invoke<Host.Contracts.IBoardLibraryService>(library => library.Open());
            return;
        }
        if (command.PluginId == "inkcanvas.infinite-board")
        {
            var service = Services.Modules.GetExport<IInfiniteBoardService>();
            if (service is null) return;
            try
            {
                if (_board is not null && !await _board.CloseWithArchiveAsync()) return;
                if (service.ActivateExisting()) return;
                if (_documentWorkspace is not null && !await _documentWorkspace.CloseAsync()) return;
                Services.Modules.GetExport<IInfiniteBoardService>()?.Open();
            }
            catch (Exception ex) { await NotifyAsync("无边画布", ex.GetBaseException().Message); }
            return;
        }
        if (command.PluginId == "inkcanvas.ai-assistant")
        {
            OpenAiAssistant();
            return;
        }
        if (command.PluginId == "inkcanvas.analytic-geometry")
        {
            try { Services.Modules.GetExport<Host.Contracts.IAnalyticGeometryService>()?.Open(); }
            catch (Exception ex) { await NotifyAsync("解析几何", ex.GetBaseException().Message); }
            return;
        }
        if (command.PluginId == "inkcanvas.math-ink-labeler")
        {
            try { Services.Modules.GetExport<Host.Contracts.IMathInkLabelerService>()?.Open(); }
            catch (Exception ex) { await NotifyAsync("手写数据标注", ex.GetBaseException().Message); }
            return;
        }
        if (command.PluginId == "inkcanvas.pdf")
        {
            if (command.CommandId == "open") await OpenPdfAsync();
            else if (command.CommandId == "import")
            {
                try { var pdf = Services.Modules.GetExport<Host.Contracts.IPdfWorkspaceService>(); if (pdf is not null) await pdf.ImportToBoardAsync(); }
                catch (Exception ex) { await NotifyAsync("PDF 导入失败", ex.GetBaseException().Message); }
            }
            return;
        }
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
            var result = await Services.Plugins.ExecuteAsync(command.PluginId, command.CommandId, context);
            if (_disposed || ActiveController != controller || canvasChanged || controller.ViewTransform != originalView
                || controller.HasActiveInteraction || controller.Playback is not null) return;
            var strokes = new List<InkStroke>();
            long layer = controller.NextLayerOrder();
            foreach (var item in result.Strokes)
            {
                var stroke = new InkStroke(new StrokeAttributes { BaseWidth = item.Width, Color = InkColor.FromPackedArgb(item.Argb), TaperKind = TaperKind.None }) { LayerOrder = layer++ };
                foreach (var point in item.Points) stroke.AddPoint(point.X, point.Y);
                stroke.Complete(); stroke.Transform(inverse); strokes.Add(stroke);
            }
            if (strokes.Count > 0)
            {
                controller.Document.AddRange(strokes);
                controller.History.Push(new DelegateAction(command.Title, () => controller.Document.AddRange(strokes), () => controller.Document.RemoveAll(strokes)));
            }
            if (!string.IsNullOrWhiteSpace(result.Notification)) await NotifyAsync(command.Title, result.Notification);
        }
        catch (Exception ex)
        {
            Core.Diagnostics.FileLog.WriteLogToFile("Plugin command " + command.PluginId + "/" + command.CommandId + ": " + ex.Message, Core.Diagnostics.LogType.Error);
            if (!_disposed) await NotifyAsync("插件命令执行失败", ex.GetBaseException().Message);
        }
        finally
        {
            controller.Document.Changed -= InvalidateCanvas;
            controller.ElementsChanged -= InvalidateCanvas;
            controller.PlaybackChanged -= InvalidateCanvas;
        }
    }
}
