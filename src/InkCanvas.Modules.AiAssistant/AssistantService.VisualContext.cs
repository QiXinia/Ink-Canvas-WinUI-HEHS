using System.Text.Json;
using InkCanvas.Core.Localization;
using InkCanvas.Extensibility;
using InkCanvas.Features.AiAssistant;
using InkCanvas.Host.Contracts;
using InkCanvas.Platform.System;

namespace InkCanvas.Modules.AiAssistant;

internal sealed partial class AssistantService
{
    private const string ReadVisualTool = "read_visual_context";
    private static readonly JsonElement EmptyVisualArguments = JsonSerializer.SerializeToElement(new { });
    private static readonly JsonElement WorkspaceTextArguments = JsonSerializer.SerializeToElement(new { sourceText = true });
    private int _toolImagesAvailable;

    public Task OpenRegionAsync(ScreenRect rect) =>
        OpenCapturedRegionAsync(() => AssistantCapture.CapturePngAsync(rect.X, rect.Y, rect.Width, rect.Height));

    private async Task OpenCapturedRegionAsync(Func<Task<byte[]>> capture)
    {
        if (_disposed) return;
        EnsureWorkspace();
        var workspace = _workspace;
        var chat = workspace.Active;
        int generation = _generation;
        // Freeze the exact pixels the teacher selected before the assistant window is shown.
        var png = await capture();
        if (_disposed || generation != _generation || !ReferenceEquals(workspace, _workspace)
            || !ReferenceEquals(chat, workspace.Active)) return;
        Open();
        if (png.Length == 0)
        {
            _window?.ReportError(Loc.T("modules.ai.visualContext.screenshotFailed"));
            return;
        }
        _window?.ReportError("");
        _window?.AddAttachment(new()
        {
            Label = Loc.T("modules.ai.visualContext.selection"), VisualKind = "screen-region",
            ReadVisualAsync = (image, _) => Task.FromResult(image
                ? new AssistantToolResult(Loc.T("modules.ai.visualContext.teacherSelectedRegion"), png)
                : new AssistantToolResult("此选区是屏幕画面，无法直接提取文字。如需识别内容，请用 detail=image 读取图像。")),
        });
    }

    private void ReferenceWorkspace()
    {
        var target = _canvasHost.CaptureTarget();
        var board = _host.CaptureBoard;
        int page = board.CurrentIndex;
        bool boardTarget = target.Kind is "board" or "sideboard";
        bool documentTarget = target.Kind == "document";
        var source = target.Kind == "screen" ? _host.Source : null;
        bool slideTarget = source is { SlideId: > 0, SlideIndex: > 0 };
        string label = target.Kind switch
        {
            "board" => Loc.T("modules.ai.visualContext.whiteboardPage", page + 1),
            "sideboard" => Loc.T("modules.ai.visualContext.boardInBoardPage", page + 1),
            "document" => Loc.T("modules.ai.visualContext.currentDocument"),
            _ => slideTarget ? Loc.T("modules.ai.visualContext.coursewarePage", source.SlideIndex) : Loc.T("modules.ai.visualContext.currentAnnotationWorkspace"),
        };
        Guid document = _host.Board.DocumentId;
        bool IsCurrent() => document == _host.Board.DocumentId && _canvasHost.IsCurrent(target)
            && (!boardTarget || ReferenceEquals(board, _host.CaptureBoard) && page == board.CurrentIndex
                && ReferenceEquals(board.Current, target.Controller))
            && (!slideTarget || _host.Source is { } current && current.PresentationId == source.PresentationId
                && current.Presentation == source.Presentation && current.SlideId == source.SlideId);
        _window?.AddAttachment(new()
        {
            Label = label,
            VisualKind = boardTarget ? "board" : documentTarget ? "document" : slideTarget ? "slide" : "workspace",
            ReadVisualAsync = async (image, token) =>
            {
                if (!IsCurrent()) return new(Loc.T("modules.ai.visualContext.workspaceChanged")) { IsError = true };
                if (image && !boardTarget && !documentTarget && !slideTarget)
                    return new(Loc.T("modules.ai.visualContext.desktopNeedsSpotlight")) { IsError = true };
                string tool = image ? "capture_canvas" : "read_workspace";
                var arguments = image ? EmptyVisualArguments : WorkspaceTextArguments;
                if (slideTarget)
                {
                    tool = image ? "office_ppt_capture" : "office_ppt_read";
                    arguments = image ? JsonSerializer.SerializeToElement(new { presentationId = source.PresentationId, slideId = source.SlideId })
                        : JsonSerializer.SerializeToElement(new { presentationId = source.PresentationId, page = source.SlideIndex, slideId = source.SlideId });
                }
                var result = await _host.Tools.ExecuteAsync(tool, arguments, token);
                return IsCurrent() ? result : new(Loc.T("modules.ai.visualContext.workspaceChangedDuringRead")) { IsError = true };
            },
        });
    }

    private void RegisterVisualContextTool(IModuleContext context)
    {
        AssistantPlugin.Tool(context, new(ReadVisualTool, "读取本轮引用的白板、文档、课件或屏幕选区。attachment 为引用索引。detail=text 获取可用的文字或结构，只有解读手写、图形、版式或屏幕区域时才用 detail=image。", """
            {"type":"object","properties":{"attachment":{"type":"integer","minimum":0},"detail":{"type":"string","enum":["text","image"]}},"required":["attachment"],"additionalProperties":false}
            """) { Owner = "inkcanvas.ai-assistant", ReadOnly = true, ExposeViaMcp = false }, async (args, token) =>
        {
            token.ThrowIfCancellationRequested();
            int index = args.GetProperty("attachment").GetInt32();
            string detail = args.TryGetProperty("detail", out var value) ? value.GetString() : "text";
            if (detail is not ("image" or "text")) throw new ArgumentException(Loc.T("modules.ai.visualContext.invalidDetail"));
            var turn = _activeTurn;
            if (turn is null || (uint)index >= (uint)turn.Attachments.Count || !turn.Attachments[index].IsVisualReference)
                return new(Loc.T("modules.ai.visualContext.noReferenceThisTurn")) { IsError = true };
            var reference = turn.Attachments[index];
            if (reference.ReadVisualAsync is null)
                return new(Loc.T("modules.ai.visualContext.referenceExpired")) { IsError = true };
            if (detail == "image" && _toolImagesAvailable == 0)
                return new(Loc.T("modules.ai.visualContext.imageUnavailable")) { IsError = true };
            return await reference.ReadVisualAsync(detail == "image", token);
        });
    }

    private IReadOnlyList<AssistantToolDefinition> SelectAgentTools(AssistantChatTurn turn, string query, bool sendImages,
        int budget, IReadOnlySet<string> activated, IReadOnlySet<string> discovered = null)
    {
        if (!_preferences.ToolsEnabled || _host.Tools is not { } registry) return Array.Empty<AssistantToolDefinition>();
        bool hasReference = turn.Attachments.Any(attachment => attachment.IsVisualReference && attachment.ReadVisualAsync is not null);
        return AssistantToolSelection.Select(registry.Definitions.Where(tool => (sendImages || !tool.RequiresImageInput)
            && (hasReference || tool.Name != ReadVisualTool)).ToArray(), query, budget, activated, discovered);
    }
}
