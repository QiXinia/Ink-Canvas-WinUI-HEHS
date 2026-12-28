using InkCanvas.Extensibility;
using InkCanvas.Extensions;
using Xunit;

namespace InkCanvas.Core.Tests;

public sealed partial class ExtensionRuntimeTests
{
    private static readonly ExtensionRequirement Transport = new()
    {
        Id = "inkcanvas.inkcast",
        MinimumVersion = "1.1.0",
        MaximumVersionExclusive = "2.0.0",
        Capability = "inkcast.transport.v1"
    };

    [Theory]
    [InlineData("1.0.99", true, DependencyState.IncompatibleVersion)]
    [InlineData("1.1.0", true, DependencyState.Ready)]
    [InlineData("1.1", true, DependencyState.Ready)]
    [InlineData("1.10.1", true, DependencyState.Ready)]
    [InlineData("2.0.0", true, DependencyState.IncompatibleVersion)]
    [InlineData("1.2.0", false, DependencyState.CapabilityMissing)]
    public void ModuleRequiresVersionAndNamedContractBeforeConstructing(string version, bool exports, DependencyState expected)
    {
        using var runtime = new ModuleRuntime();
        bool reached = false;
        runtime.Register(Manifest("inkcanvas.easytier", Transport.Id) with { Requirements = [Transport] },
            () => new Module(context =>
            {
                reached = true;
                Assert.True(Assert.Single(context.Dependencies).Available);
                Assert.NotNull(context.GetService<ICounter>());
            }));
        runtime.Register(Manifest(Transport.Id) with { Version = version, Provides = exports ? [Transport.Capability] : [] },
            () => new Module(context => context.Export<ICounter>(new Counter(() => { }))));
        runtime.Start(new HashSet<string>());
        Assert.Equal(expected, Assert.Single(runtime.Dependencies("inkcanvas.easytier")).State);
        Assert.Equal(expected == DependencyState.Ready, reached);
        Assert.Equal(reached ? ExtensionState.Running : ExtensionState.Blocked,
            runtime.Status.Single(m => m.Id == "inkcanvas.easytier").State);
    }

    [Fact]
    public void RejectsAmbiguousOrUnboundedDeclarations()
    {
        var normal = Manifest("inkcanvas.easytier", Transport.Id) with { Requirements = [Transport] };
        var cases = new ExtensionManifest[]
        {
            normal with { Dependencies = [normal.Id] },
            normal with { Dependencies = [Transport.Id, Transport.Id] },
            normal with { Dependencies = [] },
            normal with { Requirements = [Transport with { Optional = true }] },
            normal with { Requirements = [Transport, Transport] },
            normal with { Requirements = [Transport with { MinimumVersion = "01.1.0" }] },
            normal with { Requirements = [Transport with { MaximumVersionExclusive = "1.1.0" }] },
            normal with { Requirements = [Transport with { MinimumVersion = "1.x" }] },
            normal with { Requirements = [Transport with { Capability = "sample\n" }] },
            normal with { Provides = ["ink.write", "ink.write"] },
            normal with { Provides = null },
            normal with { Requirements = [null] },
            normal with { Dependencies = Enumerable.Range(1, 33).Select(i => "ink." + i).ToArray() }
        };
        foreach (var item in cases) Assert.Throws<InvalidDataException>(() => ExtensionPackages.Validate(item));
    }

    [Fact]
    public async Task DisabledProviderNeverAutoStartsAndConsumersRecoverInOrder()
    {
        using var fixture = new PluginsFixture();
        fixture.Add("test.a", "DescribeDependencies", dependencies: ["test.b"]);
        fixture.Add("test.b", "GoodPlugin", dependencies: ["test.c"]);
        fixture.Add("test.c", "GoodPlugin");
        using var manager = fixture.Manager();
        manager.Discover(fixture.Packages);
        await manager.StartEnabledAsync(new HashSet<string> { "test.a", "test.b" });
        Assert.Empty(manager.Commands);
        Assert.Equal(ExtensionState.Disabled, manager.Status.Single(s => s.Id == "test.c").State);
        Assert.Equal(DependencyState.Disabled, Assert.Single(manager.Dependencies("test.b")).State);
        Assert.False(Directory.Exists(Path.Combine(fixture.Data, "plugin-test.c")));

        await manager.SetEnabledAsync("test.c", true);
        Assert.Equal(3, manager.Commands.Count);
        var context = new PluginCommandContext(640, 410, "board");
        var message = (await manager.ExecuteAsync("test.a", "status", context)).Notification;
        Assert.Equal("test.b/1.0.0/Ready/|test.b/1.0.0/Ready/", message);
        await manager.SetEnabledAsync("test.c", false);
        Assert.Empty(manager.Commands);
        Assert.Equal(2, manager.Status.Count(s => s.State == ExtensionState.Blocked));
        await Assert.ThrowsAsync<InvalidOperationException>(() => manager.ExecuteAsync("test.a", "status", context));
        await manager.SetEnabledAsync("test.c", true);
        Assert.Equal(3, manager.Commands.Count);
    }

