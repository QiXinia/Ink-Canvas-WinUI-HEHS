using System.Diagnostics;
using System.IO.Pipes;
using InkCanvas.Extensibility;

namespace InkCanvas.Extensions;

/// <summary>One worker per enabled plugin. The UI never loads external assemblies.</summary>
public sealed partial class PluginManager : IDisposable
{
    private sealed class Plugin
    {
        public ExtensionManifest Manifest;
        public string Directory;
        public PluginClient Client;
        public ExtensionState State = ExtensionState.Installed;
        public string Error;
        public PluginCommand[] Commands = Array.Empty<PluginCommand>();
        public bool Eligible;
        public bool BlockedByCycle;
    }
    private readonly Dictionary<string, Plugin> _plugins = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _desired = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _changes = new(1, 1);
    private readonly CancellationTokenSource _shutdown = new();
    private readonly string _worker, _dataRoot;
    private readonly TimeSpan _timeout;
    private readonly ExtensionFailureHistory _failures;
    private Task _startup = Task.CompletedTask;
    private bool _disposed;
    private IReadOnlyList<ExtensionCommand> _commands;
    public PluginManager(string workerExecutable, string dataRoot, TimeSpan? timeout = null)
    {
        _worker = workerExecutable; _dataRoot = dataRoot; _timeout = timeout ?? TimeSpan.FromSeconds(5);
        _failures = new(Path.GetFullPath(Path.Combine(dataRoot, "FailureHistory.json")));
    }
    public event Action Changed;
    public bool CanRetry(string id)
    {
        lock (_plugins) return _plugins.TryGetValue(id, out var plugin) && plugin.Eligible && plugin.State == ExtensionState.Failed;
    }
    public IReadOnlyList<ExtensionStatus> Status { get { lock (_plugins) return _plugins.Values.Select(p => new ExtensionStatus(p.Manifest.Id, p.Manifest.Name, p.Manifest.Version, p.State, p.Error)).ToArray(); } }
    public IReadOnlyList<ExtensionCommand> Commands
    {
        get { lock (_plugins) return _disposed ? Array.Empty<ExtensionCommand>() : _commands ??= Array.AsReadOnly(_plugins.Values.Where(p => p.State == ExtensionState.Running).SelectMany(p => p.Commands.Select(c => new ExtensionCommand(p.Manifest.Id, c.Id, c.Title, c.Description))).ToArray()); }
    }
    public void Discover(params string[] roots) => DiscoverCore(roots, null);

    public void DiscoverManaged(string appRoot, string userRoot)
        => DiscoverCore(new[] { userRoot, appRoot }, Path.GetFullPath(userRoot));

