using System.Reflection;
using System.Runtime.Loader;
using InkCanvas.Core.Localization;
using InkCanvas.Extensibility;

namespace InkCanvas.Extensions;

/// <summary>Owns trusted module lifecycle, dependency order, exports and rollback.</summary>
public sealed class ModuleRuntime : IDisposable
{
    private sealed class Module
    {
        public ExtensionManifest Manifest;
        public Func<IApplicationModule> Factory;
        public IApplicationModule Instance;
        public Context Context;
        public ExtensionState State;
        public bool BlockedByCycle;
        public string Error;
    }
    private readonly Dictionary<string, Module> _modules = new(StringComparer.Ordinal);
    private readonly Dictionary<Type, object> _services = new();
    private readonly Dictionary<Type, (string Owner, object Service)> _exports = new();
    private readonly List<Module> _started = new();
    private readonly Dictionary<(string Owner, string Id), (ExtensionCommand Command, Func<Task> Handler)> _commands = new();
    public IReadOnlyList<ExtensionCommand> Commands { get; private set; } = Array.Empty<ExtensionCommand>();
    private readonly ExtensionFailureHistory _failures;
    private bool _disposed, _starting, _hasStarted;
    public ModuleRuntime(string dataDirectory = null)
    {
        _failures = new(dataDirectory is null ? null : Path.GetFullPath(Path.Combine(dataDirectory, "ModuleFailureHistory.json")));
    }

    public bool CanRetry(string id) => _modules.TryGetValue(id, out var module)
        && module.Factory is not null && module.State == ExtensionState.Failed;

    public void RetryOnRestart(string id)
    {
        if (CanRetry(id)) _failures.Reset(_modules[id].Manifest);
    }
    public IReadOnlyList<ExtensionStatus> Status => _modules.Values.Select(m => new ExtensionStatus(m.Manifest.Id, DisplayName(m.Manifest), m.Manifest.Version, m.State, m.Error)).ToArray();

    public IReadOnlyList<ExtensionDependency> Dependencies(string id) =>
        _modules.TryGetValue(id, out var module)
            ? Array.AsReadOnly(ExtensionDependencies.Rules(module.Manifest).Select(Resolve).ToArray())
            : Array.Empty<ExtensionDependency>();

    internal bool Owns(string id) => _modules.ContainsKey(id);

    internal ExtensionDependency Resolve(ExtensionRequirement rule)
    {
        if (!_modules.TryGetValue(rule.Id, out var provider))
            return ExtensionDependencies.Resolve(rule, null, ExtensionState.NotInstalled);
        var status = ExtensionDependencies.Resolve(rule, provider.Manifest, _disposed ? ExtensionState.Stopped : provider.State);
        return !_disposed && provider.BlockedByCycle && status.State == DependencyState.Unavailable
            ? status with { State = DependencyState.Cycle } : status;
    }

