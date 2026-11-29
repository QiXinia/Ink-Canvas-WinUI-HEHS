using InkCanvas.Modules.AiAssistant.Mermaid;

namespace InkCanvas.Modules.AiAssistant;

internal sealed class AssistantMermaidRenderer : IDisposable
{
    private readonly CancellationTokenSource _lifetime = new();
    private readonly SemaphoreSlim _serial = new(1);
    private readonly Dictionary<string, MermaidScene> _cache = new(StringComparer.Ordinal);
    private readonly Queue<string> _order = new();
    private bool _disposed;
    private int _savedParts;

    public async Task<MermaidScene> RenderAsync(string source, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        await _serial.WaitAsync(operation.Token);
        try
        {
            if (_cache.TryGetValue(source, out var cached)) return cached;
            var scene = await Task.Run(() => MermaidParser.Parse(source, operation.Token), operation.Token);
            operation.Token.ThrowIfCancellationRequested();
            while ((_cache.Count >= 24 || _savedParts + scene.Parts.Count > 8000) && _order.TryDequeue(out var old))
            {
                _savedParts -= _cache[old].Parts.Count;
                _cache.Remove(old);
            }
            _cache.Add(source, scene); _order.Enqueue(source); _savedParts += scene.Parts.Count;
            return scene;
        }
        finally { _serial.Release(); }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _lifetime.Cancel(); _lifetime.Dispose();
        _cache.Clear(); _order.Clear(); _savedParts = 0;
    }
}
