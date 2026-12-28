using InkCanvas.Extensibility;

namespace InkCanvas.Extensions;

public sealed partial class PluginManager
{
    private ModuleRuntime _modules;

    /// <summary>Only explicitly enabled plugins can start. Modules are never loaded by the plugin worker.</summary>
    public Task StartEnabledAsync(IReadOnlySet<string> enabled, ModuleRuntime modules)
    {
        AttachModules(modules);
        return StartEnabledAsync(enabled);
    }

    public Task StartAuthorizedAsync(ExtensionPreferences preferences, ModuleRuntime modules)
    {
        AttachModules(modules);
        lock (_plugins)
        {
            _requireApproval = true;
            foreach (var plugin in _plugins.Values.Where(plugin => plugin.Eligible && preferences.EnabledPlugins.Contains(plugin.Manifest.Id)))
            {
                if (preferences.PluginApprovals.TryGetValue(plugin.Manifest.Id, out var approval) && approval is not null)
                    plugin.Approval = approval;
                else RequireApproval(plugin);
            }
        }
        return StartEnabledAsync(new HashSet<string>(preferences.EnabledPlugins, StringComparer.Ordinal));
    }

    private void AttachModules(ModuleRuntime modules)
    {
        lock (_plugins)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_modules is not null) throw new InvalidOperationException("Modules already attached.");
            _modules = modules ?? throw new ArgumentNullException(nameof(modules));
            _modules.Changed += OnModuleChange;
        }
    }

    public IReadOnlyList<ExtensionDependency> Dependencies(string id)
    {
        lock (_plugins) return _plugins.TryGetValue(id, out var plugin) && plugin.Eligible
            ? Array.AsReadOnly(Snapshot(plugin)) : Array.Empty<ExtensionDependency>();
    }

    private ExtensionDependency Resolve(ExtensionRequirement rule)
    {
        // A plugin must never impersonate a missing or disabled trusted module.
        if (_modules?.Owns(rule.Id) == true) return _modules.Resolve(rule);
        if (!_plugins.TryGetValue(rule.Id, out var provider))
            return ExtensionDependencies.Resolve(rule, null, ExtensionState.NotInstalled);
        var state = _desired.GetValueOrDefault(rule.Id) ? provider.State : ExtensionState.Disabled;
        var status = ExtensionDependencies.Resolve(rule, provider.Manifest, state);
        return provider.BlockedByCycle && state == ExtensionState.Blocked && status.State == DependencyState.Unavailable
            ? status with { State = DependencyState.Cycle } : status;
    }

    private ExtensionDependency[] Snapshot(Plugin plugin)
    {
        lock (_plugins) return ExtensionDependencies.Rules(plugin.Manifest).Select(Resolve).ToArray();
    }

    private string BlockReason(Plugin plugin)
    {
        if (_modules?.Owns(plugin.Manifest.Id) == true) return "Plugin identity reserved by a module.";
        var missing = Snapshot(plugin).FirstOrDefault(item => !item.Optional && !item.Available);
        return missing is null ? null : ExtensionDependencies.Reason(missing);
    }

    // Build a stable provider-first order. A cycle affects only the corresponding hard edges.
    // An optional provider never starts implicitly and never changes startup eligibility.
    private List<Plugin> StartupOrder()
    {
        var ordered = new List<Plugin>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var path = new HashSet<string>(StringComparer.Ordinal);
        foreach (var plugin in _plugins.Values) plugin.BlockedByCycle = false;
        void Visit(Plugin plugin)
        {
            var id = plugin.Manifest.Id;
            if (!plugin.Eligible || visited.Contains(id)) return;
            if (path.Count >= ExtensionDependencies.MaxDepth || !path.Add(id))
            {
                plugin.State = ExtensionState.Blocked;
                plugin.BlockedByCycle = path.Contains(id);
                plugin.Error = plugin.BlockedByCycle ? $"Dependency cycle: {id}" : "Plugin dependency limit exceeded.";
                visited.Add(id);
                return;
            }
            if (_desired.GetValueOrDefault(id))
                foreach (var dependency in plugin.Manifest.Dependencies)
                    if (_modules?.Owns(dependency) != true && _plugins.TryGetValue(dependency, out var provider))
                    {
                        Visit(provider);
                        plugin.BlockedByCycle |= provider.BlockedByCycle;
                    }
            path.Remove(id);
            if (visited.Add(id)) ordered.Add(plugin);
        }
        foreach (var plugin in _plugins.Values) Visit(plugin);
        return ordered;
    }

    private async Task ReconcileAsync(string retry)
    {
        await _changes.WaitAsync();
        try
        {
            List<Plugin> order;
            lock (_plugins)
            {
                if (_disposed) return;
                order = StartupOrder();
            }
            // Withdraw actions and terminate consumers before shutting down their provider.
            InvalidateConsumers();
            foreach (var plugin in order)
            {
                lock (_plugins)
                {
                    if (_disposed) return;
                    if (plugin.State == ExtensionState.Failed && retry != plugin.Manifest.Id &&
                        _desired.GetValueOrDefault(plugin.Manifest.Id)) continue;
                }
                await ApplyDesiredAsync(plugin.Manifest.Id, plugin.Manifest.Id == retry);
            }
            Notify();
        }
        finally { _changes.Release(); }
    }

    private void OnModuleChange()
    {
        InvalidateConsumers();
        Notify();
        lock (_plugins)
        {
            if (_disposed || !_plugins.Values.Any(plugin => plugin.State == ExtensionState.Blocked
                && _desired.GetValueOrDefault(plugin.Manifest.Id) && !plugin.NeedsApproval && BlockReason(plugin) is null))
                return;
        }
        _ = ReconcileModuleChangeAsync();
    }

    private async Task ReconcileModuleChangeAsync()
    {
        try { await ReconcileAsync(null); }
        catch (Exception error)
        {
            Core.Diagnostics.FileLog.WriteLogToFile("Plugin dependency recovery: " + error.GetType().Name);
        }
    }

    private void InvalidateConsumers()
    {
        var clients = new List<PluginClient>();
        lock (_plugins)
        {
            if (_disposed) return;
            bool changed;
            do
            {
                changed = false;
                foreach (var plugin in _plugins.Values)
                {
                    if (plugin.State != ExtensionState.Running || BlockReason(plugin) is not { } reason) continue;
                    clients.Add(plugin.Client);
                    plugin.Client = null;
                    plugin.State = ExtensionState.Blocked;
                    plugin.Error = reason;
                    plugin.Actions = Array.Empty<ExtensionCommand>();
                    _commands = null;
                    changed = true;
                }
            } while (changed);
        }
        // Exited takes the same lock. Do not block a callback while terminating a process.
        for (int i = clients.Count - 1; i >= 0; i--) clients[i].Dispose();
    }
}
