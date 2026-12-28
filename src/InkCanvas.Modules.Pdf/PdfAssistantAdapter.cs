using System.Text.Encodings.Web;
using System.Text.Json;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Localization;
using InkCanvas.Extensibility;
using InkCanvas.Host.Contracts;

namespace InkCanvas.Modules.Pdf;

internal sealed partial class PdfWorkspaceService
{
    private static readonly JsonSerializerOptions AssistantJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    internal void RegisterAssistant(IModuleContext context)
    {
        const string owner = "inkcanvas.pdf";
        AssistantPlugin.Context(context, owner, _ => Task.FromResult(_window?.AssistantState() ?? Loc.T("modules.pdf.assistant.readerNotOpen")));
        AssistantPlugin.Tool(context, new("open_pdf", "用 PDF 插件打开本地 PDF，省略 path 时由老师选择文件。", """
            {"type":"object","properties":{"path":{"type":"string"}},"additionalProperties":false}
            """) { Owner = owner, ChangesTarget = true }, async (args, token) =>
        {
            token.ThrowIfCancellationRequested();
            if (_busy) throw new InvalidOperationException(Loc.T("modules.pdf.assistant.busy"));
            bool opened = await OpenCoreAsync(args.TryGetProperty("path", out var path) ? path.GetString() : null, token, reportFailure: false);
            return opened && _window is { } window ? new(window.AssistantState()) : new(Loc.T("modules.pdf.assistant.openCancelled")) { IsError = true };
        });
        AssistantPlugin.Tool(context, new("pdf_read", "读取当前 PDF 的状态、指定页文字或搜索结果。page 从 1 开始，currentPageText 读取当前页文字，query 为全文搜索词。扫描页可用 pdf_capture 获取图像。", """
            {"type":"object","properties":{"page":{"type":"integer","minimum":1},"query":{"type":"string"},"currentPageText":{"type":"boolean"}},"additionalProperties":false}
            """) { Owner = owner, ReadOnly = true }, async (args, token) =>
        {
            var window = RequireWindow();
            if (args.TryGetProperty("query", out var query)) return new(await window.AssistantSearchAsync(query.GetString(), token));
            if (args.TryGetProperty("page", out var page)) return new(await window.AssistantReadPageAsync(page.GetInt32() - 1, token));
            if (args.TryGetProperty("currentPageText", out var current) && current.GetBoolean())
            {
                int index = window.PageIndex;
                string text = await window.AssistantReadPageAsync(index, token);
                return new(JsonSerializer.Serialize(new { page = index + 1, text,
                    note = string.IsNullOrWhiteSpace(text) ? Loc.T("modules.pdf.assistant.noText") : null }, AssistantJson));
            }
            return new(window.AssistantState());
        });
        AssistantPlugin.Tool(context, new("pdf_navigate", "跳转当前 PDF 的指定页，page 从 1 开始。", """
            {"type":"object","properties":{"page":{"type":"integer","minimum":1}},"required":["page"],"additionalProperties":false}
            """) { Owner = owner, ChangesTarget = true }, (args, token) =>
        {
            token.ThrowIfCancellationRequested();
            var window = RequireWindow(); window.AssistantGoToPage(args.GetProperty("page").GetInt32() - 1);
            return Task.FromResult(new AssistantToolResult(window.AssistantState()));
        });
        AssistantPlugin.Tool(context, new("pdf_capture", "获取当前 PDF 指定页的图像与墨迹批注，省略 page 使用当前页。", """
            {"type":"object","properties":{"page":{"type":"integer","minimum":1}},"additionalProperties":false}
            """) { Owner = owner, ReadOnly = true, RequiresImageInput = true }, async (args, token) =>
        {
            var window = RequireWindow(); int index = args.TryGetProperty("page", out var page) ? page.GetInt32() - 1 : window.PageIndex;
            return new(Loc.T("modules.pdf.assistant.pageSummary", index + 1), await window.AssistantCaptureAsync(index, token));
        });
        AssistantPlugin.Tool(context, new("pdf_save", "将当前 PDF 的墨迹批注保存到当前文件，结果反映实际保存状态。", AssistantPlugin.EmptyParameters)
            { Owner = owner }, async (_, token) =>
        {
            token.ThrowIfCancellationRequested(); bool saved = await RequireWindow().SaveAsync();
            return new(saved ? Loc.T("modules.pdf.assistant.saved") : Loc.T("modules.pdf.assistant.saveIncomplete")) { IsError = !saved };
        });
    }