    private void DiscoverCore(string[] roots, string userRoot)
    {
        if (_plugins.Count > 0) throw new InvalidOperationException("Discover plugin packages once before startup.");
        foreach (string root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(root)) continue;
            string[] directories;
            try { directories = Directory.GetDirectories(root); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                string id = "unavailable-directory-" + _plugins.Count;
                _plugins.Add(id, new Plugin { Manifest = new ExtensionManifest { Id = id, Name = "插件目录不可读", Version = "0.0.0" }, State = ExtensionState.Failed, Error = ex.Message });
                continue;
            }
            foreach (string directory in directories)
            {
                string path = Path.Combine(directory, "plugin.json");
                if (!File.Exists(path)) continue;
                ExtensionManifest manifest = null;
                try
                {
                    manifest = ExtensionPackages.Read(path);
                    ExtensionPackages.EntryPath(directory, manifest.EntryAssembly);
                    if (_plugins.TryGetValue(manifest.Id, out var duplicate))
                    {
                        if (userRoot is not null && string.Equals(Path.GetDirectoryName(duplicate.Directory), userRoot, StringComparison.OrdinalIgnoreCase)
                            && File.Exists(Path.Combine(duplicate.Directory, ".repository-package.json")))
                        {
                            if (Version.Parse(manifest.Version) > Version.Parse(duplicate.Manifest.Version))
                                _plugins[manifest.Id] = new Plugin { Manifest = manifest, Directory = directory, Eligible = true };
                            continue;
                        }
                        duplicate.Eligible = false; duplicate.State = ExtensionState.Failed; duplicate.Error = "Duplicate plugin package ID."; continue;
                    }
                    _plugins.Add(manifest.Id, new Plugin { Manifest = manifest, Directory = directory, Eligible = true });
                }
                catch (Exception ex)
                {
                    string id = manifest?.Id ?? "invalid-" + Path.GetFileName(directory);
                    if (!_plugins.ContainsKey(id)) _plugins.Add(id, new Plugin
                    { Manifest = manifest ?? new ExtensionManifest { Id = id, Name = Path.GetFileName(directory), Version = "0.0.0" }, Directory = directory, State = ExtensionState.Failed, Error = ex.Message });
                }
            }
        }
    }
    public Task StartEnabledAsync(IReadOnlySet<string> enabled) => _startup = StartEnabledCoreAsync(enabled);
    private async Task StartEnabledCoreAsync(IReadOnlySet<string> enabled)
    {
        var ids = Status.Where(status => status.State != ExtensionState.Failed).Select(status => status.Id).ToArray();
        lock (_plugins) foreach (string id in ids) _desired.TryAdd(id, enabled.Contains(id));
        await ReconcileAsync(null);
    }
    public async Task SetEnabledAsync(string id, bool enabled)
    {
        lock (_plugins)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_plugins.TryGetValue(id, out var plugin)) throw new KeyNotFoundException(id);
            if (enabled && !plugin.Eligible) throw new InvalidDataException(plugin.Error ?? "Invalid plugin package.");
            _desired[id] = enabled;
        }
        await ReconcileAsync(enabled ? id : null);
    }
    private async Task ApplyDesiredAsync(string id, bool manualRetry)
    {
        Plugin plugin;
        lock (_plugins) plugin = _plugins[id];
        bool enabled; lock (_plugins) enabled = _desired.GetValueOrDefault(id);
        if (enabled && !plugin.Eligible) throw new InvalidDataException(plugin.Error ?? "Invalid plugin package.");
        if (!enabled)
        {
            PluginClient client;
            lock (_plugins) { client = plugin.Client; plugin.Client = null; plugin.Commands = Array.Empty<PluginCommand>(); plugin.State = ExtensionState.Disabled; plugin.Error = null; _commands = null; }
            if (client is not null) { await client.ShutdownAsync(); client.Dispose(); }
            Notify(); return;
        }
        lock (_plugins)
        {
            if (plugin.State == ExtensionState.Running) return;
            if (BlockReason(plugin) is { } reason)
            {
                plugin.State = ExtensionState.Blocked;
                plugin.Error = reason;
                return;
            }
        }
        if (_failures.IsPaused(plugin.Manifest))
        {
            if (manualRetry) _failures.Reset(plugin.Manifest);
            else
            {
                lock (_plugins) { plugin.State = ExtensionState.Failed; plugin.Error = ExtensionFailureHistory.PauseMessage; }
                Notify();
                return;
            }
        }
        lock (_plugins) { plugin.State = ExtensionState.Starting; plugin.Error = null; }
        Notify();
        var next = new PluginClient(_worker, plugin.Directory, Path.Combine(_dataRoot, "plugin-" + id), _timeout);
        try
        {
            var response = await next.StartAsync(Snapshot(plugin), _shutdown.Token);
            if (!response.Success) throw new InvalidDataException(response.Error);
            if (response.Commands is null || response.Commands.Length > 32 || response.Commands.Any(c => c is null || string.IsNullOrWhiteSpace(c.Id)
                || c.Id.Length > 64 || string.IsNullOrWhiteSpace(c.Title) || c.Title.Length > 60 || c.Description?.Length > 500)
                || response.Commands.Select(c => c.Id).Distinct(StringComparer.Ordinal).Count() != response.Commands.Length)
                throw new InvalidDataException("Plugin registered invalid or duplicate commands.");
            lock (_plugins)
            {
                if (_disposed) throw new ObjectDisposedException(nameof(PluginManager));
                if (!_desired.GetValueOrDefault(id)) { next.Dispose(); plugin.State = ExtensionState.Disabled; return; }
                if (BlockReason(plugin) is { } lost)
                {
                    next.Dispose();
                    plugin.State = ExtensionState.Blocked;
                    plugin.Error = lost;
                    return;
                }
                plugin.Client = next; plugin.Commands = response.Commands; plugin.State = ExtensionState.Running; _commands = null;
            }
            next.Exited += () => Fault(plugin, next, "Plugin worker exited.");
            if (next.HasExited) Fault(plugin, next, "Plugin worker exited during initialization.");
        }
        catch (Exception ex)
        {
            next.Dispose();
            lock (_plugins)
            {
                bool failed = !_disposed && _desired.GetValueOrDefault(id);
                plugin.State = failed ? ExtensionState.Failed : ExtensionState.Disabled;
                plugin.Error = failed ? RecordFailure(plugin, ex.GetBaseException().Message) : null;
            }
        }
        Notify();
    }
    public async Task<PluginCommandResult> ExecuteAsync(string id, string commandId, PluginCommandContext context, CancellationToken cancellationToken = default)
    {
        Plugin plugin; PluginClient client;
        lock (_plugins)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            plugin = _plugins.TryGetValue(id, out var value) ? value : throw new KeyNotFoundException(id);
            if (plugin.State != ExtensionState.Running || !plugin.Commands.Any(command => command.Id == commandId)) throw new InvalidOperationException("Plugin command is unavailable.");
            client = plugin.Client;
        }
        cancellationToken.ThrowIfCancellationRequested();
        var execution = ExecuteCommandAsync(plugin, client, commandId, context, cancellationToken);
        try
        {
            return await execution.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Once sent, drain the response before another command can use the same pipe.
            _ = execution.ContinueWith(static task => { _ = task.Exception; }, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            throw;
        }
    }

    private async Task<PluginCommandResult> ExecuteCommandAsync(Plugin plugin, PluginClient client, string commandId,
        PluginCommandContext context, CancellationToken caller)
    {
        PluginResponse response;
        try
        {
            response = await client.RequestAsync(new PluginRequest("execute", commandId, context) { Dependencies = Snapshot(plugin) }, _shutdown.Token, queuedCancellation: caller);
            if (response.IsProtocolError) throw new InvalidDataException(response.Error);
            if (response.Success) PluginWire.ValidateResult(response.Result, plugin.Manifest.Capabilities);
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested) { throw; }
        catch (PluginRequestSkippedException) { throw new OperationCanceledException(caller); }
        catch (Exception ex) { Fault(plugin, client, ex.GetBaseException().Message); throw; }
        lock (_plugins) if (plugin.Client != client || plugin.State != ExtensionState.Running)
            throw new OperationCanceledException("Plugin was disabled while executing.");
        if (!response.Success) throw new InvalidOperationException(response.Error);
        return response.Result;
    }
    public string[] ImportExtensions => GetImportExtensions(includeStarting: false);

    // File activation and the first picker can run before the worker handshake finishes.
    public string[] GetImportExtensions(bool includeStarting)
    {
        lock (_plugins) return _plugins.Values.Where(p => p.State == ExtensionState.Running ||
                includeStarting && p.State is ExtensionState.Installed or ExtensionState.Starting && _desired.GetValueOrDefault(p.Manifest.Id))
            .SelectMany(p => p.Manifest.ImportExtensions).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    // A conversion uses a host-owned temporary file. Large media never travel over the command pipe.
    public async Task ConvertFileAsync(string input, string output)
    {
        await _startup;
        Plugin plugin;
        PluginClient client;
        lock (_plugins)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var matches = _plugins.Values.Where(p => p.State == ExtensionState.Running
                && p.Manifest.ImportExtensions.Contains(Path.GetExtension(input), StringComparer.OrdinalIgnoreCase)).ToArray();
            if (matches.Length != 1) throw new InvalidOperationException(matches.Length == 0
                ? "请先启用相应的文件导入插件。" : "多个已启用插件支持此格式，请只启用其中一个。");
            plugin = matches[0];
            client = plugin.Client;
        }
        PluginResponse response;
        try
        {
            response = await client.RequestAsync(new PluginRequest("import") { Dependencies = Snapshot(plugin), SourcePath = input, DestinationPath = output },
                _shutdown.Token, TimeSpan.FromMinutes(2));
        }
        catch (Exception ex) { Fault(plugin, client, ex.GetBaseException().Message); throw; }
        if (!response.Success) throw new InvalidDataException(response.Error);
        lock (_plugins) if (plugin.Client != client || plugin.State != ExtensionState.Running)
            throw new OperationCanceledException("文件导入插件已停用。");
    }

    private void Fault(Plugin plugin, PluginClient client, string error)
    {
        lock (_plugins)
        {
            if (plugin.Client != client || _disposed) return;
            plugin.Client = null; plugin.Commands = Array.Empty<PluginCommand>();
            _commands = null;
            bool enabled = _desired.GetValueOrDefault(plugin.Manifest.Id);
            plugin.State = enabled ? ExtensionState.Failed : ExtensionState.Disabled;
            plugin.Error = enabled ? RecordFailure(plugin, error) : null;
        }
        InvalidateConsumers();
        client.Dispose(); Notify();
    }
    private string RecordFailure(Plugin plugin, string error) => _failures.Record(plugin.Manifest)
        ? ExtensionFailureHistory.PauseMessage + " " + error : error;
    private void Notify()
    {
        lock (_plugins) _commands = null;
        foreach (Action observer in Changed?.GetInvocationList() ?? Array.Empty<Delegate>()) try { observer(); } catch { }
    }
    public async Task StopAsync()
    {
        Dispose();
        // A worker initializing or shutting down is still owned by its in-flight change.
        await _changes.WaitAsync().ConfigureAwait(false);
        _changes.Release();
    }

    public void Dispose()
    {
        PluginClient[] clients;
        lock (_plugins)
        {
            if (_disposed) return; _disposed = true;
            clients = _plugins.Values.Select(plugin => plugin.Client).Where(client => client is not null).ToArray();
            foreach (var plugin in _plugins.Values) { plugin.Client = null; plugin.Commands = Array.Empty<PluginCommand>(); }
        }
        // Process exit callbacks also take _plugins. Never dispose a process while holding that lock.
        if (_modules is not null) _modules.Changed -= OnModuleChange;
        _shutdown.Cancel();
        foreach (var client in clients) client.Dispose();
    }
}

