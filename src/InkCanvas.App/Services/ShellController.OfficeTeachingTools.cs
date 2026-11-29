using System.Text.Encodings.Web;
using System.Text.Json;
using InkCanvas.Features.Office;
using InkCanvas.Host.Contracts;

namespace InkCanvas.App.Services;

public sealed partial class ShellController
{
    private readonly WordTeachingInterop _wordTeaching = new();
    private static readonly JsonSerializerOptions AssistantToolJson = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private void RegisterOfficeTeachingTools(IAssistantToolRegistry registry)
    {
        void Add(string name, string description, string schema, Func<JsonElement, object> execute, bool readOnly = false, bool changesTarget = false)
            => registry.Register(new(name, description, schema) { Owner = "office", ReadOnly = readOnly, ChangesTarget = changesTarget },
                (args, token) =>
                {
                    token.ThrowIfCancellationRequested();
                    var payload = JsonSerializer.SerializeToElement(execute(args), AssistantToolJson);
                    return Task.FromResult(new AssistantToolResult(payload.GetRawText()) { StructuredContent = payload });
                });

        Add("office_ppt_read", "通过 PowerPoint 或 WPS 演示读取当前课件。可指定从 1 开始的 page，field 选 text 或 notes，按 nextStart 读取余下文字。返回课件、幻灯片标识及当前放映状态。", """
            {"type":"object","properties":{"page":{"type":"integer","minimum":1},"field":{"type":"string","enum":["text","notes"]},"start":{"type":"integer","minimum":0},"presentationId":{"type":"string"},"slideId":{"type":"integer","minimum":1}},"additionalProperties":false}
            """, args =>
        {
            string field = OptionalString(args, "field") ?? "text";
            if (field is not ("text" or "notes")) throw new ArgumentException("field 须为 text 或 notes。");
            int? page = args.TryGetProperty("page", out var pageValue) ? pageValue.GetInt32() : null;
            int start = args.TryGetProperty("start", out var startValue) ? startValue.GetInt32() : 0;
            int? slideId = args.TryGetProperty("slideId", out var id) ? id.GetInt32() : null;
            var slide = Services.Ppt.ReadTeachingSlide(page, field == "notes", start, OptionalString(args, "presentationId"), slideId);
            var presentation = slide.Snapshot.Presentation;
            return new { presentationId = presentation.Identity, presentation = presentation.Name, pages = presentation.SlideCount,
                currentPage = slide.Snapshot.Slide?.Index, running = slide.Snapshot.IsSlideShowRunning,
                slide.SlideId, slide.Page, slide.Name, field, slide.Text, slide.NextStart };
        }, readOnly: true);

        registry.Register(new("office_ppt_capture", "按需渲染 PowerPoint/WPS 当前课件的一页图像，用于阅读示意图或版式。slideId 可用 office_ppt_read 获取，省略时读取当前页。", """
            {"type":"object","properties":{"presentationId":{"type":"string"},"slideId":{"type":"integer","minimum":1}},"additionalProperties":false}
            """) { Owner = "office", ReadOnly = true, RequiresImageInput = true }, async (args, token) =>
        {
            token.ThrowIfCancellationRequested();
            var snapshot = Services.Ppt.GetTeachingPresentation(OptionalString(args, "presentationId"));
            int slideId = args.TryGetProperty("slideId", out var slide) ? slide.GetInt32() : snapshot.Slide?.SlideId ?? 0;
            if (slideId <= 0) throw new InvalidOperationException("当前没有可读取的幻灯片，请使用有效的 slideId。");
            string path = Path.Combine(Path.GetTempPath(), "InkCanvas-Assistant-" + Guid.NewGuid().ToString("N") + ".png");
            try
            {
                if (!Services.Ppt.ExportSlidePreview(snapshot.Presentation, slideId, path, 1024))
                    return new("课件已切换或当前演示软件无法导出该页图像。") { IsError = true };
                byte[] image = await File.ReadAllBytesAsync(path, token);
                return new("幻灯片的静态图像，版式可能与当前动画状态不同。", image);
            }
            finally { if (File.Exists(path)) File.Delete(path); }
        });

        Add("office_ppt_goto", "在当前 PowerPoint 或 WPS 演示课件中跳到指定幻灯片，使用读取工具返回的 presentationId 和 slideId。", """
            {"type":"object","properties":{"presentationId":{"type":"string"},"slideId":{"type":"integer","minimum":1}},"required":["presentationId","slideId"],"additionalProperties":false}
            """, args =>
        {
            string id = RequiredOfficeText(args, "presentationId", 256);
            int slideId = args.GetProperty("slideId").GetInt32();
            Services.Ppt.GetTeachingPresentation(id);
            if (!_pptSession.GoToSlideId(slideId)) throw new InvalidOperationException("无法跳转到指定幻灯片。");
            return new { presentationId = id, slideId };
        }, changesTarget: true);

        Add("office_ppt_append_notes", "为已读取的 PowerPoint/WPS 幻灯片追加演讲者备注，例如讲稿、提问或讲解步骤。保留原备注。", """
            {"type":"object","properties":{"presentationId":{"type":"string"},"slideId":{"type":"integer","minimum":1},"text":{"type":"string","maxLength":12000}},"required":["presentationId","slideId","text"],"additionalProperties":false}
            """, args =>
        {
            string id = RequiredOfficeText(args, "presentationId", 256);
            int slideId = args.GetProperty("slideId").GetInt32();
            Services.Ppt.AppendTeachingNotes(id, slideId, RequiredOfficeText(args, "text", 12000));
            return new { presentationId = id, slideId, appended = true };
        });

        Add("office_ppt_add_slide", "在已读取的 PowerPoint/WPS 课件末尾添加一页可编辑的教学幻灯片，包含标题、按换行分段的正文和可选演讲者备注。", """
            {"type":"object","properties":{"presentationId":{"type":"string"},"title":{"type":"string","maxLength":160},"text":{"type":"string","maxLength":5000},"notes":{"type":"string","maxLength":12000}},"required":["presentationId","title","text"],"additionalProperties":false}
            """, args =>
        {
            string id = RequiredOfficeText(args, "presentationId", 256);
            string notes = OptionalString(args, "notes");
            if (notes?.Length > 12000) throw new ArgumentException("备注过长。");
            var slide = Services.Ppt.AppendTeachingSlide(id, RequiredOfficeText(args, "title", 160), RequiredOfficeText(args, "text", 5000), notes);
            return new { presentationId = id, slide.SlideId, slide.Page };
        }, changesTarget: true);

        Add("office_word_read", "通过 COM 读取当前 Word 或 WPS 文字文档的正文及选区。application 可选 word 或 wps。使用 nextStart 翻页，用返回的 id 和 selection.id 定位下一步写入。", """
            {"type":"object","properties":{"application":{"type":"string","enum":["word","wps"]},"start":{"type":"integer","minimum":0}},"additionalProperties":false}
            """, args => _wordTeaching.Read(OptionalString(args, "application"),
            args.TryGetProperty("start", out var start) ? start.GetInt32() : 0), readOnly: true);

        Add("office_word_edit", "在已读取的 Word/WPS 文档中追加正文 append，在选区末尾或插入点插入 insert，替换选区 replace_selection，或添加选区批注 comment_selection。除 append 外需要 selectionId。", """
            {"type":"object","properties":{"application":{"type":"string","enum":["word","wps"]},"documentId":{"type":"string"},"action":{"type":"string","enum":["append","insert","replace_selection","comment_selection"]},"text":{"type":"string","maxLength":16000},"selectionId":{"type":"string"}},"required":["application","documentId","action","text"],"additionalProperties":false}
            """, args =>
        {
            string documentId = RequiredOfficeText(args, "documentId", 64);
            string action = RequiredOfficeText(args, "action", 32);
            _wordTeaching.Edit(RequiredOfficeText(args, "application", 8), documentId, action, RequiredOfficeText(args, "text", 16000),
                OptionalString(args, "selectionId"));
            return new { documentId, action, applied = true };
        });
    }

    private static string OptionalString(JsonElement arguments, string name)
        => arguments.TryGetProperty(name, out var value) ? value.GetString() : null;

    private static string RequiredOfficeText(JsonElement arguments, string name, int limit)
    {
        string text = arguments.GetProperty(name).GetString();
        if (string.IsNullOrWhiteSpace(text) || text.Length > limit || text.Contains('\0')) throw new ArgumentException(name + " 为空、过长或包含无效字符。");
        return text;
    }
}