    private PdfWindow RequireWindow() => !_disposed && _window is not null ? _window : throw new InvalidOperationException(Loc.T("modules.pdf.assistant.openFirst"));
}

public sealed partial class PdfWindow
{
    internal string AssistantState() => JsonSerializer.Serialize(new { file = FilePath, page = PageIndex + 1, pages = _layout.Count, editable = CanEdit, unsaved = IsDirty });
    internal Task<string> AssistantReadPageAsync(int index, CancellationToken token) => _file.ReadPageTextAsync(SourcePage(index), token);
    internal async Task<string> AssistantSearchAsync(string query, CancellationToken token)
    {
        if (!_file.PermitsCopy) throw new UnauthorizedAccessException(Loc.T("modules.pdf.file.viewOnly"));
        return JsonSerializer.Serialize((await _file.SearchAsync(query, token, _pageOrder))
            .Select(hit => new { page = _layout.PositionOf(hit.PageIndex) + 1, hit.Preview })
            .Where(hit => hit.page > 0).OrderBy(hit => hit.page).Take(80));
    }
    internal void AssistantGoToPage(int index)
    {
        if (Controller.HasActiveInteraction) throw new InvalidOperationException(Loc.T("modules.pdf.assistant.finishWriting"));
        OpenSourcePage(SourcePage(index));
    }
    private int SourcePage(int position) => !_closed && (uint)position < (uint)_layout.Count
        ? _layout.PageAt(position) : throw new ArgumentOutOfRangeException(nameof(position), Loc.T("modules.pdf.assistant.pageNotFound"));

    internal async Task<byte[]> AssistantCaptureAsync(int index, CancellationToken token)
    {
        if (!_file.PermitsCopy) throw new UnauthorizedAccessException(Loc.T("modules.pdf.file.viewOnly"));
        index = SourcePage(index);
        var page = _file.Pages[index];
        var expanded = DisplayGeometry(index);
        var display = expanded with { Rotation = expanded.Rotation + _pageRotations[index] };
        var lanes = SpacingLanes(index);
        double scale = Math.Min(1.5, 2048d / Math.Max(display.DipWidth, display.DipHeight));
        byte[] png = await _rasterizer.RenderAsync(index, page, new(0, 0, page.DipWidth, page.DipHeight), scale, token);
        token.ThrowIfCancellationRequested();
        var strokes = _controllers.TryGetValue(index, out var controller) ? controller.Document.Strokes : _file.GetInk(index);
        if (strokes.Count == 0 && page == display) return png;
        using var bitmap = await LoadBitmapAsync(png, token);
        using var target = new Microsoft.Graphics.Canvas.CanvasRenderTarget(bitmap.Device, (float)(display.DipWidth * scale), (float)(display.DipHeight * scale), 96);
        using var scene = new InkCanvas.Ink.Rendering.InkSceneRenderer();
        using (var draw = target.CreateDrawingSession())
        {
            draw.Clear(Microsoft.UI.Colors.White);
            var transform = expanded.TransformTo(display) * System.Numerics.Matrix3x2.CreateScale((float)scale);
            draw.Transform = transform;
            DrawSpacingBitmap(draw, bitmap, new(0, 0, page.DipWidth, page.DipHeight), page, lanes);
            foreach (var stroke in InkStroke.InDrawingOrder(strokes)) scene.Strokes.Draw(draw, stroke, transform);
        }
        using var output = new Windows.Storage.Streams.InMemoryRandomAccessStream();
        await target.SaveAsync(output, Microsoft.Graphics.Canvas.CanvasBitmapFileFormat.Png).AsTask(token);
        output.Seek(0); using var reader = new Windows.Storage.Streams.DataReader(output.GetInputStreamAt(0));
        await reader.LoadAsync((uint)output.Size).AsTask(token);
        var result = new byte[checked((int)output.Size)]; reader.ReadBytes(result); return result;
    }
}
