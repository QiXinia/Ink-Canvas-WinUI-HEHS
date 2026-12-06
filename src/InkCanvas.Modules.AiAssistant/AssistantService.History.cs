using System.Text.Json;
using InkCanvas.Core.Localization;
using InkCanvas.Extensibility;
using InkCanvas.Host.Contracts;

namespace InkCanvas.Modules.AiAssistant;

internal sealed partial class AssistantService
{
    internal void RegisterAgentTools(IModuleContext context)
    {
        var registry = AssistantPlugin.Registry(context);
        if (registry is null) return;
        RegisterVisualContextTool(context);
        AssistantPlugin.Tool(context, new("tool_catalog", "搜索已启用的教学、Office 和 MCP 工具。可按 search 搜索名称或用途，owner 按插件限定，offset 翻页。找到的工具将在下一轮可调用。",
            """{"type":"object","properties":{"search":{"type":"string"},"owner":{"type":"string"},"offset":{"type":"integer","minimum":0}},"additionalProperties":false}""")
            { Owner = "inkcanvas.ai-assistant", ReadOnly = true, ExposeViaMcp = false }, (args, token) =>
        {
            token.ThrowIfCancellationRequested();
            string search = args.TryGetProperty("search", out var query) ? query.GetString() : "";
            string owner = args.TryGetProperty("owner", out var filter) ? filter.GetString() : "";
            int offset = args.TryGetProperty("offset", out var index) ? index.GetInt32() : 0;
            ArgumentOutOfRangeException.ThrowIfNegative(offset);
            var definitions = registry.Definitions.Where(tool => (_activeTurn is null || _toolImagesAvailable > 0 || !tool.RequiresImageInput)
                && (tool.Name != ReadVisualTool || _activeTurn?.Attachments.Any(attachment => attachment.ReadVisualAsync is not null) == true))
                .ToArray();
            var tools = AssistantToolSelection.Search(definitions, search, owner);
            var page = tools.Skip(offset).Take(5).Select(tool => new { name = tool.Name, owner = tool.Owner,
                description = AssistantContext.Clip(tool.Description, 100), readOnly = tool.ReadOnly }).ToArray();
            return Task.FromResult(new AssistantToolResult(JsonSerializer.Serialize(new { total = tools.Count,
                nextOffset = page.Length < tools.Count - offset ? (int?)(offset + page.Length) : null, tools = page },
                new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping })));
        });
        AssistantPlugin.Tool(context, new("read_plugin_context", "按 owner 读取某个插件或 MCP 服务的当前工作状态。省略 owner 时只列出可用来源。",
            """{"type":"object","properties":{"owner":{"type":"string"}},"additionalProperties":false}""")
            { Owner = "inkcanvas.ai-assistant", ReadOnly = true, ExposeViaMcp = false }, async (args, token) =>
        {
            if (!args.TryGetProperty("owner", out var owner))
                return new(JsonSerializer.Serialize(registry.ContextOwners ?? Array.Empty<string>()));
            var section = await registry.ReadContextAsync(owner.GetString() ?? "", token);
            return section is null ? new(Loc.T("modules.ai.history.pluginContextUnavailable")) { IsError = true } : new(section.Text);
        });
        AssistantPlugin.Tool(context, new("assistant_history_read", "读取对话原始记录。offset 从 0 开始，turnId 指定回合，start 指定字符偏移。attachment 或 toolIndex 分别读取指定附件或工具结果，均从 0 开始。PDF 附件可用 page 查看单页图像，页码从 1 开始。", """
            {"type":"object","properties":{"offset":{"type":"integer","minimum":0},"turnId":{"type":"string"},"start":{"type":"integer","minimum":0},"attachment":{"type":"integer","minimum":0},"toolIndex":{"type":"integer","minimum":0},"page":{"type":"integer","minimum":1}},"additionalProperties":false}
            """) { Owner = "inkcanvas.ai-assistant", ReadOnly = true, ExposeViaMcp = false }, async (args, token) =>
        {
            token.ThrowIfCancellationRequested();
            var chat = _workspace?.Active ?? throw new InvalidOperationException(Loc.T("modules.ai.history.noConversation"));
            if (!args.TryGetProperty("turnId", out var id))
            {
                int offset = args.TryGetProperty("offset", out var index) ? index.GetInt32() : 0;
                if (offset < 0) throw new ArgumentOutOfRangeException(nameof(offset));
                return new(JsonSerializer.Serialize(new { total = chat.Turns.Count, offset,
                    nextOffset = chat.Turns.Count - offset > 5 ? (int?)(offset + 5) : null,
                    turns = chat.Turns.Skip(offset).Take(5).Select(turn => new { id = turn.Id, question = AssistantContext.Clip(turn.Question, 100),
                        state = turn.State, attachments = turn.Attachments.Select(attachment => attachment.Name) }) }));
            }
            var selected = chat.Turns.FirstOrDefault(turn => turn.Id.ToString() == id.GetString()) ?? throw new InvalidOperationException(Loc.T("modules.ai.history.turnNotFound"));
            string text;
            if (args.TryGetProperty("attachment", out var attachmentIndex))
            {
                int index = attachmentIndex.GetInt32();
                if (index < 0 || index >= selected.Attachments.Count) throw new ArgumentOutOfRangeException(nameof(index));
                var attachment = selected.Attachments[index];
                if (attachment.IsVisualReference)
                    return new(Loc.T("modules.ai.history.materialReferenceOnly"));
                if (_activeTurn is not null && _toolImagesAvailable == 0 && (attachment.IsImage || args.TryGetProperty("page", out _)))
                    return new(Loc.T("modules.ai.history.imageUnavailable")) { IsError = true };
                if (attachment.IsImage)
                    return new(attachment.Name) { Images = new[] { new AssistantToolImage(Convert.FromBase64String(attachment.Image[(attachment.Image.IndexOf(',') + 1)..]), "image/jpeg") } };
                if (Path.GetExtension(attachment.Path).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
                {
                    int? pageNumber = args.TryGetProperty("page", out var page) ? page.GetInt32() : null;
                    var (pages, image) = await AssistantAttachments.ReadPdfPageAsync(attachment.Path, pageNumber, token);
                    return new(JsonSerializer.Serialize(new { attachment = attachment.Name, pages, page = pageNumber }), image);
                }
                text = await AssistantAttachments.ReadTextAsync(attachment.Path, token);
                if (string.IsNullOrEmpty(text)) return new(Loc.T("modules.ai.history.attachmentNoText") + attachment.Path) { IsError = true };
            }
            else if (args.TryGetProperty("toolIndex", out var toolIndex))
            {
                int index = toolIndex.GetInt32();
                if ((uint)index >= (uint)selected.Tools.Count) throw new ArgumentOutOfRangeException(nameof(toolIndex));
                text = selected.Tools[index].Result;
            }
            else text = "老师\n" + selected.Question + "\n助手\n" + selected.Answer + "\n工具记录\n"
                + string.Join("\n", selected.Tools.Where(tool => selected.State != "running" || tool.Tool != "assistant_history_read")
                    .Select(tool => tool.Tool + "\n" + tool.Arguments + "\n" + tool.Result));
            int start = args.TryGetProperty("start", out var position) ? position.GetInt32() : 0;
            if (start < 0 || start > text.Length) throw new ArgumentOutOfRangeException(nameof(start));
            int length = Math.Min(text.Length - start, 2000);
            int end = start + AssistantContext.PrefixLength(text.AsSpan(start, length), 450);
            if (end > start && end < text.Length && char.IsHighSurrogate(text[end - 1])) end--;
            return new(JsonSerializer.Serialize(new { start, nextStart = end < text.Length ? (int?)end : null, text = text[start..end] },
                new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        });
    }
}