    /// <summary>
    /// Resolves the localized display name when the manifest carries a <c>NameKey</c> that the
    /// active table knows; otherwise falls back to the plain <c>Name</c> field.
    /// </summary>
    private static string DisplayName(ExtensionManifest manifest)
    {
        if (string.IsNullOrWhiteSpace(manifest.NameKey))
        {
            return manifest.Name;
        }

        string localized = Loc.T(manifest.NameKey);
        return string.Equals(localized, manifest.NameKey, StringComparison.Ordinal) ? manifest.Name : localized;
    }
    public event Action Changed;
    public void AddService<T>(T service) where T : class => _services.Add(typeof(T), service);
    public void Register(ExtensionManifest manifest, Func<IApplicationModule> factory)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ExtensionPackages.Validate(manifest);
        if (_starting || _hasStarted) throw new InvalidOperationException("Register modules before startup.");
        if (!_modules.TryAdd(manifest.Id, new Module { Manifest = manifest, Factory = factory, State = ExtensionState.Installed })) throw new InvalidDataException("Duplicate module ID.");
    }
    public void RegisterPackage(string id, string name, string manifestPath)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_hasStarted) throw new InvalidOperationException("Register modules before startup.");
        if (!File.Exists(manifestPath))
        {
            var missing = new ExtensionManifest { Id = id, Name = name, Version = "0.0.0", EntryType = "NotInstalled" };
            ExtensionPackages.Validate(missing);
            if (!_modules.TryAdd(id, new Module { Manifest = missing, State = ExtensionState.NotInstalled })) throw new InvalidDataException("Duplicate module ID.");
            return;
        }
        try
        {
            var manifest = ExtensionPackages.Read(manifestPath);
            if (manifest.Id != id) throw new InvalidDataException("Module package identity does not match its host registration.");
            string entry = ExtensionPackages.EntryPath(Path.GetDirectoryName(manifestPath)!, manifest.EntryAssembly);
            Type entryType = null;
            Register(manifest, () =>
            {
                entryType ??= new ModuleLoadContext(entry).LoadFromAssemblyPath(entry).GetType(manifest.EntryType, true)!;
                return Activator.CreateInstance(entryType) as IApplicationModule ?? throw new InvalidDataException("Module does not implement IApplicationModule.");
            });
        }
        catch (Exception ex)
        {
            _modules.Add(id, new Module { Manifest = new ExtensionManifest { Id = id, Name = name, Version = "0.0.0" }, State = ExtensionState.Failed, Error = ex.Message });
        }
    }
    public void DiscoverPackages(ExtensionInstallStore installs, string appDirectory)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (string root in new[] { installs.UserModules, Path.Combine(appDirectory, "Modules") })
        {
            if (!Directory.Exists(root)) continue;
            foreach (string directory in Directory.EnumerateDirectories(root))
            {
                string id = Path.GetFileName(directory);
                if (_modules.ContainsKey(id) || !ids.Add(id)) continue;
                if (!File.Exists(Path.Combine(directory, "module.json"))) continue;
                try
                {
                    var manifest = ExtensionPackages.Read(installs.ModuleManifest(appDirectory, id));
                    if (manifest.Id != id) continue;
                    RegisterPackage(id, manifest.Name, installs.ModuleManifest(appDirectory, id));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException) { }
            }
        }
    }
    public void Start(IReadOnlySet<string> disabled)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_hasStarted) throw new InvalidOperationException("Module startup can only run once.");
        _hasStarted = true; _starting = true;
        foreach (var module in _modules.Values.Where(module => disabled.Contains(module.Manifest.Id))) module.State = ExtensionState.Disabled;
        foreach (var module in _modules.Values) Start(module, new HashSet<string>(StringComparer.Ordinal));
        _starting = false; Notify();
    }

    /// <summary>Apply a saved preference on the UI thread for a module that supports live activation.</summary>
    public void ApplyEnabledPreference(string id, IReadOnlySet<string> disabled)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_hasStarted || _starting) throw new InvalidOperationException("Modules must finish startup first.");
        if (!_modules.TryGetValue(id, out var module) || module.Factory is null) return;
        bool disable = disabled.Contains(id);
        if (disable == (module.State == ExtensionState.Disabled)) return;

        var affected = new List<Module> { module };
        var included = new HashSet<string>(StringComparer.Ordinal) { id };
        for (int index = 0; index < affected.Count; index++)
        {
            string provider = affected[index].Manifest.Id;
            foreach (var candidate in _modules.Values)
                if (!included.Contains(candidate.Manifest.Id) && ExtensionDependencies.Rules(candidate.Manifest)
                    .Any(rule => !rule.Optional && rule.Id == provider))
                {
                    included.Add(candidate.Manifest.Id);
                    affected.Add(candidate);
                }
        }

        if (disable)
        {
            module.State = ExtensionState.Disabled;
            module.Error = null;
            foreach (var active in _started.AsEnumerable().Reverse().Where(item => included.Contains(item.Manifest.Id)).ToArray())
            {
                Stop(active);
                active.State = disabled.Contains(active.Manifest.Id) ? ExtensionState.Disabled : ExtensionState.Blocked;
            }
            foreach (var dependent in affected.Skip(1).Where(item => item.State == ExtensionState.Blocked && !item.BlockedByCycle))
            {
                var missing = ExtensionDependencies.Rules(dependent.Manifest).Where(rule => !rule.Optional).Select(Resolve)
                    .FirstOrDefault(result => !result.Available);
                dependent.Error = missing is null ? null : ExtensionDependencies.Reason(missing);
            }
        }
        else
        {
            module.State = ExtensionState.Installed;
            foreach (var dependent in affected.Skip(1))
                if (dependent.State == ExtensionState.Blocked && !dependent.BlockedByCycle && !disabled.Contains(dependent.Manifest.Id))
                {
                    dependent.State = ExtensionState.Installed;
                    dependent.Error = null;
                }
            foreach (var current in affected.Where(item => item.State == ExtensionState.Installed))
                Start(current, new HashSet<string>(StringComparer.Ordinal));
        }
        Notify();
    }

    private bool Start(Module module, HashSet<string> visiting)
    {
        if (module.State == ExtensionState.Running) return true;
        if (module.State is ExtensionState.Failed or ExtensionState.Disabled or ExtensionState.Blocked or ExtensionState.Stopped or ExtensionState.NotInstalled) return false;
        if (_failures.IsPaused(module.Manifest))
        {
            module.State = ExtensionState.Failed;
            module.Error = ExtensionFailureHistory.PauseMessage;
            return false;
        }
        if (!visiting.Add(module.Manifest.Id))
        {
            module.State = ExtensionState.Blocked;
            module.BlockedByCycle = true;
            module.Error = "Module dependency cycle.";
            return false;
        }
        if (visiting.Count > ExtensionDependencies.MaxDepth)
        {
            visiting.Remove(module.Manifest.Id);
            module.State = ExtensionState.Blocked;
            module.Error = "Module dependency limit exceeded.";
            return false;
        }
        foreach (var rule in ExtensionDependencies.Rules(module.Manifest).Where(r => !r.Optional))
        {
            if (_modules.TryGetValue(rule.Id, out var dependency)) Start(dependency, visiting);
            var result = Resolve(rule);
            if (!result.Available)
            {
                module.State = ExtensionState.Blocked;
                module.BlockedByCycle = result.State == DependencyState.Cycle;
                module.Error ??= ExtensionDependencies.Reason(result);
                visiting.Remove(module.Manifest.Id); return false;
            }
        }
        visiting.Remove(module.Manifest.Id);
        module.State = ExtensionState.Starting; module.Context = new Context(this, module);
        try
        {
            module.Instance = module.Factory(); module.Instance.Start(module.Context);
            if (module.State != ExtensionState.Starting) return false;
            module.State = ExtensionState.Running; _started.Add(module); return true;
        }
        catch (Exception ex) { Fail(module, ex); return false; }
    }
    public bool Invoke<T>(Action<T> callback) where T : class
    {
        if (_disposed || !_exports.TryGetValue(typeof(T), out var value)) return false;
        var module = _modules[value.Owner];
        try { callback((T)value.Service); return true; }
        catch (Exception ex) { Fail(module, ex); return false; }
    }
    public bool HasExport<T>() where T : class => !_disposed && _exports.ContainsKey(typeof(T));
    public T GetExport<T>() where T : class => !_disposed && _exports.TryGetValue(typeof(T), out var value) ? (T)value.Service : null;
    public bool TryExecuteCommand(ExtensionCommand command, out Task execution)
    {
        execution = Task.CompletedTask;
        if (_disposed || !_commands.TryGetValue((command.PluginId, command.CommandId), out var entry)
            || _modules[command.PluginId].State != ExtensionState.Running) return false;
        execution = ExecuteAsync(entry.Handler);
        return true;
    }
    private static async Task ExecuteAsync(Func<Task> handler) => await handler();
    private void Fail(Module module, Exception error, bool recordFailure = true)
    {
        if (module.State is ExtensionState.Failed or ExtensionState.Stopped) return;
        foreach (var dependent in _started.AsEnumerable().Reverse().Where(item => item.Manifest.Dependencies.Contains(module.Manifest.Id)).ToArray())
            Fail(dependent, new InvalidOperationException($"Required module failed: {module.Manifest.Id}"), recordFailure: false);
        Stop(module);
        module.State = ExtensionState.Failed;
        module.Error = error.GetBaseException().Message;
        if (recordFailure && _failures.Record(module.Manifest))
            module.Error = ExtensionFailureHistory.PauseMessage + " " + module.Error;
        Notify();
    }
    private void Stop(Module module)
    {
        if (module.State != ExtensionState.Disabled) module.State = ExtensionState.Stopped;
        _started.Remove(module);
        foreach (var key in _commands.Keys.Where(key => key.Owner == module.Manifest.Id).ToArray()) _commands.Remove(key);
        foreach (var type in _exports.Where(item => item.Value.Owner == module.Manifest.Id).Select(item => item.Key).ToArray()) _exports.Remove(type);
        try { module.Instance?.Stop(); } catch (Exception ex) { module.Error = ex.Message; }
        module.Context?.Dispose(); module.Instance = null; module.Context = null;
    }
    private void Notify()
    {
        Commands = Array.AsReadOnly(_commands.Values.Select(entry => entry.Command)
            .Where(command => _modules[command.PluginId].State == ExtensionState.Running).ToArray());
        foreach (Action observer in Changed?.GetInvocationList() ?? Array.Empty<Delegate>()) try { observer(); } catch { }
    }
    public void Dispose()
    {
        if (_disposed) return; _disposed = true;
        foreach (var module in _started.AsEnumerable().Reverse().ToArray())
            if (module.State == ExtensionState.Running) Stop(module);
        _exports.Clear(); _services.Clear(); _started.Clear();
        _commands.Clear(); Commands = Array.Empty<ExtensionCommand>();
        Notify();
    }
    private sealed class Context(ModuleRuntime runtime, Module owner) : IModuleContext, IDisposable
    {
        private readonly Stack<Action> _cleanup = new();
        private bool _disposed;
        public IReadOnlyList<ExtensionDependency> Dependencies => runtime.Dependencies(owner.Manifest.Id);
        public T GetService<T>() where T : class
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (runtime._services.TryGetValue(typeof(T), out var service)) return (T)service;
            if (runtime._exports.TryGetValue(typeof(T), out var export) &&
                Dependencies.Any(item => item.Id == export.Owner && item.Available))
                return (T)export.Service;
            throw new InvalidOperationException($"Service unavailable: {typeof(T).Name}");
        }
        public void Export<T>(T service) where T : class
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            runtime._exports.Add(typeof(T), (owner.Manifest.Id, service ?? throw new ArgumentNullException(nameof(service))));
        }
        public void RegisterCleanup(Action cleanup) { if (_disposed) cleanup(); else _cleanup.Push(cleanup); }
        public void RegisterCommand(ModuleCommand command, Func<Task> handler)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ArgumentNullException.ThrowIfNull(command);
            ArgumentNullException.ThrowIfNull(handler);
            if (owner.State != ExtensionState.Starting) throw new InvalidOperationException("Register module commands during startup.");
            if (string.IsNullOrWhiteSpace(command.Id) || string.IsNullOrWhiteSpace(command.Title))
                throw new ArgumentException("Module commands require an ID and title.");
            var entry = new ExtensionCommand(owner.Manifest.Id, command.Id, command.Title, command.Description)
            { Glyph = command.Glyph, Placement = command.Placement, ShowOnDesktop = command.ShowOnDesktop };
            runtime._commands.Add((owner.Manifest.Id, command.Id), (entry, handler));
        }
        public Action Protect(Action callback) => () =>
        {
            if (_disposed || owner.State is not (ExtensionState.Running or ExtensionState.Starting)) return;
            try { callback(); } catch (Exception ex) { runtime.Fail(owner, ex); }
        };
        public void Dispose() { _disposed = true; while (_cleanup.TryPop(out var cleanup)) try { cleanup(); } catch { } }
    }
    private sealed class ModuleLoadContext(string entry) : AssemblyLoadContext(isCollectible: false)
    {
        private readonly AssemblyDependencyResolver _resolver = new(entry);
        private static readonly HashSet<string> Shared = new(StringComparer.Ordinal)
        {
            "InkCanvas.Extensibility", "InkCanvas.Host.Contracts", "InkCanvas.Core", "InkCanvas.Platform",
            "InkCanvas.Ink", "InkCanvas.Features", "InkCanvas.Controls", "Microsoft.WinUI",
            "Microsoft.InteractiveExperiences.Projection", "Microsoft.Windows.SDK.NET", "WinRT.Runtime", "Microsoft.Graphics.Canvas", "Microsoft.Graphics.Canvas.Interop",
            // FilledInkGeometry and the PDF module exchange Clipper paths across this boundary.
            "Clipper2Lib",
        };
        protected override Assembly Load(AssemblyName name)
        {
            if (Shared.Contains(name.Name)) return Default.LoadFromAssemblyName(name);
            string path = _resolver.ResolveAssemblyToPath(name);
            return path is null ? null : LoadFromAssemblyPath(path);
        }
        protected override nint LoadUnmanagedDll(string name)
        {
            string path = _resolver.ResolveUnmanagedDllToPath(name);
            return path is null ? 0 : LoadUnmanagedDllFromPath(path);
        }
    }
}
