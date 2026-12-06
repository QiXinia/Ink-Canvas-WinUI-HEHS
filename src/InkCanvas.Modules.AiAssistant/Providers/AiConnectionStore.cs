using System.Text.Json;
using InkCanvas.Core.Localization;
using Windows.Security.Credentials;

namespace InkCanvas.Modules.AiAssistant.Providers;

public interface IAiCredentialStore
{
    string Read(string id);
    void Write(string id, string key);
}

public sealed class AiCredentialVault : IAiCredentialStore
{
    private const string Resource = "InkCanvas.AiConnections";
    public string Read(string id)
    {
        try { var entry = new PasswordVault().Retrieve(Resource, id); entry.RetrievePassword(); return entry.Password; }
        catch (System.Runtime.InteropServices.COMException error) when ((uint)error.HResult == 0x80070490) { return ""; }
    }
    public void Write(string id, string key)
    {
        var vault = new PasswordVault();
        try { vault.Remove(vault.Retrieve(Resource, id)); }
        catch (System.Runtime.InteropServices.COMException error) when ((uint)error.HResult == 0x80070490) { }
        if (!string.IsNullOrWhiteSpace(key)) vault.Add(new PasswordCredential(Resource, id, key));
    }
}

public sealed class AiConnectionStore
{
    private readonly string _path;
    private readonly IAiCredentialStore _credentials;
    private readonly object _gate = new();
    private AiConnectionState _state;
    public event Action Changed;
    public AiConnectionStore(string directory, IAiCredentialStore credentials = null)
    {
        _path = Path.Combine(directory, "connections.json");
        _credentials = credentials ?? new AiCredentialVault();
        _state = File.Exists(_path) ? JsonSerializer.Deserialize<AiConnectionState>(File.ReadAllText(_path)) : null;
        _state ??= new("", Array.Empty<AiConnection>());
        if (_state.Connections is null) _state = _state with { Connections = Array.Empty<AiConnection>() };
    }
    public AiConnectionState State { get { lock (_gate) return _state with { Connections = _state.Connections.ToArray() }; } }
    public AiConnection Active
    {
        get { var state = State; return state.Connections.FirstOrDefault(connection => connection.Id == state.ActiveId); }
    }
    public string Key(string id) => _credentials.Read(id);

    public void Save(AiConnection connection, string key, bool activate = true)
    {
        if (!Guid.TryParseExact(connection.Id, "N", out _) || string.IsNullOrWhiteSpace(connection.Name)) throw new ArgumentException(Loc.T("modules.ai.connectionStore.invalidConnectionName"));
        if (activate && string.IsNullOrWhiteSpace(connection.Model)) throw new ArgumentException(Loc.T("modules.ai.connectionStore.modelIdRequired"));
        if (connection.Model?.Length > 512 || connection.SavedModels?.Any(model => model is null
            || string.IsNullOrWhiteSpace(model.Id) || model.Id.Length > 512) == true) throw new ArgumentException(Loc.T("modules.ai.connectionStore.invalidModelId"));
        AiEndpoint.Validate(connection.BaseUrl);
        if (!string.IsNullOrWhiteSpace(connection.ModelsUrl)) AiEndpoint.Validate(connection.ModelsUrl);
        if (!Enum.IsDefined(connection.Format) || connection.MaxOutputTokens is < 256 or > 131072) throw new ArgumentException(Loc.T("modules.ai.connectionStore.invalidConnectionParameters"));
        lock (_gate)
        {
            string original = _credentials.Read(connection.Id);
            try
            {
                _credentials.Write(connection.Id, key);
                var list = _state.Connections.ToList();
                int index = list.FindIndex(item => item.Id == connection.Id);
                if (index < 0) list.Add(connection);
                else list[index] = connection;
                Write(_state with { ActiveId = activate ? connection.Id : _state.ActiveId, Connections = list });
            }
            catch { _credentials.Write(connection.Id, original); throw; }
        }
        Changed?.Invoke();
    }
    public void Activate(string id, string model = null)
    {
        lock (_gate)
        {
            var connections = _state.Connections;
            if (id.Length > 0)
            {
                var connection = connections.FirstOrDefault(item => item.Id == id) ?? throw new ArgumentException(Loc.T("modules.ai.connectionStore.connectionNotFound"));
                if (model is not null && !connection.ModelChoices().Any(item => item.Id == model)) throw new ArgumentException(Loc.T("modules.ai.connectionStore.modelRemoved"));
                if (model is not null && connection.Model != model)
                    connections = connections.Select(item => item.Id == id
                        ? item with { Model = model, SavedModels = item.ModelChoices().ToArray() } : item).ToArray();
            }
            if (_state.ActiveId == id && ReferenceEquals(_state.Connections, connections)) return;
            Write(_state with { ActiveId = id, Connections = connections });
        }
        Changed?.Invoke();
    }
    public void Delete(string id)
    {
        lock (_gate)
        {
            var remaining = _state.Connections.Where(item => item.Id != id).ToArray();
            if (remaining.Length == _state.Connections.Count) return;
            string original = _credentials.Read(id);
            try
            {
                _credentials.Write(id, "");
                Write(_state with { ActiveId = _state.ActiveId == id ? "" : _state.ActiveId, Connections = remaining });
            }
            catch { _credentials.Write(id, original); throw; }
        }
        Changed?.Invoke();
    }
    private void Write(AiConnectionState state)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path));
        string pending = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(pending, JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(pending, _path, overwrite: true);
            _state = state;
        }
        finally { if (File.Exists(pending)) File.Delete(pending); }
    }
}
