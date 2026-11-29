using System.Text.Json;
using InkCanvas.Host.Contracts;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace InkCanvas.Modules.Mcp;

public static class McpProjectServer
{
    private const string ContextPrefix = "inkcanvas://context/";
    private static bool IsNativeContext(string owner) => !owner.StartsWith("mcp:", StringComparison.Ordinal);
    private static IEnumerable<AssistantToolDefinition> Tools(IAssistantToolRegistry registry)
        => registry.Definitions.Where(tool => tool.ExposeViaMcp && !tool.Owner.StartsWith("mcp:", StringComparison.Ordinal));

    public static async Task RunAsync(McpServer server, IAssistantToolRegistry registry, CancellationToken token)
    {
        var snapshot = Tools(registry).ToDictionary(tool => tool.Name, StringComparer.Ordinal);
        object gate = new();
        async void OnChanged()
        {
            lock (gate)
            {
                var current = Tools(registry).ToDictionary(tool => tool.Name, StringComparer.Ordinal);
                if (snapshot.Count == current.Count && snapshot.All(item => current.TryGetValue(item.Key, out var tool) && tool == item.Value)) return;
                snapshot = current;
            }
            try { await server.SendNotificationAsync(NotificationMethods.ToolListChangedNotification, token).ConfigureAwait(false); }
            catch (Exception) { /* A client may disconnect while a module is changing. */ }
        }
        registry.Changed += OnChanged;
        try { await server.RunAsync(token).ConfigureAwait(false); }
        finally { registry.Changed -= OnChanged; }
    }

    public static McpServer Create(Stream input, Stream output, IAssistantToolRegistry registry)
    {
        return McpServer.Create(new StreamServerTransport(input, output, "InkCanvas"), new()
        {
            ServerInfo = new() { Name = "InkCanvas", Version = "1.0.0" },
            ServerInstructions = "工具由已安装的原生插件提供，插件停用后相应工具不可用。请依据真实工具结果继续任务。",
            Capabilities = new() { Tools = new() { ListChanged = true }, Resources = new() },
            Handlers = new()
            {
                ListToolsHandler = (_, token) =>
                {
                    token.ThrowIfCancellationRequested();
                    return ValueTask.FromResult(new ListToolsResult { Tools = Tools(registry).Select(tool => new Tool
                    {
                        Name = tool.Name, Description = tool.Description,
                        InputSchema = JsonSerializer.Deserialize<JsonElement>(tool.Parameters),
                        Annotations = new() { ReadOnlyHint = tool.ReadOnly, DestructiveHint = !tool.ReadOnly, OpenWorldHint = true },
                    }).ToArray() });
                },
                CallToolHandler = async (request, token) =>
                {
                    string name = request.Params?.Name ?? throw new ArgumentException("缺少工具名称。");
                    try
                    {
                        var definition = Tools(registry).FirstOrDefault(tool => tool.Name == name);
                        if (definition is null) return McpResults.ToProtocol(new("该插件工具当前不可用。") { IsError = true });
                        var arguments = JsonSerializer.SerializeToElement(request.Params.Arguments ?? new Dictionary<string, JsonElement>());
                        return McpResults.ToProtocol(await registry.ExecuteAsync(definition, arguments, token));
                    }
                    catch (Exception error) when (!token.IsCancellationRequested)
                    { return McpResults.ToProtocol(new(error.Message) { IsError = true }); }
                },
                ListResourcesHandler = async (_, token) =>
                {
                    token.ThrowIfCancellationRequested();
                    var owners = registry.ContextOwners ?? (await registry.ReadContextAsync(token)).Select(section => section.Owner).ToArray();
                    return new ListResourcesResult { Resources = owners.Where(IsNativeContext)
                        .Select(owner => new Resource { Name = owner, Uri = ContextPrefix + Uri.EscapeDataString(owner), MimeType = "text/plain" }).ToArray() };
                },
                ReadResourceHandler = async (request, token) =>
                {
                    string uri = request.Params?.Uri ?? "";
                    string owner = uri.StartsWith(ContextPrefix, StringComparison.Ordinal) ? Uri.UnescapeDataString(uri[ContextPrefix.Length..]) : "";
                    if (owner.Length == 0 || !IsNativeContext(owner) || ContextPrefix + Uri.EscapeDataString(owner) != uri)
                        throw new FileNotFoundException("插件上下文资源不可用。");
                    var section = await registry.ReadContextAsync(owner, token) ?? throw new FileNotFoundException("插件上下文资源不可用。");
                    return new ReadResourceResult { Contents = new ResourceContents[] { new TextResourceContents { Uri = uri, MimeType = "text/plain", Text = section.Text } } };
                },
            },
        });
    }
}
