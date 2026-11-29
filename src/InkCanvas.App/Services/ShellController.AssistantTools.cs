using System.Numerics;
using System.Text.Json;
using InkCanvas.Core.Ink;
using InkCanvas.Core.AiAssistant;
using InkCanvas.Ink;
using InkCanvas.Features.Board;
using InkCanvas.Host.Contracts;

namespace InkCanvas.App.Services;

public sealed partial class ShellController
{
    private void RegisterAssistantTools()
    {
        var registry = Services.AssistantTools;
        RegisterOfficeTeachingTools(registry);
        const string empty = """{"type":"object","properties":{},"additionalProperties":false}""";
        void Add(string name, string description, string schema, Func<JsonElement, AssistantToolResult> run)
            => registry.Register(new(name, description, schema) { ChangesTarget = name == "board_page" }, (args, token) => { token.ThrowIfCancellationRequested(); return Task.FromResult(run(args)); });
        registry.Register(new("read_workspace", "读取当前工作区、白板文本及公式、选区、课件和插件命令。offset 从 0 开始按 nextOffset 分页，对象坐标为画布坐标。sourceText 优先读取当前材料的文字。", """
            {"type":"object","properties":{"offset":{"type":"integer","minimum":0},"limit":{"type":"integer","minimum":1,"maximum":100},"includeTools":{"type":"boolean"},"sourceText":{"type":"boolean"}},"additionalProperties":false}
            """) { ReadOnly = true }, async (args, token) =>
        {
            int offset = args.TryGetProperty("offset", out var first) ? first.GetInt32() : 0;
            int limit = args.TryGetProperty("limit", out var requested) ? requested.GetInt32() : 12;
            ArgumentOutOfRangeException.ThrowIfNegative(offset);
            if (limit is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(limit));
            var canvasHost = new CanvasToolsHost(this);
            var target = canvasHost.CaptureTarget();
            bool sourceText = args.TryGetProperty("sourceText", out var preferText) && preferText.GetBoolean();
            if (sourceText && target.Kind == "document" && _documentWorkspace is not IInfiniteBoardWorkspace)
            {
                var result = await registry.ExecuteAsync("pdf_read", JsonSerializer.SerializeToElement(new { currentPageText = true }), token);
                return canvasHost.IsCurrent(target) ? result : new("PDF 或页面已切换，请重新读取。") { IsError = true };
            }
            var controller = ActiveController;
            var host = new AssistantHost(this);
            var source = !sourceText && offset == 0 ? host.Source : null;
            var board = host.CaptureBoard;
            var selectable = controller.GetSelectableElements?.Invoke() ?? Array.Empty<ISelectionElement>();
            var elements = selectable as IReadOnlyCollection<ISelectionElement> ?? selectable.ToArray();
            var strokes = controller.Document.Strokes;
            var selected = controller.Selection.ToHashSet();
            int total = Math.Max(strokes.Count, elements.Count);
            return new(JsonSerializer.Serialize(new
            {
                kind = target.Kind,
                document = !DocumentActive ? null : _documentWorkspace is IInfiniteBoardWorkspace ? "infinite_board" : "pdf",
                page = board.CurrentIndex + 1,
                pageCount = board.PageCount,
                pages = Enumerable.Range(0, board.PageCount).Skip(offset).Take(limit).Select(index => new { page = index + 1, name = board.PageName(index) }),
                nextOffset = Math.Max(total, board.PageCount) - offset > limit ? (int?)(offset + limit) : null,
                strokeCount = strokes.Count,
                objectCount = elements.Count,
                selectedStrokeCount = selected.Count,
                selectedObjectCount = controller.SelectedElements.Count,
                plugins = ExtensionCommands.Where(command => command.PluginId != "inkcanvas.ai-assistant")
                    .Select(command => new { plugin = command.PluginId, command = command.CommandId, command.Title, command.Description }),
                strokes = strokes.Skip(offset).Take(limit).Select(stroke => new { stroke.Id, stroke.Bounds, selected = selected.Contains(stroke) }),
                objects = elements.Skip(offset).Take(limit).Select(element => new
                {
                    element.Id, element.Bounds,
                    selected = controller.SelectedElements.Contains(element),
                    title = element is IBoardTextElement title ? AssistantTextPreview(title.Title, 80) : null,
                    text = element is IBoardTextElement text ? AssistantTextPreview(text.Content, 320) : null,
                    latex = element is IBoardFormulaElement formula ? AssistantTextPreview(formula.Latex, 320) : null,
                }),
                course = source is null ? null : BuildSlideContext(source.SlideId, source.SlideIndex),
                tools = args.TryGetProperty("includeTools", out var include) && include.GetBoolean()
                    ? registry.Definitions.Where(tool => tool.ExposeViaMcp && !tool.Owner.StartsWith("mcp:", StringComparison.Ordinal))
                        .Select(tool => new { tool.Name, tool.Description, tool.Owner }) : null,
            }, AssistantToolJson));
        });
        Add("board_page", "管理白板页面。action 为 add、go、rename、duplicate、move，page 为从 1 开始的页码，name 为页面名称，target 为移动目标页码。", """
            {"type":"object","properties":{"action":{"type":"string","enum":["add","go","rename","duplicate","move"]},"page":{"type":"integer","minimum":1},"name":{"type":"string"},"target":{"type":"integer","minimum":1}},"required":["action"],"additionalProperties":false}
            """, args =>
        {
            if (_board is null) ToggleBoard();
            var board = new AssistantHost(this).CaptureBoard;
            int page = args.TryGetProperty("page", out var index) ? index.GetInt32() - 1 : board.CurrentIndex;
            if (page < 0 || page >= board.PageCount) throw new ArgumentException("页码不存在。");
            bool success = true;
            switch (args.GetProperty("action").GetString())
            {
                case "add": success = board.InsertPageAfterCurrent(); break;
                case "go": board.GoTo(page); break;
                case "rename": success = board.RenamePage(page, args.GetProperty("name").GetString()); break;
                case "duplicate": board.GoTo(page); success = board.DuplicateCurrentPage(); break;
                case "move": success = board.MovePage(page, args.GetProperty("target").GetInt32() - 1); break;
                default: throw new ArgumentException("页面操作无效。");
            }
            return new(JsonSerializer.Serialize(new { success, page = board.CurrentIndex + 1, pages = board.PageCount }));
        });
        Add("edit_canvas", "操作当前画布，undo 撤销，redo 重做，delete_selection 删除选区，transform_selection 平移缩放选区。", """
            {"type":"object","properties":{"action":{"type":"string","enum":["undo","redo","delete_selection","transform_selection"]},"dx":{"type":"number"},"dy":{"type":"number"},"scale":{"type":"number","minimum":0.05,"maximum":20}},"required":["action"],"additionalProperties":false}
            """, args =>
        {
            var target = new CanvasToolsHost(this).CaptureTarget();
            var controller = target.Controller;
            if (!target.CanEdit || controller.HasActiveInteraction || controller.Playback is not null) throw new InvalidOperationException("画布当前不可编辑。");
            switch (args.GetProperty("action").GetString())
            {
                case "undo": controller.Undo(); break;
                case "redo": controller.Redo(); break;
                case "delete_selection": if (!controller.HasSelection) throw new InvalidOperationException("尚未选中对象。"); controller.DeleteSelection(); break;
                case "transform_selection":
                    if (!controller.HasSelection) throw new InvalidOperationException("尚未选中对象。");
                    float dx = Number(args, "dx", 0), dy = Number(args, "dy", 0), scale = Number(args, "scale", 1);
                    if (scale is < .05f or > 20f) throw new ArgumentException("缩放比例无效。");
                    var center = controller.SelectionBounds.Center;
                    controller.TransformSelectionUndoable(Matrix3x2.CreateScale(scale, center) * Matrix3x2.CreateTranslation(dx, dy), "AI 调整选区");
                    break;
                default: throw new ArgumentException("画布操作无效。");
            }
            return new("操作已完成。");
        });
        Add("draw_paths", "在当前画布创建可编辑的线段或多段线。paths 为二维点数组，每条路径至少两个点，坐标单位 DIP。", """
            {"type":"object","properties":{"paths":{"type":"array","maxItems":100,"items":{"type":"array","minItems":2,"maxItems":1000,"items":{"type":"array","minItems":2,"maxItems":2,"items":{"type":"number"}}}},"width":{"type":"number","minimum":0.5,"maximum":20}},"required":["paths"],"additionalProperties":false}
            """, args =>
        {
            var paths = args.GetProperty("paths");
            if (paths.GetArrayLength() is < 1 or > 100) throw new ArgumentException("路径数量无效。");
            float width = Number(args, "width", 2);
            if (width is < .5f or > 20) throw new ArgumentException("线宽无效。");
            var strokes = paths.EnumerateArray().Select(path =>
            {
                if (path.GetArrayLength() is < 2 or > 1000) throw new ArgumentException("路径点数无效。");
                var stroke = new InkStroke(new StrokeAttributes { BaseWidth = width, Color = ActiveController.Document.Strokes.LastOrDefault()?.Attributes.Color ?? InkColor.FromPackedArgb(0xff4687ff) });
                stroke.RestorePoints(path.EnumerateArray().Select(point =>
                {
                    float x = point[0].GetSingle(), y = point[1].GetSingle();
                    if (!float.IsFinite(x) || !float.IsFinite(y) || Math.Abs(x) > 100000 || Math.Abs(y) > 100000) throw new ArgumentException("坐标无效。");
                    return new InkPoint(x, y, .5f, width, 0);
                }));
                stroke.Complete(); return stroke;
            }).ToArray();
            var host = new CanvasToolsHost(this);
            var target = host.CaptureTarget();
            bool success = host.CommitShape(target, strokes);
            if (success) host.EnsureVisible(target);
            return new(success ? "已创建图形，可在画布上编辑或撤销。" : "画布当前不可编辑。");
        });
        Add("open_project_tool", "打开应用提供的课堂工具或已安装插件。timer 计时器，lottery 点名，roster 名单管理，spotlight 聚光灯，magnifier 放大镜。", """
            {"type":"object","properties":{"tool":{"type":"string","enum":["timer","lottery","roster","spotlight","magnifier"]}},"required":["tool"],"additionalProperties":false}
            """, args =>
        {
            switch (args.GetProperty("tool").GetString())
            {
                case "timer": OpenTimer(); break;
                case "lottery": OpenLottery(); break;
                case "roster": OpenSettingsPage("抽奖与点名"); break;
                case "spotlight": OpenSpotlight(); break;
                case "magnifier": OpenMagnifier(); break;
                default: throw new ArgumentException("工具名称无效。");
            }
            return new("已调用工具入口。请在打开的工具中继续操作。");
        });
        registry.Register(new("capture_canvas", "渲染当前白板、板中板、PDF 页面或无边画布的图像。用于阅读手写、图形或版式。文字优先使用 read_workspace、pdf_read。", empty)
            { ReadOnly = true, RequiresImageInput = true }, async (_, token) =>
            {
                var host = new CanvasToolsHost(this);
                var target = host.CaptureTarget();
                if (target.Kind == "document")
                {
                    string tool = _documentWorkspace is IInfiniteBoardWorkspace ? "infinite_board_capture" : "pdf_capture";
                    var result = await registry.ExecuteAsync(tool, JsonSerializer.SerializeToElement(new { }), token);
                    return host.IsCurrent(target) ? result : new("文档或页面已切换，请重新读取。") { IsError = true };
                }
                if (target.Kind is not ("board" or "sideboard"))
                    return new("当前没有活动白板。PDF、课件与屏幕选区请使用相应的读取工具。") { IsError = true };
                var board = new AssistantHost(this).CaptureBoard;
                int index = board.CurrentIndex;
                Guid documentId = board.DocumentId;
                var png = await BoardPreview.RenderAsync(board, index, token);
                return host.IsCurrent(target) && board.DocumentId == documentId && board.CurrentIndex == index ? new($"当前白板第 {index + 1} 页。", png)
                    : new("画布或页面已切换，请重新截图。") { IsError = true };
            });
        registry.Register(new("present_board_plan", "生成、写入或整理白板板书。整理前用 read_workspace 读取原生内容，遇到手写或需核对版式时调用 capture_canvas，再提供 originals 和 warnings。文字及 LaTeX 公式以可编辑对象呈现，经教师确认后写入。", """
            {"type":"object","properties":{
                "instruction":{"type":"string"},
                "originals":{"type":"array","items":{"type":"string"}},
                "warnings":{"type":"array","items":{"type":"string"}},
                "confidence":{"type":"number","minimum":0,"maximum":1},
                "blocks":{"type":"array","minItems":1,"maxItems":64,"items":{
                    "type":"object","properties":{
                        "kind":{"type":"string","enum":["text","wordList","poem","summary","formula"]},
                        "title":{"type":"string"},"text":{"type":"string"},"latex":{"type":"string"},
                        "lines":{"type":"array","items":{"type":"string"}},
                        "confidence":{"type":"number","minimum":0,"maximum":1}
                    },"required":["kind"],"additionalProperties":false
                }}
            },"required":["blocks"],"additionalProperties":false}
            """) { ChangesTarget = true }, async (args, token) =>
        {
            if (!AssistantBoardPlan.TryParse(args.GetRawText(), out var plan, out var error))
                return new(error) { IsError = true };
            var window = ActiveBoardWindow;
            if (window is null)
                return new("请先打开要写入的白板或板中板。") { IsError = true };
            var host = new CanvasToolsHost(this);
            var target = host.CaptureTarget();
            string instruction = args.TryGetProperty("instruction", out var text) && text.ValueKind == JsonValueKind.String ? text.GetString() : "";
            return new(await window.PreviewBoardPlanAsync(plan, instruction, () => host.IsCurrent(target), token));
        });
        registry.Register(new("invoke_plugin_command", "调用 read_workspace 返回的可用插件命令。需使用实际的 plugin 和 command 标识。可打开文稿库、PDF、解析几何及其他已安装插件。", """
            {"type":"object","properties":{"plugin":{"type":"string"},"command":{"type":"string"}},"required":["plugin","command"],"additionalProperties":false}
            """) { ChangesTarget = true }, async (args, token) =>
        {
            token.ThrowIfCancellationRequested();
            string plugin = args.GetProperty("plugin").GetString(), commandId = args.GetProperty("command").GetString();
            if (plugin == "inkcanvas.ai-assistant") throw new ArgumentException("助手已经打开。");
            var command = ExtensionCommands.FirstOrDefault(item => item.PluginId == plugin && item.CommandId == commandId)
                ?? throw new InvalidOperationException("插件命令当前不可用。");
            await ExecuteExtensionCommandAsync(command);
            return new("已执行插件入口。" + command.Title);
        });
    }

    private static float Number(JsonElement args, string name, float fallback)
    {
        float value = args.TryGetProperty(name, out var field) ? field.GetSingle() : fallback;
        return float.IsFinite(value) ? value : throw new ArgumentException("数值必须有限。");
    }

    private static string AssistantTextPreview(string text, int limit)
    {
        if (text is null || text.Length <= limit) return text;
        int length = char.IsHighSurrogate(text[limit - 1]) ? limit - 1 : limit;
        return text[..length] + "…";
    }
}
