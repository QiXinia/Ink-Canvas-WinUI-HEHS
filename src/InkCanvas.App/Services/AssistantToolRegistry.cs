using System.Text.Json;
using InkCanvas.Host.Contracts;
using Microsoft.UI.Dispatching;

namespace InkCanvas.App.Services;

public sealed class AssistantToolRegistry : IAssistantToolRegistry
{
    private sealed record ToolEntry(AssistantToolDefinition Definition, Func<JsonElement, CancellationToken, Task<AssistantToolResult>> Execute,
        CancellationTokenSource Lifetime);
    private readonly Dictionary<string, ToolEntry> _tools = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Func<CancellationToken, Task<string>>> _contexts = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private IReadOnlyList<AssistantToolDefinition> _definitions;
    public IReadOnlyList<AssistantToolDefinition> Definitions
    {
        get
        {
            lock (_gate) return _definitions ??= Array.AsReadOnly(_tools.Values.Select(tool => tool.Definition)
                .OrderBy(tool => tool.Owner, StringComparer.Ordinal).ThenBy(tool => tool.Name, StringComparer.Ordinal).ToArray());
        }
    }
    public event Action Changed;
    public IReadOnlyList<string> ContextOwners
    { get { lock (_gate) return _contexts.Keys.Order(StringComparer.Ordinal).ToArray(); } }

    public IDisposable Register(AssistantToolDefinition definition, Func<JsonElement, CancellationToken, Task<AssistantToolResult>> execute)
    {
        if (string.IsNullOrWhiteSpace(definition.Name) || definition.Name.Length > 64
            || definition.Name.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('_' or '-')))
            throw new ArgumentException("工具名称须为 1–64 个字母、数字、下划线或连字符。");
        using var schema = JsonDocument.Parse(definition.Parameters);
        if (schema.RootElement.GetProperty("type").GetString() != "object") throw new ArgumentException("工具参数需要对象类型的 JSON Schema。");
        var entry = new ToolEntry(definition, execute, new());
        lock (_gate)
        {
            if (!_tools.TryAdd(definition.Name, entry))
            {
                entry.Lifetime.Dispose();
                throw new InvalidOperationException("工具名称已注册。" + definition.Name);
            }
            _definitions = null;
        }
        Changed?.Invoke();
        return new Registration(() =>
        {
            lock (_gate)
            {
                _tools.Remove(definition.Name);
                _definitions = null;
            }
            try { entry.Lifetime.Cancel(); }
            finally { entry.Lifetime.Dispose(); }
            Changed?.Invoke();
        });
    }

    public IDisposable RegisterContext(string owner, Func<CancellationToken, Task<string>> read)
    {
        lock (_gate) if (!_contexts.TryAdd(owner, read)) throw new InvalidOperationException("插件上下文已注册。" + owner);
        return new Registration(() => { lock (_gate) _contexts.Remove(owner); });
    }

    public async Task<IReadOnlyList<AssistantContextSection>> ReadContextAsync(CancellationToken cancellationToken)
    {
        var result = new List<AssistantContextSection>();
        foreach (string owner in ContextOwners)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var section = await ReadContextAsync(owner, cancellationToken);
                if (section is not null && !string.IsNullOrWhiteSpace(section.Text)) result.Add(section);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            { result.Add(new(owner, "上下文暂不可用。" + exception.Message)); }
        }
        return result;
    }

    public Task<AssistantContextSection> ReadContextAsync(string owner, CancellationToken cancellationToken)
        => OnDispatcherAsync<AssistantContextSection>(async () =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            Func<CancellationToken, Task<string>> read;
            lock (_gate) if (!_contexts.TryGetValue(owner, out read)) return null;
            return new(owner, await read(cancellationToken));
        });

    public Task<AssistantToolResult> ExecuteAsync(string name, JsonElement arguments, CancellationToken cancellationToken)
        => ExecuteAsync(name, null, arguments, cancellationToken);

    public Task<AssistantToolResult> ExecuteAsync(AssistantToolDefinition definition, JsonElement arguments, CancellationToken cancellationToken)
        => ExecuteAsync(definition.Name, definition, arguments, cancellationToken);

    private Task<AssistantToolResult> ExecuteAsync(string name, AssistantToolDefinition expected, JsonElement arguments, CancellationToken cancellationToken)
        => OnDispatcherAsync(async () =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (arguments.ValueKind != JsonValueKind.Object) throw new ArgumentException("工具参数必须是 JSON 对象。");
            ToolEntry tool;
            CancellationTokenSource lifetime;
            lock (_gate)
            {
                if (!_tools.TryGetValue(name, out tool)) throw new InvalidOperationException("工具当前不可用。" + name);
                if (expected is not null && !ReferenceEquals(expected, tool.Definition))
                    throw new InvalidOperationException("工具目录已更新，请重新查找工具。" + name);
                lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, tool.Lifetime.Token);
            }
            using (lifetime)
            {
                lifetime.Token.ThrowIfCancellationRequested();
                return await tool.Execute(arguments, lifetime.Token);
            }
        });

    private Task<T> OnDispatcherAsync<T>(Func<Task<T>> execute)
    {
        var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_dispatcher.TryEnqueue(async () =>
        {
            try
            {
                result.TrySetResult(await execute());
            }
            catch (OperationCanceledException exception) { result.TrySetCanceled(exception.CancellationToken); }
            catch (Exception exception) { result.TrySetException(exception); }
        })) result.TrySetException(new ObjectDisposedException(nameof(AssistantToolRegistry)));
        return result.Task;
    }

    private sealed class Registration(Action release) : IDisposable
    {
        public void Dispose() => Interlocked.Exchange(ref release, null)?.Invoke();
    }
}
