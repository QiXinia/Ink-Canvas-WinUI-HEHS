using System.Buffers.Text;
using System.Buffers.Binary;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using InkCanvas.Core.Presentation;
using InkCanvas.Extensibility;
using InkCanvas.Extensions;
using InkCanvas.Host.Contracts;
using InkCanvas.Modules.EasyTier;
using InkCanvas.Modules.InkCast;
using Xunit;

namespace InkCanvas.Core.Tests;

public sealed class InkCastSessionTests
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(10);

    [Fact]
    public void HostDoesNotExposeWildcardPublicOrUnexpectedLoopbackAddresses()
    {
        Assert.False(InkCastSession.IsPrivate(IPAddress.Any));
        Assert.False(InkCastSession.IsPrivate(IPAddress.IPv6Any));
        Assert.False(InkCastSession.IsPrivate(IPAddress.Parse("192.0.2.8")));
        Assert.False(InkCastSession.IsPrivate(IPAddress.Parse("172.32.0.8")));
        Assert.True(InkCastSession.IsPrivate(IPAddress.Parse("172.16.5.10")));
        Assert.False(InkCastSession.AllowedPeer(IPAddress.Loopback, IPAddress.Parse("127.0.0.2")));
        Assert.False(InkCastSession.AllowedPeer(IPAddress.Parse("192.168.0.20"), IPAddress.Parse("203.0.113.4")));
        Assert.False(InkCastSession.AllowedPeer(IPAddress.Parse("10.0.0.21"), IPAddress.Parse("10.0.0.21")));
        Assert.True(InkCastSession.AllowedPeer(IPAddress.Loopback, IPAddress.Loopback));
    }

    [Fact]
    public async Task UnusedSessionExpiresAndReleasesItsListener()
    {
        using var session = new InkCastSession(IPAddress.Loopback, lifetime: TimeSpan.FromMilliseconds(180));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            session.ExchangeAsync((_, _) => throw new InvalidOperationException()).WaitAsync(Bound));
        Assert.Null(session.Ticket);
        await AssertClosed(session.Endpoint);
    }

    [Fact]
    public void LanInterfaceExclusionsKeepOnlyTheExplicitLocalTestAddress()
    {
        Assert.Equal(new[] { IPAddress.Loopback }, InkCastSession.LocalAddresses(_ => true));
    }

    [Fact]
    public async Task BoundRouteCannotUseASeparateLocalAddressOrIgnoreItsLifetime()
    {
        using var routeLifetime = new CancellationTokenSource();
        var route = new InkCastBoundRoute(IPAddress.Loopback, IPAddress.Loopback, () => true, routeLifetime.Token);
        Assert.Throws<InvalidOperationException>(() => new InkCastSession(IPAddress.Any, route: route));
        using var session = new InkCastSession(IPAddress.Loopback, route: route);
        var waiting = session.ExchangeAsync((_, _) => throw new InvalidOperationException());
        routeLifetime.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting.WaitAsync(Bound));
        Assert.Null(session.Ticket);
        await AssertClosed(session.Endpoint);
    }

    [Fact]
    public async Task LosingAnApprovedRouteClosesItsActiveTransport()
    {
        int current = 1;
        var route = new InkCastBoundRoute(IPAddress.Loopback, IPAddress.Loopback, () => Volatile.Read(ref current) != 0,
            CancellationToken.None);
        using var session = new InkCastSession(IPAddress.Loopback, liveMode: InkCastLiveMode.Lab, route: route,
            present: (_, _) => throw new InvalidOperationException());
        using var stop = new CancellationTokenSource(Bound);
        var wait = session.ExchangeAsync((_, _) => Task.FromResult(true), stop.Token);
        var ticket = session.Ticket;
        using var stream = await Connect(session.Endpoint, ticket, stop.Token);
        await stream.WriteAsync(Greeting(ticket, "lab"), stop.Token);
        Assert.Contains("\"Type\":\"check\"", await Line(stream, stop.Token));
        Assert.Contains("\"Type\":\"ready\"", await Line(stream, stop.Token));
        Volatile.Write(ref current, 0);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait.WaitAsync(Bound));
        await NoData(stream, stop.Token);
        await AssertClosed(session.Endpoint);
    }

    [Fact]
    public async Task DisablingEasyTierRevokesLivePairingAndKeepsLanAvailable()
    {
        const string inkCast = "inkcanvas.inkcast";
        const string easyTier = "inkcanvas.easytier";
        using var modules = new ModuleRuntime();
        var registry = new InkCastTransportRegistry();
        modules.Register(new()
        {
            Id = inkCast, Name = "InkCast", Version = "1.1.0",
            EntryAssembly = "fixture.dll", EntryType = nameof(TestInkCastModule), Provides = ["inkcast.transport.v1"],
        }, () => new TestInkCastModule(registry));
        modules.Register(new()
        {
            Id = easyTier, Name = "EasyTier", Version = "1.0.0",
            EntryAssembly = "fixture.dll", EntryType = nameof(EasyTierModule), Dependencies = [inkCast],
            Requirements = [new() { Id = inkCast, MinimumVersion = "1.1.0", Capability = "inkcast.transport.v1" }],
        }, () => new EasyTierModule());
        var disabled = new HashSet<string>();
        modules.Start(disabled);
        var registration = Assert.Single(registry.Providers);
        var lease = registration.Lifetime;
        var route = new InkCastBoundRoute(IPAddress.Loopback, IPAddress.Loopback, () => true, lease);
        using var stop = new CancellationTokenSource(Bound);
        int frames = 0;
        using var station = new InkCastSession(IPAddress.Loopback, route: route, live: true, present: (_, _) =>
        {
            Interlocked.Increment(ref frames);
            return Task.CompletedTask;
        });
        var exchange = station.ExchangeAsync((_, _) => Task.FromResult(true), stop.Token);
        string ticket = station.Ticket;
        using var client = await Connect(station.Endpoint, ticket, stop.Token);
        await client.WriteAsync(Greeting(ticket, "live"), stop.Token);
        Assert.Contains("\"Type\":\"check\"", await Line(client, stop.Token));
        Assert.Contains("\"Type\":\"ready\"", await Line(client, stop.Token));
        var packet = PresentationPacket(InkCastContent.LiveJpeg, "", [255, 216, 255, 17]);
        await client.WriteAsync(packet, stop.Token);
        Assert.Contains("\"Type\":\"received\"", await Line(client, stop.Token));

        disabled.Add(easyTier);
        modules.ApplyEnabledPreference(easyTier, disabled);
        Assert.True(lease.IsCancellationRequested);
        Assert.Empty(registry.Providers);
        Assert.Equal(ExtensionState.Running, modules.Status.Single(item => item.Id == inkCast).State);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => exchange.WaitAsync(Bound));
        await NoData(client, stop.Token);
        Assert.Equal(1, Volatile.Read(ref frames));
        await AssertClosed(station.Endpoint);

        using var lan = new InkCastSession(IPAddress.Loopback);
        var lanExchange = lan.ExchangeAsync((_, _) => Task.FromResult(false), stop.Token);
        string lanTicket = lan.Ticket;
        using var lanClient = await Connect(lan.Endpoint, lanTicket, stop.Token);
        await lanClient.WriteAsync(Greeting(lanTicket, "push"), stop.Token);
        Assert.Contains("\"Type\":\"check\"", await Line(lanClient, stop.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => lanExchange.WaitAsync(Bound));

        disabled.Remove(easyTier);
        modules.ApplyEnabledPreference(easyTier, disabled);
        var renewed = Assert.Single(registry.Providers);
        Assert.NotSame(registration, renewed);
        Assert.False(renewed.Lifetime.IsCancellationRequested);
        Assert.True(lease.IsCancellationRequested);
    }

    private sealed class TestInkCastModule(InkCastTransportRegistry registry) : IApplicationModule
    {
        public void Start(IModuleContext context) => context.Export<IInkCastTransportRegistry>(registry);
        public void Stop() { }
    }

    [Theory]
    [InlineData(null, true, DependencyState.Missing)]
    [InlineData("1.0.0", true, DependencyState.IncompatibleVersion)]
    [InlineData("1.0.1", true, DependencyState.Ready)]
    [InlineData("1.9.0", true, DependencyState.Ready)]
    [InlineData("2.0.0", true, DependencyState.IncompatibleVersion)]
    [InlineData("1.0.1", false, DependencyState.CapabilityMissing)]
    public void CloudPresentationAccessFollowsTheOptionalInkCastRequirement(string version, bool declaresCapability,
        DependencyState dependencyState)
    {
        const string inkCastId = "inkcanvas.inkcast";
        const string cloudId = "inkcanvas.cloud-sync";
        const string cloudCapability = "presentation.cloud.v1";
        using var modules = new ModuleRuntime();
        var inkCast = new InkCastDependencyFixture();
        modules.Register(new()
        {
            Id = inkCastId, Name = "InkCast", Version = "1.1.0", EntryAssembly = "fixture.dll", EntryType = nameof(InkCastDependencyFixture),
            Requirements = [new()
            {
                Id = cloudId, Capability = cloudCapability, Optional = true,
                MinimumVersion = "1.0.1", MaximumVersionExclusive = "2.0.0",
            }],
        }, () => inkCast);
        if (version is not null)
            modules.Register(new()
            {
                Id = cloudId, Name = "Cloud Sync", Version = version, EntryAssembly = "fixture.dll",
                EntryType = nameof(CloudPresentationFixture), Provides = declaresCapability ? [cloudCapability] : [],
            }, () => new CloudPresentationFixture());
        var disabled = new HashSet<string>();
        modules.Start(disabled);

        Assert.Equal(ExtensionState.Running, modules.Status.Single(item => item.Id == inkCastId).State);
        Assert.Null(inkCast.CloudAtStartup);
        Assert.Equal(dependencyState, Assert.Single(modules.Dependencies(inkCastId)).State);
        var cloud = InkCastModule.ResolveCloudPresentations(inkCast.Context);
        if (dependencyState != DependencyState.Ready)
        {
            Assert.Null(cloud);
            return;
        }

        Assert.NotNull(cloud);
        Assert.Same(modules.GetExport<ICloudPresentationService>(), cloud);
        disabled.Add(cloudId);
        modules.ApplyEnabledPreference(cloudId, disabled);
        Assert.Equal(DependencyState.Disabled, Assert.Single(modules.Dependencies(inkCastId)).State);
        Assert.Equal(ExtensionState.Running, modules.Status.Single(item => item.Id == inkCastId).State);
        Assert.Null(InkCastModule.ResolveCloudPresentations(inkCast.Context));

        disabled.Clear();
        modules.ApplyEnabledPreference(cloudId, disabled);
        var replacement = InkCastModule.ResolveCloudPresentations(inkCast.Context);
        Assert.NotNull(replacement);
        Assert.NotSame(cloud, replacement);
    }

    private sealed class InkCastDependencyFixture : IApplicationModule
    {
        public IModuleContext Context { get; private set; }
        public ICloudPresentationService CloudAtStartup { get; private set; }

        public void Start(IModuleContext context)
        {
            Context = context;
            CloudAtStartup = InkCastModule.ResolveCloudPresentations(context);
        }

        public void Stop() { }
    }

    private sealed class CloudPresentationFixture : IApplicationModule, ICloudPresentationService
    {
        public void Start(IModuleContext context) => context.Export<ICloudPresentationService>(this);
        public void Stop() { }
        public ICloudPresentationConnection OpenPresentationConnection() => null;
    }

    [Fact]
    public async Task CertificateMustBeFromThisSession()
    {
        using var session = new InkCastSession(IPAddress.Loopback);
        using var other = new InkCastSession(IPAddress.Loopback);
        using var stop = new CancellationTokenSource(Bound);
        var wait = session.ExchangeAsync((_, _) => throw new InvalidOperationException(), stop.Token);
        await Assert.ThrowsAnyAsync<AuthenticationException>(() => Connect(session.Endpoint, other.Ticket, stop.Token));
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait.WaitAsync(Bound));
        await AssertClosed(session.Endpoint);
    }

    [Fact]
    public async Task WrongTokenOrDirectionCannotTriggerApprovalOrReceiveInk()
    {
        using var session = new InkCastSession(IPAddress.Loopback, Sample());
        using var stop = new CancellationTokenSource(Bound);
        int approvals = 0;
        var wait = session.ExchangeAsync((_, _) => { approvals++; return Task.FromResult(false); }, stop.Token);
        var ticket = session.Ticket;
        for (int attempt = 0; attempt < 5; attempt++)
        {
            using var stream = await Connect(session.Endpoint, ticket, stop.Token);
            var hello = attempt % 2 == 0 ? Greeting(ticket, "push") : Greeting(ticket, "pull", new string('!', 32));
            await stream.WriteAsync(hello, stop.Token);
            await NoData(stream, stop.Token);
        }
        await Assert.ThrowsAsync<AuthenticationException>(() => wait.WaitAsync(Bound));
        Assert.Equal(0, approvals);
        Assert.Null(session.Ticket);
        await AssertClosed(session.Endpoint);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DenyOrCancelAfterPairingRevokesTicketBeforeAnyPayload(bool cancel)
    {
        using var session = new InkCastSession(IPAddress.Loopback, Sample());
        using var stop = new CancellationTokenSource(Bound);
        var approval = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var wait = session.ExchangeAsync((_, _) => approval.Task, stop.Token);
        var ticket = session.Ticket;
        using var stream = await Connect(session.Endpoint, ticket, stop.Token);
        await stream.WriteAsync(Greeting(ticket, "pull"), stop.Token);
        var answer = await Line(stream, stop.Token);
        Assert.Contains("\"Type\":\"check\"", answer);
        Assert.Null(session.Ticket);
        await AssertClosed(session.Endpoint);
        if (cancel) stop.Cancel();
        else approval.SetResult(false);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait.WaitAsync(Bound));
        using var readBound = new CancellationTokenSource(Bound);
        await NoData(stream, readBound.Token);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            session.ExchangeAsync((_, _) => Task.FromResult(true)));
    }

    [Theory]
    [InlineData("{\"Version\":1,\"Action\":\"clear\",\"Strokes\":[]}\n")]
    [InlineData("{\"Version\":1,\"Action\":\"ink.insert\",\"Strokes\":[]}\n")]
    public async Task UnacceptedPayloadNeverReceivesDeliveryReceipt(string bad)
    {
        using var session = new InkCastSession(IPAddress.Loopback);
        using var stop = new CancellationTokenSource(Bound);
        var wait = session.ExchangeAsync((_, _) => Task.FromResult(true), stop.Token);
        var ticket = session.Ticket;
        using var stream = await Connect(session.Endpoint, ticket, stop.Token);
        await stream.WriteAsync(Greeting(ticket, "push"), stop.Token);
        Assert.Contains("\"Type\":\"check\"", await Line(stream, stop.Token));
        Assert.Contains("\"Type\":\"ready\"", await Line(stream, stop.Token));
        await stream.WriteAsync(Encoding.ASCII.GetBytes(bad), stop.Token);
        await Assert.ThrowsAsync<InvalidDataException>(() => wait.WaitAsync(Bound));
        await NoData(stream, stop.Token);
    }

    private static byte[] Query(int step) =>
        Encoding.ASCII.GetBytes($"{{\"Version\":2,\"Type\":\"page\",\"Step\":{step}}}\n");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PresentationRequiresApprovalAndAcknowledgesEachCompleteItem(bool live)
    {
        var received = new List<InkCastPresentation>();
        using var stop = new CancellationTokenSource(Bound);
        using var session = new InkCastSession(IPAddress.Loopback, present: (item, token) =>
        {
            token.ThrowIfCancellationRequested();
            received.Add(item);
            return Task.CompletedTask;
        }, live: live);
        var decision = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var serve = session.ExchangeAsync((_, _) => decision.Task, stop.Token);
        var ticket = session.Ticket;
        using (var stream = await Connect(session.Endpoint, ticket, stop.Token))
        {
            await stream.WriteAsync(Greeting(ticket, live ? "live" : "media"), stop.Token);
            Assert.Contains("\"Type\":\"check\"", await Line(stream, stop.Token));
            Assert.Empty(received);
            decision.SetResult(true);
            Assert.Contains("\"Type\":\"ready\"", await Line(stream, stop.Token));
            var kind = live ? InkCastContent.LiveJpeg : InkCastContent.Pdf;
            var name = live ? "" : "讲义.pdf";
            byte[] content = live ? [255, 216, 255, 17] : "%PDF-1.7"u8.ToArray();
            var packet = PresentationPacket(kind, name, content);
            for (int index = 0; index < (live ? 2 : 1); index++)
            {
                await stream.WriteAsync(packet.AsMemory(0, 3), stop.Token);
                await stream.WriteAsync(packet.AsMemory(3), stop.Token);
                Assert.Contains("\"Type\":\"received\"", await Line(stream, stop.Token));
            }
            Assert.Equal(live ? 2 : 1, received.Count);
            Assert.All(received, item =>
            {
                Assert.Equal(kind, item.Kind);
                Assert.Equal(name, item.Name);
                Assert.Equal(content, item.Bytes);
            });
        }
        await serve.WaitAsync(Bound);
    }

    [Theory]
    [InlineData(3, "../lesson.pdf", false, false)]
    [InlineData(3, "lesson.pdf", true, false)]
    [InlineData(1, "photo.jpg", false, false)]
    [InlineData(4, "", true, true)]
    public async Task InvalidPresentationHeadersAndMismatchedFileTypesAreRejected(int kind, string name, bool live, bool tooLarge)
    {
        byte[] wire = PresentationPacket((InkCastContent)kind, name, "%PDF-1.7"u8.ToArray());
        if (tooLarge) BinaryPrimitives.WriteInt32BigEndian(wire.AsSpan(1), InkCastPresentation.MaxFrameBytes + 1);
        using var packet = new MemoryStream(wire);
        await Assert.ThrowsAsync<InvalidDataException>(() => InkCastPresentation.ReadAsync(packet, live, CancellationToken.None));
    }

    [Fact]
    public async Task LabRequiresApprovalAndRejectsDuplicateFramesBeforeAcknowledgment()
    {
        using var stop = new CancellationTokenSource(Bound);
        var sequences = new List<int>();
        using var session = new InkCastSession(IPAddress.Loopback, liveMode: InkCastLiveMode.Lab, present: (item, _) =>
        {
            sequences.Add(item.Experiment.Seq);
            return Task.CompletedTask;
        });
        var approval = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var serve = session.ExchangeAsync((_, _) => approval.Task, stop.Token);
        var ticket = session.Ticket;
        Assert.Equal("lab", ticket.Split('|')[1]);
        using var stream = await Connect(session.Endpoint, ticket, stop.Token);
        await stream.WriteAsync(Greeting(ticket, "lab"), stop.Token);
        Assert.Contains("\"Type\":\"check\"", await Line(stream, stop.Token));
        Assert.Empty(sequences);
        approval.SetResult(true);
        Assert.Contains("\"Type\":\"ready\"", await Line(stream, stop.Token));

        var frame = new ExperimentFrame(1, 1, "Motion", true, "Time", "s", [0, .25], [new("X", "m/s²", [2, 4])]);
        foreach (int sequence in new[] { 1, 4 })
        {
            await stream.WriteAsync(PresentationPacket(InkCastContent.Experiment, "", (frame with { Seq = sequence }).Encode()), stop.Token);
            Assert.Equal("{\"Version\":2,\"Type\":\"received\"}", await Line(stream, stop.Token));
        }
        await stream.WriteAsync(PresentationPacket(InkCastContent.Experiment, "", (frame with { Seq = 4 }).Encode()), stop.Token);
        await Assert.ThrowsAsync<InvalidDataException>(() => serve.WaitAsync(Bound));
        await NoData(stream, stop.Token);
        Assert.Equal(new[] { 1, 4 }, sequences);
    }

    [Fact]
    public async Task WindowsProjectionWaitsForApprovalAndEachReceipt()
    {
        byte[] jpeg = [0xff, 0xd8, 0xff, 0xc0, 0, 8, 8, 0, 16, 0, 32, 0, 0xff, 0xd9];
        int captures = 0;
        using var stop = new CancellationTokenSource(Bound);
        using var session = new InkCastSession(IPAddress.Loopback, liveMode: InkCastLiveMode.Project,
            project: _ => Task.FromResult(Interlocked.Increment(ref captures) <= 2 ? jpeg : null));
        var approval = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var serve = session.ExchangeAsync((_, _) => approval.Task, stop.Token);
        var ticket = session.Ticket;
        Assert.Equal("project", ticket.Split('|')[1]);
        using var stream = await Connect(session.Endpoint, ticket, stop.Token);
        await stream.WriteAsync(Greeting(ticket, "project"), stop.Token);
        Assert.Contains("\"Type\":\"check\"", await Line(stream, stop.Token));
        Assert.Equal(0, Volatile.Read(ref captures));
        approval.SetResult(true);
        Assert.Contains("\"Type\":\"ready\"", await Line(stream, stop.Token));

        for (int expectedCount = 1; expectedCount <= 2; expectedCount++)
        {
            var frame = await InkCastPresentation.ReadLiveAsync(stream, InkCastLiveMode.Project, stop.Token);
            Assert.Equal(InkCastContent.ScreenJpeg, frame.Kind);
            Assert.Equal(jpeg, frame.Bytes);
            Assert.Equal(expectedCount, Volatile.Read(ref captures));
            await stream.WriteAsync("{\"Version\":2,\"Type\":\"received\"}\n"u8.ToArray(), stop.Token);
        }
        await serve.WaitAsync(Bound);
        await NoData(stream, stop.Token);
    }

    [Theory]
    [InlineData((int)InkCastContent.LiveJpeg, "", false)]
    [InlineData((int)InkCastContent.ScreenJpeg, "photo.jpg", false)]
    [InlineData((int)InkCastContent.ScreenJpeg, "", true)]
    public async Task ScreenReceiveRejectsOutOfModeAndTruncatedFrames(int kind, string name, bool truncate)
    {
        byte[] jpeg = [0xff, 0xd8, 0xff, 0xc0, 0, 8, 8, 0, 16, 0, 32, 0, 0xff, 0xd9];
        byte[] wire = PresentationPacket((InkCastContent)kind, name, jpeg);
        using var packet = new MemoryStream(truncate ? wire[..^1] : wire);
        await Assert.ThrowsAsync<InvalidDataException>(() => InkCastPresentation.ReadLiveAsync(packet, InkCastLiveMode.Screen, CancellationToken.None));
    }

    private static byte[] PresentationPacket(InkCastContent kind, string name, byte[] content)
    {
        var label = Encoding.UTF8.GetBytes(name);
        byte[] packet = new byte[7 + label.Length + content.Length];
        packet[0] = (byte)kind;
        BinaryPrimitives.WriteInt32BigEndian(packet.AsSpan(1), content.Length);
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(5), (ushort)label.Length);
        label.CopyTo(packet, 7);
        content.CopyTo(packet, 7 + label.Length);
        return packet;
    }

    [Fact]
    public async Task PageControlRequiresApprovalThenAllowsStepsUntilTheBoardExpires()
    {
        var visited = new List<int>();
        int page = 2;
        using var session = new InkCastSession(IPAddress.Loopback, pages: (step, token) =>
        {
            token.ThrowIfCancellationRequested();
            visited.Add(step);
            bool busy = visited.Count == 3;
            if (!busy) page = Math.Clamp(page + step, 1, 3);
            return Task.FromResult(visited.Count > 4 ? null : new InkCastPageState(page, 3, busy));
        });
        using var stop = new CancellationTokenSource(Bound);
        var approval = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var wait = session.ExchangeAsync((_, _) => approval.Task, stop.Token);
        var ticket = session.Ticket;
        Assert.Equal("pages", ticket.Split('|')[1]);
        using var stream = await Connect(session.Endpoint, ticket, stop.Token);
        await stream.WriteAsync(Greeting(ticket, "pages"), stop.Token);
        Assert.Contains("\"Type\":\"check\"", await Line(stream, stop.Token));
        Assert.Null(session.Ticket);
        await AssertClosed(session.Endpoint);
        Assert.Empty(visited);
        approval.SetResult(true);
        Assert.Contains("\"Type\":\"ready\"", await Line(stream, stop.Token));
        foreach (var (step, expected) in new[]
        {
            (0, "\"Index\":2,\"Count\":3,\"Busy\":false"),
            (1, "\"Index\":3,\"Count\":3,\"Busy\":false"),
            (-1, "\"Index\":3,\"Count\":3,\"Busy\":true"),
            (-1, "\"Index\":2,\"Count\":3,\"Busy\":false")
        })
        {
            await stream.WriteAsync(Query(step), stop.Token);
            Assert.Equal("{\"Version\":2,\"Type\":\"pages\"," + expected + "}", await Line(stream, stop.Token));
        }
        await stream.WriteAsync(Query(0), stop.Token);
        Assert.Null(await wait.WaitAsync(Bound));
        await NoData(stream, stop.Token);
        Assert.Equal(new[] { 0, 1, -1, -1, 0 }, visited);
    }

    [Theory]
    [InlineData("{\"Version\":2,\"Type\":\"page\",\"Step\":1}\n")]
    [InlineData("{\"Version\":2,\"Type\":\"page\",\"Step\":0,\"Step\":1}\n")]
    [InlineData("{\"Version\":2,\"Type\":\"page\",\"Step\":0,\"Path\":\"ignored\"}\n")]
    [InlineData("{\"Version\":1,\"Action\":\"ink.insert\",\"Strokes\":[]}\n")]
    public async Task PageControlRejectsAnythingExceptAnInitialStatusQuery(string invalid)
    {
        using var session = new InkCastSession(IPAddress.Loopback, pages: (_, _) => throw new InvalidOperationException());
        using var stop = new CancellationTokenSource(Bound);
        var wait = session.ExchangeAsync((_, _) => Task.FromResult(true), stop.Token);
        var ticket = session.Ticket;
        using var stream = await Connect(session.Endpoint, ticket, stop.Token);
        await stream.WriteAsync(Greeting(ticket, "pages"), stop.Token);
        Assert.Contains("\"Type\":\"check\"", await Line(stream, stop.Token));
        Assert.Contains("\"Type\":\"ready\"", await Line(stream, stop.Token));
        await stream.WriteAsync(Encoding.ASCII.GetBytes(invalid), stop.Token);
        await Assert.ThrowsAsync<InvalidDataException>(() => wait.WaitAsync(Bound));
        await NoData(stream, stop.Token);
        await AssertClosed(session.Endpoint);
    }

    [Fact]
    public async Task StoppingAnActivePageSessionCancelsTheInFlightCallback()
    {
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var session = new InkCastSession(IPAddress.Loopback, pages: async (_, token) =>
        {
            started.SetResult(token);
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return new InkCastPageState(1, 1, false);
        });
        using var stop = new CancellationTokenSource(Bound);
        var wait = session.ExchangeAsync((_, _) => Task.FromResult(true), stop.Token);
        var ticket = session.Ticket;
        using var stream = await Connect(session.Endpoint, ticket, stop.Token);
        await stream.WriteAsync(Greeting(ticket, "pages"), stop.Token);
        Assert.Contains("\"Type\":\"check\"", await Line(stream, stop.Token));
        Assert.Contains("\"Type\":\"ready\"", await Line(stream, stop.Token));
        await stream.WriteAsync(Query(0), stop.Token);
        var callback = await started.Task.WaitAsync(Bound);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait.WaitAsync(Bound));
        Assert.True(callback.IsCancellationRequested);
        await AssertClosed(session.Endpoint);
    }

    [Fact]
    public void TransferAndPageControlCannotBeCombined()
    {
        Assert.Throws<ArgumentException>(() => new InkCastSession(IPAddress.Loopback, Sample(),
            pages: (_, _) => throw new InvalidOperationException()));
    }

    private static InkAction Sample() =>
        InkAction.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "InkCast", "lesson.inkaction.json")));

    private static byte[] Greeting(string ticket, string mode, string token = null) =>
        Encoding.ASCII.GetBytes("{\"Version\":2,\"Type\":\"pair\",\"Mode\":\"" + mode +
            "\",\"Token\":\"" + (token ?? ticket.Split('|')[5]) + "\"}\n");

    private static async Task<SslStream> Connect(IPEndPoint endpoint, string ticket, CancellationToken token)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            await socket.ConnectAsync(endpoint, token);
            var stream = new SslStream(new NetworkStream(socket, ownsSocket: true));
            using var anchor = X509CertificateLoader.LoadCertificate(Base64Url.DecodeFromChars(ticket.Split('|')[6]));
            try
            {
                await stream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = endpoint.Address.ToString(),
                    CertificateChainPolicy = new X509ChainPolicy
                    {
                        TrustMode = X509ChainTrustMode.CustomRootTrust,
                        CustomTrustStore = { anchor },
                        DisableCertificateDownloads = true,
                        RevocationMode = X509RevocationMode.Offline
                    }
                }, token);
                return stream;
            }
            catch { stream.Dispose(); throw; }
        }
        catch { socket.Dispose(); throw; }
    }

    private static async Task<string> Line(Stream stream, CancellationToken token)
    {
        byte[] buffer = new byte[128];
        for (int i = 0; i < buffer.Length; i++)
        {
            await stream.ReadExactlyAsync(buffer.AsMemory(i, 1), token);
            if (buffer[i] == '\n') return Encoding.ASCII.GetString(buffer, 0, i);
        }
        throw new InvalidDataException();
    }

    private static async Task NoData(Stream stream, CancellationToken token)
    {
        try { Assert.Equal(0, await stream.ReadAsync(new byte[32], token)); }
        catch (IOException) { /* An authenticated TLS close and an immediate socket reset both deliver no payload. */ }
    }

    private static async Task AssertClosed(IPEndPoint endpoint)
    {
        using var socket = new TcpClient();
        using var stop = new CancellationTokenSource(Bound);
        await Assert.ThrowsAnyAsync<SocketException>(() => socket.ConnectAsync(endpoint.Address, endpoint.Port, stop.Token).AsTask());
    }
}