    [Fact]
    public async Task OptionalMetadataRefreshesWithoutInheritingServicesOrRestarting()
    {
        using var fixture = new PluginsFixture();
        fixture.Add("test.local", "DescribeDependencies",
            requirements: [new() { Id = "test.network", Optional = true, Capability = "ink.cloud.v1" }]);
        fixture.Add("test.network", "GoodPlugin", provides: ["ink.cloud.v1"]);
        using var manager = fixture.Manager();
        manager.Discover(fixture.Packages);
        await manager.StartEnabledAsync(new HashSet<string> { "test.local" });
        var context = new PluginCommandContext(640, 410, "board");
        Assert.Single(manager.Commands);
        await manager.SetEnabledAsync("test.network", true);
        Assert.Equal("test.network/1.0.0/Disabled/ink.cloud.v1|test.network/1.0.0/Ready/ink.cloud.v1",
            (await manager.ExecuteAsync("test.local", "status", context)).Notification);
        await manager.SetEnabledAsync("test.network", false);
        Assert.Equal("test.local", Assert.Single(manager.Commands).PluginId);
        Assert.EndsWith("/Disabled/ink.cloud.v1", (await manager.ExecuteAsync("test.local", "status", context)).Notification);
    }

    [Fact]
    public async Task WorkerCrashWithdrawsTransitiveCommandsButLeavesIndependentOnes()
    {
        using var fixture = new PluginsFixture();
        fixture.Add("test.worker", "CrashingPlugin");
        fixture.Add("test.mid", "GoodPlugin", dependencies: ["test.worker"]);
        fixture.Add("test.leaf", "GoodPlugin", dependencies: ["test.mid"]);
        fixture.Add("test.independent", "GoodPlugin");
        using var manager = fixture.Manager();
        manager.Discover(fixture.Packages);
        await manager.StartEnabledAsync(new HashSet<string>(manager.Status.Select(x => x.Id)));
        Assert.Equal(4, manager.Commands.Count);
        await Assert.ThrowsAnyAsync<Exception>(() => manager.ExecuteAsync("test.worker", "run", new(800, 600, "board")));
        Assert.Equal("test.independent", Assert.Single(manager.Commands).PluginId);
        Assert.Equal(2, manager.Status.Count(s => s.State == ExtensionState.Blocked));
    }

