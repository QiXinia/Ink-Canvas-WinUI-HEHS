using System.Text.Json;
using InkCanvas.Host.Contracts;
using InkCanvas.Modules.AiAssistant.Providers;

namespace InkCanvas.Modules.AiAssistant;

internal sealed class AssistantToolRun
{
    private readonly Dictionary<string, (AiToolCall Call, AssistantToolResult Result)> _completed = new(StringComparer.Ordinal);

    public async Task<(AssistantToolResult Result, bool Replayed)> ExecuteAsync(AiToolCall call,
        AssistantToolDefinition definition, Func<AssistantToolDefinition, Task<AssistantToolResult>> execute, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (_completed.TryGetValue(call.Id, out var previous))
        {
            bool matches = previous.Call.Name == call.Name && (previous.Call.Arguments.ValueKind == JsonValueKind.Undefined
                ? previous.Call.ArgumentText == call.ArgumentText
                : call.Arguments.ValueKind != JsonValueKind.Undefined && JsonElement.DeepEquals(previous.Call.Arguments, call.Arguments));
            return (matches ? previous.Result : Error("工具调用 ID 已用于其他参数，请使用新的调用 ID。"), true);
        }

        AssistantToolResult result;
        if (call.ArgumentError is not null) result = Error(call.ArgumentError);
        else if (definition is null) result = Error("该工具当前不可用。可使用 tool_catalog 查找已启用的工具。");
        else
        {
            try { result = await execute(definition) ?? Error("工具没有返回结果。"); }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            { result = Error("工具超时或已断开。请先核实目标状态，再决定是否重试。"); }
            catch (Exception exception) when (exception is not OperationCanceledException)
            { result = Error("工具执行失败。" + exception.Message); }
        }
        _completed.Add(call.Id, (call, result with { Image = null, Images = Array.Empty<AssistantToolImage>() }));
        return (result, false);
    }

    private static AssistantToolResult Error(string text) => new(text) { IsError = true };
}
