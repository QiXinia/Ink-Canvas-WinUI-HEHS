using System.Text.Encodings.Web;
using System.Text.Json;
using InkCanvas.Core.Localization;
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
        AssistantPlugin.Tool(context, new("infinite_board_read", Loc.T("modules.infinite.assistant.readDescription"),
            AssistantPlugin.EmptyParameters) { Owner = owner, ReadOnly = true }, (_, token) =>
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(new AssistantToolResult(State()));
        });
        AssistantPlugin.Tool(context, new("infinite_board_capture", Loc.T("modules.infinite.assistant.captureDescription"),
            AssistantPlugin.EmptyParameters) { Owner = owner, ReadOnly = true, RequiresImageInput = true }, async (_, token) =>
        {
            var window = _window ?? throw new InvalidOperationException(Loc.T("modules.infinite.assistant.openFirst"));
            var image = await window.RenderAssistantViewportAsync(token);
            return image is { Length: > 0 } && ReferenceEquals(window, _window)
                ? new(Loc.T("modules.infinite.assistant.visibleArea"), image) : new(Loc.T("modules.infinite.assistant.viewUnavailable")) { IsError = true };
        });
        AssistantPlugin.Tool(context, new("infinite_board_edit", Loc.T("modules.infinite.assistant.editDescription"),
            """
            {"type":"object","properties":{"action":{"type":"string","enum":["open","fit_content","add_text","add_note","add_formula"]},"documentId":{"type":"string"},"text":{"type":"string","maxLength":12000}},"required":["action"],"additionalProperties":false}
            """) { Owner = owner, ChangesTarget = true }, async (args, token) =>
        {
            token.ThrowIfCancellationRequested();
            string action = args.GetProperty("action").GetString();
            if (action == "open")
            {
                if (_window is null && !await host.CloseActiveDocumentAsync())
                    return new(Loc.T("modules.infinite.assistant.documentStillOpen")) { IsError = true };
                token.ThrowIfCancellationRequested();
                Open();
            }
            else
            {
                if (_window is null) throw new InvalidOperationException(Loc.T("modules.infinite.assistant.openFirst"));
                if (!args.TryGetProperty("documentId", out var id) || !id.TryGetGuid(out Guid documentId)) throw new ArgumentException(Loc.T("modules.infinite.assistant.documentIdRequired"));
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
        name = string.IsNullOrEmpty(_path) ? Loc.T("modules.infinite.window.untitled") : Path.GetFileName(_path),
        canEdit = CanChangeCanvas,
        zoom = ViewScale(Controller.ViewTransform),
        center = TryObjectCenter(out var center) ? (object)new { x = center.X, y = center.Y } : null,
        strokes = Controller.Document.Strokes.Count,
        objects = Controller.DrawingObjects.Count,
    };

    internal void ExecuteAssistantEdit(Guid documentId, string action, string content)
    {
        if (_board.DocumentId != documentId || !CanChangeCanvas || Controller.Playback is not null)
            throw new InvalidOperationException(Loc.T("modules.infinite.assistant.switched"));
        if (action == "fit_content") { FitContent(); return; }
        if (string.IsNullOrWhiteSpace(content) || content.Length > 12000)
            throw new ArgumentException(Loc.T("modules.infinite.assistant.emptyContent"));
        if (!TryObjectCenter(out var center)) throw new InvalidOperationException(Loc.T("modules.infinite.assistant.noObjectCenter"));
        string color = IsDarkPaper ? "#FFF5F6FA" : "#FF202024";
        bool applied;
        if (action == "add_formula")
        {
            if (!Core.Latex.LatexToMathML.TryConvert(content, out _, out string error)) throw new ArgumentException(error);
            applied = _board.AddNativeBoardObjects(Array.Empty<BoardTextObject>(), new[] { new BoardFormulaObject
            {
                Latex = content.Trim(), Source = "assistant", Width = 288, Height = 100, Color = color,
                Left = -144, Top = -50, TransformMatrix = [1, 0, 0, 1, center.X, center.Y],
            } }, Loc.T("modules.infinite.assistant.insertFormula"));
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
            applied = _board.AddNativeBoardObjects(new[] { text }, Array.Empty<BoardFormulaObject>(), note ? Loc.T("modules.infinite.assistant.insertNote") : Loc.T("modules.infinite.assistant.insertText"));
        }
        else throw new ArgumentException(Loc.T("modules.infinite.assistant.invalidAction"));
        if (!applied) throw new InvalidOperationException(Loc.T("modules.infinite.assistant.writeFailed"));
    }
}
