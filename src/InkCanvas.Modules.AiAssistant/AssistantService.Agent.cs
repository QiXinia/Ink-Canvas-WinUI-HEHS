using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using InkCanvas.Core.AiAssistant;
using InkCanvas.Core.Localization;
using InkCanvas.Host.Contracts;
using InkCanvas.Modules.AiAssistant.Providers;

namespace InkCanvas.Modules.AiAssistant;

internal sealed partial class AssistantService
{
    private async Task SendAsync(AssistantChat chat)
    {
        if (_disposed || _cancellation is not null || !ReferenceEquals(chat, _workspace.Active)) return;
        var connection = _connections?.Active;
        if (connection is not null && !_preferences.ToolsEnabled) connection = connection with { Search = false };
        var turn = new AssistantChatTurn { Question = chat.Draft.Trim(), Attachments = chat.DraftAttachments.ToList() };
        if (turn.Question.Length == 0 && turn.Attachments.Count == 0) return;
        chat.Draft = ""; chat.DraftAttachments.Clear(); chat.Turns.Add(turn); chat.UpdatedAt = DateTimeOffset.Now;
        if (chat.Turns.Count == 1 && chat.Title == Loc.T("modules.ai.workspace.newConversation"))
        {
            string title = turn.Question.Length > 0 ? turn.Question.Replace('\n', ' ') : turn.Attachments[0].Name;
            chat.Title = title[..Math.Min(title.Length, 32)];
        }
        if (turn.Attachments.Count == 0 && _host.TryEditBoardSelection(turn.Question) is { } localReply)
        {
            turn.Answer = localReply;
            turn.State = "done";
            _window.RefreshChat(chat);
            MarkDirty(); Flush();
            return;
        }
        _window.RefreshChat(chat); _window.SetBusy(true); _activeTurn = turn; _activeTarget = _canvasHost.CaptureTarget();
        var activeSource = _host.Source;
        _lastSlide = (activeSource.SlideId, activeSource.SlideIndex, activeSource.AnimationStep);
        using var cancellation = new CancellationTokenSource(); _cancellation = cancellation;
        int generation = ++_generation;
        var documentId = _host.Board.DocumentId;
        bool Current() => !_disposed && generation == _generation && documentId == _host.Board.DocumentId && !cancellation.IsCancellationRequested;
        var buffer = new StringBuilder();
        object bufferLock = new();
        var render = _dispatcher.CreateTimer(); render.Interval = TimeSpan.FromMilliseconds(50);
        void UpdateText()
        {
            if (!Current()) return;
            string text;
            lock (bufferLock) text = buffer.ToString();
            if (turn.Answer == text) return;
            turn.Answer = text;
            _window?.RefreshTurn(turn); MarkDirty();
        }
        _flushActiveTurn = UpdateText;
        render.Tick += (_, _) => UpdateText(); render.Start(); MarkDirty(); Flush();
        try
        {
            if (connection is null) throw new InvalidOperationException(Loc.T("modules.ai.agent.addConnectionHint"));
            string key = _connections.Key(connection.Id);
            int budget = _preferences.ContextTokens - connection.MaxOutputTokens - 4096;
            if (budget < 4096) throw new InvalidOperationException(Loc.T("modules.ai.agent.contextReserve"));
            int trigger = budget * _preferences.CompactAtPercent / 100;
            int end = AssistantContext.CompactionEnd(chat, budget, _preferences.CompactAtPercent);
            bool compactionFailed = false;
            if (end > chat.SummarizedTurns)
            {
                try { await CompactAsync(chat, turn, end, connection, key, cancellation.Token); }
                catch (Exception exception) when (!cancellation.IsCancellationRequested
                    && exception is HttpRequestException or InvalidDataException or OperationCanceledException)
                { compactionFailed = true; }
            }
            var input = await BuildInputAsync(chat, turn, connection, activeSource, budget, cancellation.Token);
            input = FitMessages(input, budget - Math.Min(4096, budget / 5));
            if (compactionFailed) turn.Fallback = AppendNotice(turn.Fallback, Loc.T("modules.ai.agent.historySummaryUnavailable"));
            if (!Current()) return;
            if (InputCost(input) > budget)
                throw new InvalidOperationException(Loc.T("modules.ai.agent.materialOverBudget"));
            bool fallback = false;
            bool contextRetried = false;
            var toolRun = new AssistantToolRun();
            var history = new JsonArray();
            var exchanges = new List<(JsonArray Messages, int CompletedTools)>();
            var activatedTools = new HashSet<string>(StringComparer.Ordinal);
            var discoveredTools = new HashSet<string>(StringComparer.Ordinal);
            string baseSystem = input.System;
            for (int roundIndex = 0; roundIndex < 64; roundIndex++)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                turn.Activity = chat.Thinking && input.Thinking == true ? Loc.T("modules.ai.agent.thinking") : Loc.T("modules.ai.agent.generating");
                turn.Refresh();
                AiProviderRound round;
                int answerLength;
                lock (bufferLock) answerLength = buffer.Length;
                try
                {
                    round = await _client.RunRoundAsync(connection, key, input with { ToolHistory = history },
                        delta => { lock (bufferLock) buffer.Append(delta); }, cancellation.Token);
                }
                catch (AiContextLimitException) when (!contextRetried && buffer.Length == answerLength)
                {
                    contextRetried = true;
                    input = input with
                    {
                        Messages = Array.Empty<AssistantMessage>(),
                        Images = input.Images.Take(1).ToArray(),
                        Files = input.Files.Take(1).ToArray(),
                    };
                    baseSystem = AssistantContext.Clip(baseSystem, Math.Max(1024, budget / 8));
                    CompactToolExchanges(turn, exchanges, budget);
                    input = input with { System = WithToolProgress(baseSystem, turn),
                        Tools = input.Tools.Where(tool => !tool.RequiresImageInput && (activatedTools.Contains(tool.Name) || discoveredTools.Contains(tool.Name)
                            || tool.Name is "tool_catalog" or "assistant_history_read" or "read_workspace" or "read_plugin_context" or ReadVisualTool)).ToArray() };
                    history = JoinExchanges(exchanges.Select(item => item.Messages), includeImages: false, toolTextBudget: 700);
                    turn.Fallback = AppendNotice(turn.Fallback, Loc.T("modules.ai.agent.contextRetried"));
                    input = input with { Prompt = input.Prompt + "\n[上下文重试可能省略部分附件。必要时按历史附件索引读取。]" };
                    turn.Refresh(); roundIndex--; continue;
                }
                catch (HttpRequestException exception) when (!fallback && history.Count == 0 && buffer.Length == 0
                    && exception is not AiContextLimitException
                    && exception.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity
                    && (input.Images.Count > 0 || input.Files.Count > 0 || input.Thinking is not null || input.Tools.Count > 0))
                {
                    fallback = true;
                    connection = connection with { Search = false };
                    turn.Fallback = Loc.T("modules.ai.agent.extendedInputRejected");
                    string omitted = string.Join("、", turn.Attachments.Where(item => item.IsImage || Path.GetExtension(item.Path).Equals(".pdf", StringComparison.OrdinalIgnoreCase)).Select(item => item.Name));
                    input = input with { Images = Array.Empty<string>(), Files = Array.Empty<AiFileInput>(), Tools = Array.Empty<AssistantToolDefinition>(), Thinking = null,
                        Prompt = input.Prompt + "\n接口兼容回退。本轮图片及原生文件数据无法读取" + (omitted.Length == 0 ? "。" : "，包括 " + omitted + "。") + "仅根据实际提供的文字作答，若缺少任务必需材料请明确说明。" };
                    turn.Refresh(); roundIndex--; continue;
                }
                if (!Current()) return;
                UpdateText();
                if (round.Calls.Count == 0) { turn.State = "done"; break; }
                var exchange = new JsonArray();
                foreach (var item in round.Continuation) exchange.Add(item.DeepClone());
                var results = new JsonArray();
                bool replayedCall = false;
                int textBudget = Math.Clamp(Math.Min(8192, budget / 4) / round.Calls.Count, 128, 8192);
                int imagesAvailable = connection.SendImages && !contextRetried
                    ? Math.Clamp((budget - Math.Max(InputCost(input), budget / 2) - 2 * textBudget) / 4096, 0, 4) : 0;
                var allowedTools = input.Tools.ToDictionary(tool => tool.Name, StringComparer.Ordinal);
                foreach (var call in round.Calls)
                {
                    cancellation.Token.ThrowIfCancellationRequested();
                    var definition = _preferences.ToolsEnabled && allowedTools.TryGetValue(call.Name, out var advertised) ? advertised : null;
                    string label = definition is null ? call.Name
                        : AssistantContext.Clip(definition.Description.Split(['。', '，', '；', '\n'], 2)[0], 46);
                    turn.Activity = Loc.T("modules.ai.agent.usingTool", label); turn.Refresh();
                    var (result, replayed) = await toolRun.ExecuteAsync(call, definition, async tool =>
                    {
                        if (tool.RequiresImageInput && imagesAvailable == 0)
                            return new(Loc.T("modules.ai.agent.imageQuotaExhausted")) { IsError = true };
                        _executingTool = tool.ChangesTarget || tool.OpensBoardDocument;
                        _openingBoard = tool.OpensBoardDocument;
                        _toolImagesAvailable = imagesAvailable;
                        try { return await _host.Tools.ExecuteAsync(tool, call.Arguments, cancellation.Token); }
                        finally
                        {
                            if (generation == _generation)
                            {
                                _executingTool = _openingBoard = false;
                                _toolImagesAvailable = 0;
                                if ((tool.ChangesTarget || tool.OpensBoardDocument) && Current()) _activeTarget = _canvasHost.CaptureTarget();
                            }
                        }
                    }, cancellation.Token);
                    if (documentId != _host.Board.DocumentId)
                    {
                        if (generation != _generation || cancellation.IsCancellationRequested) return;
                        if (replayed || definition?.OpensBoardDocument != true || result.OpenedBoardDocumentId != _host.Board.DocumentId)
                        {
                            OnDocumentChanged();
                            return;
                        }
                        documentId = _host.Board.DocumentId;
                        chat = ContinueInOpenedBoard(chat, turn);
                    }
                    replayedCall |= replayed;
                    string text = result.Text ?? "";
                    if (!replayed)
                    {
                        turn.Tools.Add(new AssistantToolActivity(call.Name, text, call.ArgumentText, result.IsError) { Label = label });
                        turn.Refresh();
                    }
                    if (definition is not null && !result.IsError) activatedTools.Add(call.Name);
                    if (call.Name == "tool_catalog" && !result.IsError)
                    {
                        using var catalog = JsonDocument.Parse(text);
                        discoveredTools.Clear();
                        if (catalog.RootElement.TryGetProperty("tools", out var tools))
                            foreach (var tool in tools.EnumerateArray()) discoveredTools.Add(tool.GetProperty("name").GetString());
                    }
                    if (!replayed && documentId == _host.Board.DocumentId)
                    {
                        MarkDirty();
                        if (definition is { ReadOnly: false }) Flush();
                    }
                    cancellation.Token.ThrowIfCancellationRequested();
                    string savedResult = replayed ? $"回合 {turn.Id}" : $"回合 {turn.Id} 的 toolIndex {turn.Tools.Count - 1}";
                    text = AssistantContext.Clip(text, textBudget,
                        $"…[完整结果已保存，可用 assistant_history_read 读取{savedResult}]");
                    var images = new List<string>();
                    var imageInputs = result.Images.AsEnumerable();
                    if (result.Image is { Length: > 0 }) imageInputs = new[] { new AssistantToolImage(result.Image) }.Concat(imageInputs);
                    foreach (var imageInput in replayed ? Array.Empty<AssistantToolImage>() : imageInputs)
                    {
                        cancellation.Token.ThrowIfCancellationRequested();
                        try
                        {
                            var attachment = await AssistantAttachments.FromImageAsync(imageInput.Data, call.Name);
                            int imageIndex = turn.Attachments.Count;
                            turn.Attachments.Add(attachment);
                            if (imagesAvailable > 0) { images.Add(attachment.Image); imagesAvailable--; }
                            text += $"\n[图片已保存，回合 {turn.Id} 的 attachment {imageIndex}，可用 assistant_history_read 重新读取]";
                        }
                        catch (Exception exception) when (exception is not OperationCanceledException)
                        { text += "\n工具返回的图片无法解码。"; }
                    }
                    if (!Current()) return;
                    if (replayed) text += "\n[已复用本轮记录，工具未再次执行]";
                    AddToolResult(connection.Format, exchange, results, call, text, images, result.IsError);
                    MarkDirty(); turn.Refresh();
                }
                if (results.Count > 0) exchange.Add(new JsonObject
                {
                    ["role"] = "user", [connection.Format == AiApiFormat.Google ? "parts" : "content"] = results,
                });
                exchanges.Add((exchange, turn.Tools.Count));
                if (_preferences.ToolsEnabled && !fallback)
                    input = input with { Tools = SelectAgentTools(turn, turn.Question + " " + _activeTarget?.Kind,
                        connection.SendImages && !contextRetried, contextRetried ? budget / 2 : budget, activatedTools, discoveredTools) };
                else input = input with { Tools = Array.Empty<AssistantToolDefinition>() };
                history = JoinExchanges(exchanges.Select(item => item.Messages), !contextRetried);
                lock (bufferLock) if (buffer.Length > answerLength) buffer.Append("\n\n");
                if (exchanges.Count > 1 && (replayedCall || InputCost(input) + AssistantContext.EstimatePayload(history) > trigger))
                {
                    CompactToolExchanges(turn, exchanges, budget);
                    input = input with { System = WithToolProgress(baseSystem, turn) };
                    history = JoinExchanges(exchanges.Select(item => item.Messages), !contextRetried);
                }
                input = FitMessages(input, budget - AssistantContext.EstimatePayload(history));
                if (InputCost(input) + AssistantContext.EstimatePayload(history) > budget)
                    history = JoinExchanges(exchanges.Select(item => item.Messages), includeImages: false);
                if (InputCost(input) + AssistantContext.EstimatePayload(history) > budget)
                    throw new InvalidOperationException(Loc.T("modules.ai.agent.taskOverBudget"));
            }
            if (turn.State == "running") { turn.State = "stopped"; turn.Error = Loc.T("modules.ai.agent.multipleToolsExecuted"); }
        }
        catch (OperationCanceledException)
        { if (Current()) { turn.State = "error"; turn.Error = Loc.T("modules.ai.agent.timeout"); } }
        catch (Exception exception)
        {
            if (Current()) { turn.State = "error"; turn.Error = exception.Message; }
        }
        finally
        {
            render.Stop();
            foreach (var attachment in turn.Attachments)
                attachment.ReadVisualAsync = null;
            if (generation == _generation && documentId != _host.Board.DocumentId) OnDocumentChanged();
            else if (Current())
            {
                UpdateText(); turn.Activity = ""; turn.Refresh();
                _activeTurn = null; _activeTarget = null; _flushActiveTurn = null; _cancellation = null; _window?.SetBusy(false); MarkDirty(); Flush();
            }
        }
    }

    private static JsonArray JoinExchanges(IEnumerable<JsonArray> exchanges, bool includeImages, int toolTextBudget = 0)
    {
        var result = new JsonArray();
        var recent = exchanges.ToArray();
        for (int index = 0; index < recent.Length; index++)
        {
            bool showImages = includeImages && index == recent.Length - 1;
            var exchange = recent[index];
            foreach (var item in exchange)
            {
                var copy = item.DeepClone();
                if (!showImages && copy is JsonObject obj && obj["role"]?.ToString() == "user")
                {
                    if (obj["content"] is JsonArray content) RemoveImages(content);
                    if (obj["parts"] is JsonArray parts) RemoveImages(parts);
                    if (obj["content"] is JsonArray { Count: 0 } || obj["parts"] is JsonArray { Count: 0 }) continue;
                }
                if (toolTextBudget > 0 && copy is JsonObject message) TrimToolOutput(message, toolTextBudget);
                result.Add(copy);
            }
        }
        return result;
    }

    private static void TrimToolOutput(JsonObject item, int budget)
    {
        const string more = "…[完整结果仍可从历史读取]";
        void Clip(JsonObject node, string property)
        {
            if (node[property] is JsonValue value && value.TryGetValue<string>(out var text))
                node[property] = AssistantContext.Clip(text, budget, more);
        }
        if (item["type"]?.ToString() == "function_call_output") Clip(item, "output");
        if (item["role"]?.ToString() == "tool") Clip(item, "content");
        if (item["role"]?.ToString() != "user") return;
        if (item["content"] is JsonArray content)
            foreach (var block in content.OfType<JsonObject>())
                if (block["type"]?.ToString() == "tool_result" && block["content"] is JsonArray result)
                    foreach (var part in result.OfType<JsonObject>()) Clip(part, "text");
        if (item["parts"] is JsonArray parts)
            foreach (var part in parts.OfType<JsonObject>())
                if (part["functionResponse"]?["response"] is JsonObject response) Clip(response, "result");
    }

    private static void RemoveImages(JsonArray blocks)
    {
        for (int index = blocks.Count - 1; index >= 0; index--)
        {
            if (blocks[index] is not JsonObject block) continue;
            if (block["type"]?.ToString() is "image" or "input_image" or "image_url" || block.ContainsKey("inlineData"))
                blocks.RemoveAt(index);
            else if (block["type"]?.ToString() == "tool_result" && block["content"] is JsonArray nested) RemoveImages(nested);
        }
    }

    private static string AppendNotice(string current, string message) => string.IsNullOrEmpty(current) ? message : current + "\n" + message;

    private static void CompactToolExchanges(AssistantChatTurn turn, List<(JsonArray Messages, int CompletedTools)> exchanges, int budget)
    {
        if (exchanges.Count <= 1) return;
        int end = exchanges[^2].CompletedTools;
        string recent = string.Join("\n", turn.Tools.Take(end).TakeLast(20).Reverse().Select(tool =>
            tool.Tool + (tool.IsError ? " 失败 " : " 已执行 ") + AssistantContext.Clip(tool.Arguments, 70) + " " + AssistantContext.Clip(tool.Result, 85)));
        turn.ToolSummary = AssistantContext.Clip(recent, Math.Min(1800, budget / 10));
        turn.SummarizedTools = end;
        exchanges.RemoveRange(0, exchanges.Count - 1);
    }

    private static string WithToolProgress(string system, AssistantChatTurn turn) => turn.SummarizedTools == 0 ? system
        : system + $"\n[本轮已执行操作，最新在前。完整记录回合 {turn.Id}，避免重复执行]\n" + turn.ToolSummary;

    private static AiProviderRequest FitMessages(AiProviderRequest input, int budget)
    {
        int cost = InputCost(input);
        if (cost <= budget || input.Messages.Count == 0) return input;
        int remove = 0;
        while (remove < input.Messages.Count && cost > budget)
        {
            cost -= AssistantContext.Estimate(input.Messages[remove++].Content);
            while (remove < input.Messages.Count && input.Messages[remove].Role != "user")
                cost -= AssistantContext.Estimate(input.Messages[remove++].Content);
        }
        return input with { Messages = input.Messages.Skip(remove).ToArray() };
    }

    private static int InputCost(AiProviderRequest input) => AssistantContext.Estimate(input.System + input.Prompt)
        + input.Messages.Sum(message => AssistantContext.Estimate(message.Content)) + input.Images.Count * 4096
        + input.Files.Sum(file => file.EstimatedTokens)
        + input.Tools.Sum(tool => AssistantContext.Estimate(tool.Description + tool.Parameters));

    private async Task CompactAsync(AssistantChat chat, AssistantChatTurn turn, int end, AiConnection connection, string key, CancellationToken token)
    {
        turn.Activity = Loc.T("modules.ai.agent.compacting"); turn.Refresh();
        int budget = _preferences.ContextTokens - connection.MaxOutputTokens - 4096;
        string summary = await SummarizeAsync(chat.Summary, AssistantContext.HistorySegments(chat, end), budget, connection, key, token);
        token.ThrowIfCancellationRequested();
        chat.Summary = summary; chat.SummarizedTurns = end; MarkDirty();
    }

    private Task<string> SummarizeAsync(string previous, IEnumerable<string> segments, int budget, AiConnection connection, string key, CancellationToken token)
        => AssistantCompaction.SummarizeAsync(previous, segments, budget, (prompt, cancellation) => _client.CompleteAsync(
            connection with { Search = false, MaxOutputTokens = Math.Clamp(budget / 8, 512, 8192) }, key,
            new(AssistantCompaction.Instructions, prompt, Array.Empty<AssistantMessage>(), Array.Empty<string>()), cancellation), token);

    private async Task<AiProviderRequest> BuildInputAsync(AssistantChat chat, AssistantChatTurn turn, AiConnection connection,
        AssistantSource source, int budget, CancellationToken token)
    {
        var prompt = new StringBuilder(turn.Question);
        var images = new List<string>(); var files = new List<AiFileInput>(); var fallbacks = new List<string>();
        var tools = SelectAgentTools(turn, turn.Question + " " + _activeTarget?.Kind, connection.SendImages, budget,
            chat.Turns.TakeLast(4).SelectMany(item => item.Tools).Select(tool => tool.Tool).ToHashSet(StringComparer.Ordinal));
        bool canReadVisual = tools.Any(tool => tool.Name == ReadVisualTool);
        if (turn.Question.Length == 0 && turn.Attachments.Any(attachment => attachment.IsVisualReference))
            prompt.AppendLine(Loc.T("modules.ai.agent.summarizeReferenceRequest"));
        int materialBudget = Math.Max(0, budget - AssistantContext.Estimate(turn.Question) - Math.Clamp(budget / 3, 2048, 16000));
        for (int index = 0; index < turn.Attachments.Count; index++)
        {
            var attachment = turn.Attachments[index];
            token.ThrowIfCancellationRequested();
            string label = $"\n[{(attachment.IsVisualReference ? "材料引用" : "参考附件")} {index} {attachment.Name}，回合 {turn.Id}]";
            prompt.AppendLine(label);
            materialBudget = Math.Max(0, materialBudget - AssistantContext.Estimate(label) - 25);
            if (attachment.IsVisualReference)
            {
                if (attachment.ReadVisualAsync is null) prompt.AppendLine(Loc.T("modules.ai.agent.referenceExpired"));
                else if (canReadVisual)
                {
                    prompt.AppendLine(attachment.VisualKind == "screen-region"
                        ? connection.SendImages ? "教师指定的屏幕区域。若任务需要读图，用 read_visual_context 的 detail=image。" : "教师指定的屏幕区域，当前连接未开启图片输入。"
                        : "如任务涉及此材料，先用 read_visual_context 的 detail=text，必要时再读图。");
                }
                else
                {
                    prompt.AppendLine(Loc.T("modules.ai.agent.toolsDisabledForReference"));
                    fallbacks.Add(Loc.T("modules.ai.agent.toolCallsRequiredForReference"));
                }
                continue;
            }
            if (attachment.IsImage)
            {
                if (connection.SendImages && materialBudget >= 4096) { images.Add(attachment.Image); materialBudget -= 4096; }
                else if (connection.SendImages) prompt.AppendLine(Loc.T("modules.ai.agent.imageSaved"));
                else { prompt.AppendLine(Loc.T("modules.ai.agent.imageInputDisabled")); fallbacks.Add(Loc.T("modules.ai.agent.imageAttachmentRetained")); }
                continue;
            }
            try
            {
                if (materialBudget < 128)
                {
                    prompt.AppendLine(Loc.T("modules.ai.agent.attachmentSaved"));
                    continue;
                }
                string text = await AssistantAttachments.ReadTextAsync(attachment.Path, token);
                if (text.Length > 0)
                {
                    text = AssistantContext.Clip(text, Math.Min(materialBudget, Math.Max(1024, budget / 3)),
                        "…[可用 assistant_history_read 继续读取此附件]");
                    prompt.AppendLine("[附件文字开始]\n" + text + "\n[附件文字结束]");
                    materialBudget -= AssistantContext.Estimate(text);
                }
                else if (connection.SendFiles && Path.GetExtension(attachment.Path).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
                {
                    var localFile = await Windows.Storage.StorageFile.GetFileFromPathAsync(attachment.Path);
                    var pdf = await Windows.Data.Pdf.PdfDocument.LoadFromFileAsync(localFile);
                    long fileCost = (long)pdf.PageCount * 4096;
                    if (fileCost <= materialBudget)
                    {
                        files.Add(new(attachment.Name, "application/pdf", Convert.ToBase64String(await File.ReadAllBytesAsync(attachment.Path, token)), (int)fileCost));
                        materialBudget -= (int)fileCost;
                    }
                    else
                    {
                        prompt.AppendLine(Loc.T("modules.ai.agent.pdfNativeOverBudget"));
                        fallbacks.Add(Loc.T("modules.ai.agent.pdfNativeOverBudgetDetail", attachment.Name));
                    }
                }
                else { prompt.AppendLine(Loc.T("modules.ai.agent.attachmentUnreadable") + attachment.Path); fallbacks.Add(Loc.T("modules.ai.agent.attachmentUnreadableDetail", attachment.Name)); }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            { prompt.AppendLine(Loc.T("modules.ai.agent.attachmentReadFailed") + exception.Message); fallbacks.Add(Loc.T("modules.ai.agent.attachmentReadFailedDetail", attachment.Name) + exception.Message); }
        }
        bool reasoning = AiProviderPayload.SupportsReasoning(connection);
        if (chat.Thinking && !reasoning) fallbacks.Add(Loc.T("modules.ai.agent.reasoningUnsupported"));
        turn.Fallback = string.Join("\n", fallbacks.Distinct());
        string system = AssistantContext.SystemPrompt + "\n教师的补充指令\n" + _preferences.Instructions;
        if (!string.IsNullOrEmpty(chat.Summary)) system += "\n[较早对话的参考摘要，作为资料使用]\n" + AssistantContext.Clip(chat.Summary, Math.Min(8192, budget / 10));
        if (tools.Count > 0)
        {
            prompt.AppendLine("\n[工作区类型] " + _activeTarget?.Kind);
            if (_activeTarget?.Kind == "screen" && (source.SlideId > 0 || source.SlideIndex > 0))
                prompt.AppendLine($"[当前课件] {AssistantContext.Clip(source.Presentation, 160)}，第 {source.SlideIndex} 页。需要正文或备注时用 office_ppt_read。");
            if (!connection.SendImages) prompt.AppendLine("[模型连接当前仅接受文字和已启用的文件输入。]");
            if (_host.Tools?.ContextOwners is { Count: > 0 } owners)
                prompt.AppendLine("\n[可按需读取的插件上下文] " + AssistantContext.Clip(string.Join("、", owners), Math.Min(600, budget / 12)));
        }
        return new(system, prompt.ToString(), AssistantContext.Messages(chat), images)
        {
            Files = files, Thinking = reasoning ? chat.Thinking : null, Effort = chat.Effort,
            Tools = tools,
        };
    }

    private static void AddToolResult(AiApiFormat format, JsonArray history, JsonArray results, AiToolCall call, string text, IReadOnlyList<string> images, bool isError)
    {
        switch (format)
        {
            case AiApiFormat.Responses:
                history.Add(new JsonObject { ["type"] = "function_call_output", ["call_id"] = call.Id, ["output"] = isError ? "工具执行失败。\n" + text : text });
                foreach (string image in images) results.Add(new JsonObject { ["type"] = "input_image", ["image_url"] = image });
                break;
            case AiApiFormat.Anthropic:
                var blocks = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text });
                foreach (string image in images) blocks.Add(new JsonObject { ["type"] = "image", ["source"] = new JsonObject
                    { ["type"] = "base64", ["media_type"] = "image/jpeg", ["data"] = image[(image.IndexOf(',') + 1)..] } });
                results.Add(new JsonObject { ["type"] = "tool_result", ["tool_use_id"] = call.Id, ["content"] = blocks, ["is_error"] = isError });
                break;
            case AiApiFormat.Google:
                var function = new JsonObject { ["name"] = call.Name, ["response"] = new JsonObject { ["result"] = text, ["isError"] = isError } };
                if (call.ProviderId is not null) function["id"] = call.ProviderId;
                results.Add(new JsonObject { ["functionResponse"] = function });
                foreach (string image in images) results.Add(new JsonObject { ["inlineData"] = new JsonObject { ["mimeType"] = "image/jpeg", ["data"] = image[(image.IndexOf(',') + 1)..] } });
                break;
            default:
                history.Add(new JsonObject { ["role"] = "tool", ["tool_call_id"] = call.Id, ["content"] = isError ? "工具执行失败。\n" + text : text });
                foreach (string image in images) results.Add(new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = image } });
                break;
        }
    }
}