internal sealed class PluginRequestSkippedException : OperationCanceledException { }

internal sealed class PluginClient : IDisposable
{
    private readonly string _worker, _package, _data;
    private readonly TimeSpan _timeout;
    private readonly SemaphoreSlim _requests = new(1, 1);
    private NamedPipeServerStream _pipe;
    private Process _process;
    private int _disposed;
    public event Action Exited;
    public PluginClient(string worker, string package, string data, TimeSpan timeout) { _worker = worker; _package = package; _data = data; _timeout = timeout; }
    public bool HasExited { get { try { return _process?.HasExited != false; } catch (InvalidOperationException) { return true; } } }
    public async Task<PluginResponse> StartAsync(ExtensionDependency[] dependencies, CancellationToken token)
    {
        string name = "InkCanvas-" + Guid.NewGuid().ToString("N");
        _pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        var start = new ProcessStartInfo(_worker) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(_worker)! };
        start.ArgumentList.Add("--pipe"); start.ArgumentList.Add(name);
        start.ArgumentList.Add("--package"); start.ArgumentList.Add(_package);
        start.ArgumentList.Add("--data"); start.ArgumentList.Add(_data);
        start.ArgumentList.Add("--parent"); start.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        _process = new Process { StartInfo = start, EnableRaisingEvents = true };
        _process.Exited += (_, _) => Exited?.Invoke();
        if (!_process.Start()) throw new InvalidOperationException("Plugin worker did not start.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(_timeout);
        await _pipe.WaitForConnectionAsync(timeout.Token);
        return await RequestAsync(new PluginRequest("initialize") { Dependencies = dependencies }, token);
    }
    public async Task<PluginResponse> RequestAsync(PluginRequest request, CancellationToken token, TimeSpan? requestTimeout = null,
        CancellationToken queuedCancellation = default)
    {
        using var queued = CancellationTokenSource.CreateLinkedTokenSource(token, queuedCancellation);
        try { await _requests.WaitAsync(queued.Token); }
        catch (OperationCanceledException) when (queuedCancellation.IsCancellationRequested) { throw new PluginRequestSkippedException(); }
        try
        {
            if (queuedCancellation.IsCancellationRequested) throw new PluginRequestSkippedException();
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(requestTimeout ?? _timeout);
            await PluginWire.WriteAsync(_pipe, request, timeout.Token);
            return await PluginWire.ReadAsync<PluginResponse>(_pipe, timeout.Token);
        }
        finally { _requests.Release(); }
    }
    public async Task ShutdownAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        try { await RequestAsync(new PluginRequest("shutdown"), timeout.Token); } catch { }
    }
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _pipe?.Dispose();
        try
        {
            if (_process is not null)
            {
                if (!_process.HasExited) _process.Kill(entireProcessTree: true);
                // Kill is asynchronous. Release loaded package files before disposal returns.
                _process.WaitForExit(1000);
            }
        }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception ex) { Core.Diagnostics.FileLog.WriteLogToFile("Plugin worker shutdown: " + ex.Message); }
        finally { _process?.Dispose(); }
    }
}
