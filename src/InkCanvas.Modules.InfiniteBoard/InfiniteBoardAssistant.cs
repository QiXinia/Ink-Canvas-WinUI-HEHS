using System.Text.Encodings.Web;
using System.Text.Json;
using InkCanvas.Extensibility;
using InkCanvas.Features.Board.AiObjects;
using InkCanvas.Host.Contracts;
using InkCanvas.Ink.Rendering;
using Microsoft.Graphics.Canvas;

namespace InkCanvas.Modules.InfiniteBoard;

internal sealed partial class InfiniteBoardService
{
    private static readonly JsonSerializerOptions AssistantJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    internal void RegisterAssistantTools(IModuleContext context)
    {
        const string owner = "inkcanvas.infinite-board";
        string State() => JsonSerializer.Serialize(_window?.ReadAssistantState() ?? new { open = false }, AssistantJson);
        AssistantPlugin.Context(context, owner, token => { token.ThrowIfCancellationRequested(); return Task.FromResult(State()); });
        AssistantPlugin.Tool(context, new("infinite_board_read", "读取无边画布的文档标识、缩放比例、视口中心和对象数量。",
            AssistantPlugin.EmptyParameters) { Owner = owner, ReadOnly = true }, (_, token) =>
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(new AssistantToolResult(State()));
        });
        AssistantPlugin.Tool(context, new("infinite_board_capture", "按需渲染无边画布的当前可见区域，用于读取手写和布局。",
            AssistantPlugin.EmptyParameters) { Owner = owner, ReadOnly = true, RequiresImageInput = true }, async (_, token) =>
        {
            var window = _window ?? throw new InvalidOperationException("请先打开无边画布。");
            var image = await window.RenderAssistantViewportAsync(token);
            return image is { Length: > 0 } && ReferenceEquals(window, _window)
                ? new("无边画布当前可见区域。", image) : new("无边画布视图不可用。") { IsError = true };
        });
        AssistantPlugin.Tool(context, new("infinite_board_edit", "打开无边画布 open，或对已读取的 documentId 执行 fit_content、add_text、add_note、add_formula。插入可编辑的文字、便签或 LaTeX 公式到视口中心。",
            """
            {"type":"object","properties":{"action":{"type":"string","enum":["open","fit_content","add_text","add_note","add_formula"]},"documentId":{"type":"string"},"text":{"type":"string","maxLength":12000}},"required":["action"],"additionalProperties":false}
            """) { Owner = owner, ChangesTarget = true }, async (args, token) =>
        {
            token.ThrowIfCancellationRequested();
            string action = args.GetProperty("action").GetString();
            if (action == "open")
            {
                if (_window is null && !await host.CloseActiveDocumentAsync())
                    return new("当前文稿仍然打开。") { IsError = true };
                token.ThrowIfCancellationRequested();
                Open();
            }
            else
            {
                if (_window is null) throw new InvalidOperationException("请先打开无边画布。");
                if (!args.TryGetProperty("documentId", out var id) || !id.TryGetGuid(out Guid documentId)) throw new ArgumentException("请提供读取到的 documentId。");
                _window.ExecuteAssistantEdit(documentId, action, args.TryGetProperty("text", out var value) ? value.GetString() : null);
            }
            return new(State());
        });
    }
}

internal sealed partial class InfiniteBoardWindow
{
    internal object ReadAssistantState() => new
    {
        open = !_closed,
        documentId = _board.DocumentId,
        name = string.IsNullOrEmpty(_path) ? "未命名" : Path.GetFileName(_path),
        canEdit = CanChangeCanvas,
        zoom = ViewScale(Controller.ViewTransform),
        center = TryObjectCenter(out var center) ? (object)new { x = center.X, y = center.Y } : null,
        strokes = Controller.Document.Strokes.Count,
        objects = Controller.DrawingObjects.Count,
    };

    internal void ExecuteAssistantEdit(Guid documentId, string action, string content)
    {
        if (_board.DocumentId != documentId || !CanChangeCanvas || Controller.Playback is not null)
            throw new InvalidOperationException("文档已切换或当前不可编辑，请重新读取无边画布状态。");
        if (action == "fit_content") { FitContent(); return; }
        if (string.IsNullOrWhiteSpace(content) || content.Length > 12000)
            throw new ArgumentException("图文内容为空或超过长度限制。");
        if (!TryObjectCenter(out var center)) throw new InvalidOperationException("当前视图无法定位对象。");
        string color = IsDarkPaper ? "#FFF5F6FA" : "#FF202024";
        bool applied;
        if (action == "add_formula")
        {
            if (!Core.Latex.LatexToMathML.TryConvert(content, out _, out string error)) throw new ArgumentException(error);
            applied = _board.AddNativeBoardObjects([], [new BoardFormulaObject
            {
                Latex = content.Trim(), Source = "assistant", Width = 288, Height = 100, Color = color,
                Left = -144, Top = -50, TransformMatrix = [1, 0, 0, 1, center.X, center.Y],
            }], "插入助教公式");
        }
        else if (action is "add_text" or "add_note")
        {
            bool note = action == "add_note";
            var text = new BoardTextObject
            {
                Content = content.ReplaceLineEndings("\n"), Source = "assistant", FontSize = 22, Width = note ? 264 : 360,
                Color = note ? "#FF202024" : color, BackgroundColor = note ? NoteColors[0] : null,
                TransformMatrix = [1, 0, 0, 1, center.X, center.Y],
            };
            float padding = note ? Math.Min(AiTextSceneRenderer.CardPadding, text.Width / 4) : 0;
            using var layout = AiTextLayoutBuilder.Build(CanvasDevice.GetSharedDevice(), AiTextRenderSpec.From(text), text.Width - padding * 2);
            text.Height = Math.Max(note ? 124 : 36, (layout?.TotalHeight ?? 0) + padding * 2 + 3);
            text.Left = -text.Width / 2;
            text.Top = -text.Height / 2;
            applied = _board.AddNativeBoardObjects([text], [], note ? "插入助教便签" : "插入助教板书");
        }
        else throw new ArgumentException("无边画布操作无效。");
        if (!applied) throw new InvalidOperationException("写入无边画布失败。");
    }
}
