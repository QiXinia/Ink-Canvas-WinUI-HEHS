using System.Text.Json;
using InkCanvas.Core.Localization;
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
            return (matches ? previous.Result : Error(Loc.T("modules.ai.toolRun.callIdUsed")), true);
        }

        AssistantToolResult result;
        if (call.ArgumentError is not null) result = Error(call.ArgumentError);
        else if (definition is null) result = Error(Loc.T("modules.ai.toolRun.unavailable"));
        else
        {
            try { result = await execute(definition) ?? Error(Loc.T("modules.ai.toolRun.noResult")); }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            { result = Error(Loc.T("modules.ai.toolRun.timeout")); }
            catch (Exception exception) when (exception is not OperationCanceledException)
            { result = Error(Loc.T("modules.ai.toolRun.failed") + exception.Message); }
        }
        _completed.Add(call.Id, (call, result with { Image = null, Images = Array.Empty<AssistantToolImage>() }));
        return (result, false);
    }

    private static AssistantToolResult Error(string text) => new(text) { IsError = true };
}
