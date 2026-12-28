using System.IO.Compression;
using System.Text.Json;
using InkCanvas.Core.Update;
using InkCanvas.Extensibility;
using InkCanvas.Extensions;
using Xunit;

namespace InkCanvas.Core.Tests;

public sealed partial class ExtensionRuntimeTests
{
    [Fact]
    public async Task DisablingAPluginCancelsCommandsThatHaveNotReachedItsWorker()
    {
        const string id = "test.gated-command";
        using var fixture = new PluginsFixture();
        fixture.Add(id, "GatedCommand");
        using var manager = fixture.Manager();
        manager.Discover(fixture.Packages);
        await manager.StartEnabledAsync(new HashSet<string> { id });
        PluginCommandContext context = new(80, 60, "board");
        var busy = manager.ExecuteAsync(id, "hold", context);
        string data = Path.Combine(fixture.Data, "plugin-" + id);
        Task disabling = Task.CompletedTask;
        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            while (!File.Exists(Path.Combine(data, "command-waiting"))) await Task.Delay(20, deadline.Token);
            var queued = manager.ExecuteAsync(id, "next", context);
            disabling = manager.SetEnabledAsync(id, false);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued.WaitAsync(TimeSpan.FromSeconds(1)));
        }
        finally
        {
            Directory.CreateDirectory(data);
            File.WriteAllText(Path.Combine(data, "resume-command"), "");
            await disabling;
        }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => busy);
        Assert.False(File.Exists(Path.Combine(data, "next-invoked")));
    }

    [Fact]
    public async Task DisabledPluginImmediatelyLosesCommandsAndPreviouslyIssuedResults()
    {
        const string status = "test.status";
        const string gated = "test.gated";
        using var fixture = new PluginsFixture();
        fixture.Add(status, "DescribeDependencies");
        fixture.Add(gated, "GatedStartup");
        using var manager = fixture.Manager();
        manager.Discover(fixture.Packages);
        await manager.StartEnabledAsync(new HashSet<string> { status });
        var current = Assert.Single(manager.Commands);
        PluginCommandContext context = new(80, 60, "board");
        var result = await manager.ExecuteAuthorizedAsync(current, context);
        var starting = manager.SetEnabledAsync(gated, true);
        string gate = Path.Combine(fixture.Data, "plugin-" + gated);
        Task stop = Task.CompletedTask;
        Task restart = Task.CompletedTask;
        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            while (!File.Exists(Path.Combine(gate, "startup-waiting"))) await Task.Delay(20, deadline.Token);
            stop = manager.SetEnabledAsync(status, false);
            Assert.False(stop.IsCompleted);
            Assert.DoesNotContain(manager.Commands, item => item.PluginId == status);
            Assert.False(result.Authorization.TryApply(() => throw new InvalidOperationException("Revoked result was used.")));
            await Assert.ThrowsAsync<InvalidOperationException>(() => manager.ExecuteAsync(status, current.CommandId, context));
            restart = manager.SetEnabledAsync(status, true);
        }
        finally
        {
            Directory.CreateDirectory(gate);
            File.WriteAllText(Path.Combine(gate, "resume-startup"), "");
            await Task.WhenAll(starting, stop, restart);
        }

        var replacement = Assert.Single(manager.Commands);
        Assert.NotSame(current, replacement);
        await Assert.ThrowsAsync<InvalidOperationException>(() => manager.ExecuteAuthorizedAsync(current, context));
        Assert.False(result.Authorization.TryApply(() => throw new InvalidOperationException("An earlier approval was restored.")));
        var renewed = await manager.ExecuteAuthorizedAsync(replacement, context);
        Assert.True(renewed.Authorization.TryApply(() => { }));
    }

    [Fact]
    public async Task VerifiedMinorUpdateKeepsApprovalButPermissionExpansionAndChangedIdentityRequireReview()
    {
        const string id = "sample.guide-lines";
        using var fixture = new PluginsFixture();
        string profile = Path.Combine(fixture.Root, "profile");
        var install = new ExtensionInstallStore(profile);
        var preferences = new ExtensionPreferencesStore(profile);
        string bundled = Path.Combine(fixture.Root, "bundled");
        await StageAsync("1.0.0", "DescribeDependencies", [PluginCapability.Notifications]);
        install.ApplyPending();
        Assert.True(Assert.Single(install.Results).Success);

        var selected = preferences.Load();
        selected.EnabledPlugins.Add(id);
        preferences.Save(selected);
        using (var modules = new ModuleRuntime())
        using (var manager = fixture.Manager())
        {
            manager.DiscoverManaged(bundled, install.UserPlugins);
            await manager.StartAuthorizedAsync(preferences.Load(), modules);
            Assert.Empty(manager.Commands);
            Assert.True(manager.RequiresApproval(id));
            var review = await manager.ReviewApprovalAsync(id);
            selected.PluginApprovals[id] = review.Approval;
            preferences.Save(selected);
            await manager.SetEnabledAsync(id, true, review.Approval);
            Assert.Equal("status", Assert.Single(manager.Commands).CommandId);
        }

        await StageAsync("1.1.0", "DescribeDependencies", [PluginCapability.Notifications]);
        install.ApplyPending();
        Assert.True(Assert.Single(install.Results).Success);
        Assert.Equal("1.1.0", preferences.Load().PluginApprovals[id].Version);
        using (var modules = new ModuleRuntime())
        using (var manager = fixture.Manager())
        {
            manager.DiscoverManaged(bundled, install.UserPlugins);
            await manager.StartAuthorizedAsync(preferences.Load(), modules);
            Assert.Equal("status", Assert.Single(manager.Commands).CommandId);
        }

        await StageAsync("1.2.0", "DescribeDependencies", [PluginCapability.Notifications, PluginCapability.CanvasWrite]);
        install.ApplyPending();
        Assert.True(Assert.Single(install.Results).Success);
        var expanded = preferences.Load();
        Assert.Equal("1.1.0", expanded.PluginApprovals[id].Version);
        using (var modules = new ModuleRuntime())
        using (var manager = fixture.Manager())
        {
            manager.DiscoverManaged(bundled, install.UserPlugins);
            await manager.StartAuthorizedAsync(expanded, modules);
            Assert.True(manager.RequiresApproval(id));
            Assert.Empty(manager.Commands);
            var review = await manager.ReviewApprovalAsync(id);
            Assert.Contains(PluginCapability.CanvasWrite, review.Approval.Capabilities);
            expanded.PluginApprovals[id] = review.Approval;
            preferences.Save(expanded);
            await manager.SetEnabledAsync(id, true, review.Approval);
            Assert.Single(manager.Commands);
        }

        await StageAsync("1.3.0", "DescribeDependencies", [PluginCapability.Notifications, PluginCapability.CanvasWrite]);
        string staging = Path.Combine(profile, "ExtensionUpdates", "staged", Assert.Single(install.Pending).Stage, "plugin.json");
        File.AppendAllText(staging, " ");
        install.ApplyPending();
        Assert.False(Assert.Single(install.Results).Success);
        var afterFailure = preferences.Load();
        Assert.Equal("1.2.0", afterFailure.PluginApprovals[id].Version);
        using (var modules = new ModuleRuntime())
        using (var manager = fixture.Manager())
        {
            manager.DiscoverManaged(bundled, install.UserPlugins);
            await manager.StartAuthorizedAsync(afterFailure, modules);
            Assert.Single(manager.Commands);
        }

        string previousPackage = Path.Combine(install.UserPlugins, id);
        string moved = Path.Combine(fixture.Root, "moved", id);
        Directory.CreateDirectory(Path.GetDirectoryName(moved)!);
        Directory.Move(previousPackage, moved);
        using (var modules = new ModuleRuntime())
        using (var manager = fixture.Manager())
        {
            manager.Discover(Path.GetDirectoryName(moved)!);
            await manager.StartAuthorizedAsync(afterFailure, modules);
            Assert.True(manager.RequiresApproval(id));
            Assert.Empty(manager.Commands);
        }

        Directory.Move(moved, previousPackage);
        string backup = Path.Combine(profile, "ExtensionUpdates", "backup", id);
        Directory.Move(previousPackage, moved);
        Directory.Move(backup, previousPackage);
        using (var modules = new ModuleRuntime())
        using (var manager = fixture.Manager())
        {
            manager.DiscoverManaged(bundled, install.UserPlugins);
            await manager.StartAuthorizedAsync(afterFailure, modules);
            Assert.Equal("1.1.0", Assert.Single(manager.Status).Version);
            Assert.True(manager.RequiresApproval(id));
            Assert.Empty(manager.Commands);
        }
        Directory.Move(previousPackage, backup);
        Directory.Move(moved, previousPackage);

        afterFailure.EnabledPlugins.Remove(id);
        preferences.Save(afterFailure);
        using (var modules = new ModuleRuntime())
        using (var manager = fixture.Manager())
        {
            manager.DiscoverManaged(bundled, install.UserPlugins);
            await manager.StartAuthorizedAsync(preferences.Load(), modules);
            Assert.Equal(ExtensionState.Disabled, Assert.Single(manager.Status).State);
            Assert.Empty(manager.Commands);
        }

        async Task StageAsync(string version, string type, PluginCapability[] permissions)
        {
            fixture.Add(id, type);
            string directory = Path.Combine(fixture.Packages, id);
            var manifest = ExtensionPackages.Read(Path.Combine(directory, "plugin.json")) with
            {
                Version = version,
                Capabilities = permissions,
            };
            File.WriteAllText(Path.Combine(directory, "plugin.json"), JsonSerializer.Serialize(manifest));
            string archive = Path.Combine(fixture.Root, version + ".zip");
            ZipFile.CreateFromDirectory(fixture.Packages, archive);
            await install.StageAsync(archive, new(id, id, "", version, RepositoryExtensionKind.Plugin, default, "local-test", null),
                CancellationToken.None);
        }
    }
}
