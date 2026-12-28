using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using InkCanvas.Core.Localization;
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
        public ExtensionCommand[] Actions = Array.Empty<ExtensionCommand>();
        public PluginApproval Approval;
        public Task Retirement = Task.CompletedTask;
        public long IntentVersion;
        public bool NeedsApproval;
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
    private bool _requireApproval;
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
    public bool RequiresApproval(string id)
    {
        lock (_plugins) return _plugins.TryGetValue(id, out var plugin) && plugin.NeedsApproval;
    }
    public IReadOnlyList<ExtensionStatus> Status { get { lock (_plugins) return _plugins.Values.Select(p => new ExtensionStatus(p.Manifest.Id, p.Manifest.Name, p.Manifest.Version, p.State, p.Error)).ToArray(); } }
    public IReadOnlyList<ExtensionCommand> Commands
    {
        get { lock (_plugins) return _disposed ? Array.Empty<ExtensionCommand>() : _commands ??= Array.AsReadOnly(_plugins.Values.Where(IsActive).SelectMany(p => p.Actions).ToArray()); }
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
        lock (_plugins) foreach (string id in ids) _desired.TryAdd(id, enabled.Contains(id) && !_plugins[id].NeedsApproval);
        await ReconcileAsync(null);
    }

    public Task<(string Name, PluginApproval Approval)> ReviewApprovalAsync(string id)
    {
        Plugin plugin;
        lock (_plugins)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_plugins.TryGetValue(id, out plugin) || !plugin.Eligible || _modules?.Owns(id) == true)
                throw new InvalidOperationException("Plugin package is unavailable.");
        }
        return Task.Run(() => (plugin.Manifest.Name, ReadApproval(plugin)));
    }

    private static PluginApproval ReadApproval(Plugin plugin)
    {
        var approval = PluginApproval.Read(plugin.Directory, out var current);
        if (JsonSerializer.Serialize(current) != JsonSerializer.Serialize(plugin.Manifest))
            throw new InvalidDataException("Plugin manifest changed after discovery.");
        return approval;
    }

    public async Task SetEnabledAsync(string id, bool enabled, PluginApproval approval = null)
    {
        bool invalidateConsumers;
        lock (_plugins)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_plugins.TryGetValue(id, out var plugin)) throw new KeyNotFoundException(id);
            if (enabled && !plugin.Eligible) throw new InvalidDataException(plugin.Error ?? "Invalid plugin package.");
            if (enabled && _requireApproval && approval is null)
                throw new InvalidOperationException(Loc.T("settings.extensions.pluginApproval.pending"));
            invalidateConsumers = !enabled || plugin.Client is not null && approval is not null
                && plugin.Approval?.Matches(approval) != true;
            plugin.IntentVersion++;
            plugin.Approval = enabled ? approval : null;
            plugin.NeedsApproval = false;
            _desired[id] = enabled;
            _commands = null;
            if (invalidateConsumers)
            {
                var retired = plugin.Client;
                plugin.Client = null;
                plugin.Actions = Array.Empty<ExtensionCommand>();
                plugin.State = enabled ? ExtensionState.Installed : ExtensionState.Disabled;
                plugin.Error = null;
                if (retired is not null)
                {
                    retired.RevokeInvocations();
                    plugin.Retirement = Task.Run(async () =>
                    {
                        try { await retired.ShutdownAsync(); }
                        finally { retired.Dispose(); }
                    });
                }
            }
        }
        if (invalidateConsumers) InvalidateConsumers();
        Notify();
        await ReconcileAsync(enabled ? id : null);
    }
    private async Task ApplyDesiredAsync(string id, bool manualRetry)
    {
        Plugin plugin;
        lock (_plugins) plugin = _plugins[id];
        Task retirement;
        lock (_plugins) retirement = plugin.Retirement;
        await retirement;
        PluginApproval approval;
        long intentVersion;
        lock (_plugins)
        {
            if (!_desired.GetValueOrDefault(id))
            {
                if (!plugin.NeedsApproval) { plugin.State = ExtensionState.Disabled; plugin.Error = null; }
                return;
            }
            if (!plugin.Eligible) throw new InvalidDataException(plugin.Error ?? "Invalid plugin package.");
            if (plugin.State == ExtensionState.Running) return;
            if (BlockReason(plugin) is { } reason)
            {
                plugin.State = ExtensionState.Blocked;
                plugin.Error = reason;
                return;
            }
            approval = plugin.Approval;
            intentVersion = plugin.IntentVersion;
        }
        if (_requireApproval || approval is not null)
        {
            bool valid;
            try { valid = approval is not null && approval.Matches(await Task.Run(() => ReadApproval(plugin))); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
            { valid = false; }
            lock (_plugins)
            {
                if (_disposed || plugin.IntentVersion != intentVersion) return;
                if (!valid)
                {
                    _desired[id] = false;
                    RequireApproval(plugin);
                    return;
                }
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
        lock (_plugins)
        {
            if (_disposed || plugin.IntentVersion != intentVersion || !_desired.GetValueOrDefault(id)) return;
            plugin.State = ExtensionState.Starting;
            plugin.Error = null;
        }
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
                if (plugin.IntentVersion != intentVersion) { next.Dispose(); return; }
                if (BlockReason(plugin) is { } lost)
                {
                    next.Dispose();
                    plugin.State = ExtensionState.Blocked;
                    plugin.Error = lost;
                    return;
                }
                plugin.Client = next;
                plugin.Actions = response.Commands.Select(command => new ExtensionCommand(id, command.Id, command.Title, command.Description)).ToArray();
                plugin.State = ExtensionState.Running;
                _commands = null;
            }
            next.Exited += () => Fault(plugin, next, "Plugin worker exited.");
            if (next.HasExited) Fault(plugin, next, "Plugin worker exited during initialization.");
        }
        catch (Exception ex)
        {
            next.Dispose();
            lock (_plugins)
            {
                if (plugin.IntentVersion != intentVersion) return;
                bool failed = !_disposed && _desired.GetValueOrDefault(id);
                plugin.State = failed ? ExtensionState.Failed : ExtensionState.Disabled;
                plugin.Error = failed ? RecordFailure(plugin, ex.GetBaseException().Message) : null;
            }
        }
        Notify();
    }

    private static void RequireApproval(Plugin plugin)
    {
        plugin.NeedsApproval = true;
        plugin.State = ExtensionState.Blocked;
        plugin.Error = Loc.T("settings.extensions.pluginApproval.pending");
    }

    private bool IsActive(Plugin plugin) => !_disposed && _desired.GetValueOrDefault(plugin.Manifest.Id)
        && plugin.State == ExtensionState.Running && plugin.Client is not null && BlockReason(plugin) is null;
    public async Task<PluginCommandResult> ExecuteAsync(string id, string commandId, PluginCommandContext context, CancellationToken cancellationToken = default)
    {
        var (plugin, client) = FindCommand(id, commandId);
        return await WaitForCommandAsync(plugin, client, commandId, context, cancellationToken);
    }

    public async Task<PluginCommandExecution> ExecuteAuthorizedAsync(ExtensionCommand action, PluginCommandContext context,
        CancellationToken cancellationToken = default)
    {
        var (plugin, client) = FindCommand(action.PluginId, action.CommandId, action);
        var result = await WaitForCommandAsync(plugin, client, action.CommandId, context, cancellationToken);
        return new(result, Authorize(plugin, client));
    }

    private (Plugin Plugin, PluginClient Client) FindCommand(string id, string commandId, ExtensionCommand action = null)
    {
        lock (_plugins)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var plugin = _plugins.TryGetValue(id, out var value) ? value : throw new KeyNotFoundException(id);
            if (!IsActive(plugin) || !plugin.Actions.Any(command => action is null
                ? command.CommandId == commandId : ReferenceEquals(command, action)))
                throw new InvalidOperationException("Plugin command is unavailable.");
            return (plugin, plugin.Client);
        }
    }

    private PluginOperation Authorize(Plugin plugin, PluginClient client) => new(apply =>
    {
        lock (_plugins)
        {
            if (!IsActive(plugin) || plugin.Client != client) return false;
            apply();
            return true;
        }
    });

    private async Task<PluginCommandResult> WaitForCommandAsync(Plugin plugin, PluginClient client, string commandId,
        PluginCommandContext context, CancellationToken cancellationToken)
    {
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
        lock (_plugins) if (plugin.Client != client || !IsActive(plugin))
            throw new OperationCanceledException("Plugin was disabled while executing.");
        if (!response.Success) throw new InvalidOperationException(response.Error);
        return response.Result;
    }
    public string[] ImportExtensions => GetImportExtensions(includeStarting: false);

    // File activation and the first picker can run before the worker handshake finishes.
    public string[] GetImportExtensions(bool includeStarting)
    {
        lock (_plugins) return _plugins.Values.Where(p => IsActive(p) ||
                includeStarting && _desired.GetValueOrDefault(p.Manifest.Id) &&
                (p.State == ExtensionState.Starting || !_requireApproval && p.State == ExtensionState.Installed))
            .SelectMany(p => p.Manifest.ImportExtensions).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    // A conversion uses a host-owned temporary file. Large media never travel over the command pipe.
    public async Task ConvertFileAsync(string input, string output)
        => await ConvertAuthorizedFileAsync(input, output);

    public async Task<PluginOperation> ConvertAuthorizedFileAsync(string input, string output)
    {
        await _startup;
        Plugin plugin;
        PluginClient client;
        lock (_plugins)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var matches = _plugins.Values.Where(p => IsActive(p)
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
        catch (PluginRequestSkippedException) { throw new OperationCanceledException("文件导入插件已停用。"); }
        catch (Exception ex) { Fault(plugin, client, ex.GetBaseException().Message); throw; }
        if (!response.Success) throw new InvalidDataException(response.Error);
        lock (_plugins) if (plugin.Client != client || !IsActive(plugin))
            throw new OperationCanceledException("文件导入插件已停用。");
        return Authorize(plugin, client);
    }

    private void Fault(Plugin plugin, PluginClient client, string error)
    {
        lock (_plugins)
        {
            if (plugin.Client != client || _disposed) return;
            plugin.Client = null; plugin.Actions = Array.Empty<ExtensionCommand>();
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
        Task[] retirements;
        lock (_plugins) retirements = _plugins.Values.Select(plugin => plugin.Retirement).ToArray();
        await Task.WhenAll(retirements).ConfigureAwait(false);
    }

    public void Dispose()
    {
        PluginClient[] clients;
        lock (_plugins)
        {
            if (_disposed) return; _disposed = true;
            clients = _plugins.Values.Select(plugin => plugin.Client).Where(client => client is not null).ToArray();
            foreach (var plugin in _plugins.Values) { plugin.Client = null; plugin.Actions = Array.Empty<ExtensionCommand>(); }
        }
        // Process exit callbacks also take _plugins. Never dispose a process while holding that lock.
        if (_modules is not null) _modules.Changed -= OnModuleChange;
        _shutdown.Cancel();
        foreach (var client in clients) client.Dispose();
    }
}

public sealed record PluginCommandExecution(PluginCommandResult Result, PluginOperation Authorization);

/// <summary>A result can change host state only while the original worker is still authorized.</summary>
public sealed class PluginOperation
{
    private readonly Func<Action, bool> _apply;
    internal PluginOperation(Func<Action, bool> apply) => _apply = apply;
    public bool TryApply(Action apply)
    {
        ArgumentNullException.ThrowIfNull(apply);
        return _apply(apply);
    }
}

internal sealed class PluginRequestSkippedException : OperationCanceledException { }

internal sealed class PluginClient : IDisposable
{
    private readonly string _worker, _package, _data;
    private readonly TimeSpan _timeout;
    private readonly SemaphoreSlim _requests = new(1, 1);
    private readonly CancellationTokenSource _invocations = new();
    private readonly CancellationToken _invocationToken;
    private NamedPipeServerStream _pipe;
    private Process _process;
    private int _disposed;
    public event Action Exited;
    public PluginClient(string worker, string package, string data, TimeSpan timeout)
    {
        _worker = worker; _package = package; _data = data; _timeout = timeout;
        _invocationToken = _invocations.Token;
    }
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
        var authorization = request.Method is "execute" or "import" ? _invocationToken : CancellationToken.None;
        using var queued = CancellationTokenSource.CreateLinkedTokenSource(token, queuedCancellation, authorization);
        try { await _requests.WaitAsync(queued.Token); }
        catch (OperationCanceledException) when (queuedCancellation.IsCancellationRequested || authorization.IsCancellationRequested)
        { throw new PluginRequestSkippedException(); }
        try
        {
            if (queuedCancellation.IsCancellationRequested || authorization.IsCancellationRequested) throw new PluginRequestSkippedException();
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(requestTimeout ?? _timeout);
            await PluginWire.WriteAsync(_pipe, request, timeout.Token);
            return await PluginWire.ReadAsync<PluginResponse>(_pipe, timeout.Token);
        }
        finally { _requests.Release(); }
    }
    public void RevokeInvocations() => _invocations.Cancel();

    public async Task ShutdownAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        try { await RequestAsync(new PluginRequest("shutdown"), timeout.Token); } catch { }
    }
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _invocations.Cancel();
        _invocations.Dispose();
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