    [Fact]
    public async Task PluginCyclesAndMissingProvidersDoNotLaunchWorkers()
    {
        using var fixture = new PluginsFixture();
        fixture.Add("test.a", "GoodPlugin", dependencies: ["test.b"]);
        fixture.Add("test.b", "GoodPlugin", dependencies: ["test.a"]);
        fixture.Add("test.c", "GoodPlugin", dependencies: ["test.missing"]);
        using var manager = fixture.Manager();
        manager.Discover(fixture.Packages);
        await manager.StartEnabledAsync(new HashSet<string>(manager.Status.Select(x => x.Id)));
        Assert.All(manager.Status, s => Assert.Equal(ExtensionState.Blocked, s.State));
        Assert.Contains(manager.Status, s => s.Error.Contains("cycle", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(DependencyState.Cycle, Assert.Single(manager.Dependencies("test.a")).State);
        Assert.Equal(DependencyState.Cycle, Assert.Single(manager.Dependencies("test.b")).State);
        Assert.Equal(DependencyState.Missing, Assert.Single(manager.Dependencies("test.c")).State);
        Assert.Empty(manager.Commands);
        await manager.SetEnabledAsync("test.a", false);
        Assert.Equal(DependencyState.Disabled, Assert.Single(manager.Dependencies("test.b")).State);
        Assert.Equal(DependencyState.Unavailable, Assert.Single(manager.Dependencies("test.a")).State);
        Assert.Empty(manager.Commands);
    }

    [Fact]
    public void NativeModuleCyclesRemainVisibleInDependencyDiagnostics()
    {
        using var runtime = new ModuleRuntime();
        runtime.Register(Manifest("module.a", "module.b"), () => throw new InvalidOperationException());
        runtime.Register(Manifest("module.b", "module.a"), () => throw new InvalidOperationException());
        runtime.Start(new HashSet<string>());
        Assert.Equal(DependencyState.Cycle, Assert.Single(runtime.Dependencies("module.a")).State);
        Assert.Equal(DependencyState.Cycle, Assert.Single(runtime.Dependencies("module.b")).State);
    }

    [Theory]
    [InlineData("01.0")]
    [InlineData("1.0 ")]
    [InlineData("1.+0")]
    [InlineData("2.0-beta")]
    [InlineData("2147483648.0")]
    public void ProviderVersionsUseTheSameCanonicalNumericFormatOnEveryHost(string version)
    {
        var provider = Manifest(Transport.Id) with { Version = version };
        Assert.Throws<InvalidDataException>(() => ExtensionPackages.Validate(provider));
        Assert.Equal(DependencyState.IncompatibleVersion,
            ExtensionDependencies.Resolve(Transport, provider, ExtensionState.Running).State);
    }

    [Fact]
    public async Task ModuleFailureRevokesExternalConsumerAndDuplicateCannotReplaceIt()
    {
        using var modules = new ModuleRuntime();
        Action fail = null;
        modules.Register(Manifest(Transport.Id) with { Version = "1.1.0", Provides = [Transport.Capability] },
            () => new Module(scope => fail = scope.Protect(() => throw new IOException())));
        modules.Start(new HashSet<string>());
        using var fixture = new PluginsFixture();
        fixture.Add("test.consumer", "DescribeDependencies", dependencies: [Transport.Id], requirements: [Transport]);
        fixture.Add(Transport.Id, "GoodPlugin", provides: [Transport.Capability]);
        using var manager = fixture.Manager();
        manager.Discover(fixture.Packages);
        await manager.StartEnabledAsync(new HashSet<string> { "test.consumer", Transport.Id }, modules);
        Assert.Equal("test.consumer", Assert.Single(manager.Commands).PluginId);
        var reply = await manager.ExecuteAsync("test.consumer", "status", new(800, 600, "board"));
        Assert.Contains("inkcanvas.inkcast/1.1.0/Ready/inkcast.transport.v1", reply.Notification);
        fail();
        Assert.Empty(manager.Commands);
        Assert.All(manager.Status, item => Assert.Equal(ExtensionState.Blocked, item.State));
    }

    [Fact]
    public async Task NativeModuleRecoveryRestoresOnlyEnabledConsumersWithCurrentApproval()
    {
        const string consumer = "test.consumer";
        const string dependent = "test.dependent";
        const string disabled = "test.disabled";
        const string changed = "test.changed";
        const string pending = "test.pending";
        using var modules = new ModuleRuntime();
        modules.Register(Manifest(Transport.Id) with { Version = "1.1.0", Provides = [Transport.Capability] },
            () => new Module(_ => { }));
        var modulePreferences = new HashSet<string>(StringComparer.Ordinal);
        modules.Start(modulePreferences);
        using var fixture = new PluginsFixture();
        foreach (var id in new[] { consumer, disabled, changed, pending })
            fixture.Add(id, "DescribeDependencies", dependencies: [Transport.Id], requirements: [Transport]);
        fixture.Add(dependent, "DescribeDependencies", dependencies: [consumer]);
        using var manager = fixture.Manager();
        manager.Discover(fixture.Packages);
        var preferences = new ExtensionPreferences();
        preferences.EnabledPlugins.UnionWith(new[] { consumer, dependent, disabled, changed, pending });
        foreach (var id in new[] { consumer, dependent, disabled, changed })
            preferences.PluginApprovals.Add(id, (await manager.ReviewApprovalAsync(id)).Approval);
        await manager.StartAuthorizedAsync(preferences, modules);
        Assert.Equal(4, manager.Commands.Count);
        Assert.True(manager.RequiresApproval(pending));
        var originalAction = manager.Commands.Single(command => command.PluginId == consumer);
        var originalResult = await manager.ExecuteAuthorizedAsync(originalAction, new(800, 600, "board"));

        modulePreferences.Add(Transport.Id);
        modules.ApplyEnabledPreference(Transport.Id, modulePreferences);
        Assert.Empty(manager.Commands);
        Assert.False(originalResult.Authorization.TryApply(() => { }));
        await manager.SetEnabledAsync(disabled, false);
        File.WriteAllText(Path.Combine(fixture.Packages, changed, "notice.txt"), "Changed after approval");

        var resumed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Observe()
        {
            if (manager.Commands.Count == 2 && manager.RequiresApproval(changed))
                resumed.TrySetResult();
        }
        manager.Changed += Observe;
        try
        {
            modulePreferences.Remove(Transport.Id);
            modules.ApplyEnabledPreference(Transport.Id, modulePreferences);
            Assert.Equal(DependencyState.Ready, Assert.Single(manager.Dependencies(consumer)).State);
            var completed = await Task.WhenAny(resumed.Task, Task.Delay(TimeSpan.FromSeconds(10)));
            Assert.True(completed == resumed.Task, string.Join(Environment.NewLine, manager.Status.Select(status =>
                $"{status.Id}: {status.State} ({status.Error})")));
        }
        finally { manager.Changed -= Observe; }

        Assert.Equal(new[] { consumer, dependent }, manager.Commands.Select(command => command.PluginId).Order());
        Assert.Equal(ExtensionState.Disabled, manager.Status.Single(status => status.Id == disabled).State);
        Assert.True(manager.RequiresApproval(pending));
        Assert.False(originalResult.Authorization.TryApply(() => { }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => manager.ExecuteAuthorizedAsync(originalAction, new(800, 600, "board")));
    }
}
