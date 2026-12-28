using System.Net;
using System.Net.NetworkInformation;
using System.Text;
using InkCanvas.Modules.EasyTier;
using Xunit;

namespace InkCanvas.Core.Tests;

public sealed class EasyTierPeerTests
{
    private static readonly IPAddress Local = IPAddress.Parse("10.164.211.1");
    private static readonly IPAddress Remote = IPAddress.Parse("10.164.211.2");
    private static readonly EasyTierPeers.Adapter Adapter = new("approved-interface", "EasyTier Lab", 7, Local);

    [Fact]
    public void SelectsAdvertisedPrivatePeersOnlyOnTheExactVirtualAdapter()
    {
        const string listing = """
            [{"instance_name":"Physics room","result":[
              {"cidr":"10.164.211.1/24","ipv4":"10.164.211.1","hostname":"board","cost":"Local"},
              {"cidr":"10.164.211.2/24","ipv4":"10.164.211.2","hostname":"tablet\u202e","cost":"p2p"},
              {"ipv4":"10.164.211.3","hostname":"relay tablet","cost":"relay"},
              {"ipv4":"10.164.211.4","hostname":"other interface","cost":"p2p"},
              {"ipv4":"203.0.113.23","hostname":"public","cost":"p2p"},
              {"ipv4":"127.0.0.1","hostname":"local","cost":"p2p"}
            ]}]
            """;
        var peers = EasyTierPeers.Parse(Encoding.UTF8.GetBytes(listing), new[] { Adapter },
            address => address.Equals(IPAddress.Parse("10.164.211.4")) ? 99 : Adapter.Index);
        Assert.Collection(peers,
            peer =>
            {
                Assert.Equal(new EasyTierPeer(Adapter.Id, "Physics room", Local, Remote, "tablet", false), peer);
            },
            peer =>
            {
                Assert.True(peer.Relayed);
                Assert.Equal("10.164.211.3", peer.Remote.ToString());
            });
    }

    [Theory]
    [InlineData("relay(2)", true)]
    [InlineData("relay(12)", true)]
    [InlineData("relay(0)", false)]
    [InlineData("relay(1)", false)]
    [InlineData("relay(02)", false)]
    [InlineData("relay(256)", false)]
    [InlineData("relay(extra)", false)]
    [InlineData("unknown", false)]
    [InlineData("p2p ", false)]
    [InlineData("offline", false)]
    [InlineData("", false)]
    public void SkipsUnrecognizedOrMalformedConnectionTypes(string cost, bool present)
    {
        string listing = $$"""
            [{"ipv4":"10.164.211.1","cost":"Local"},{"ipv4":"10.164.211.2","cost":"{{cost}}"}]
            """;
        var peers = EasyTierPeers.Parse(Encoding.UTF8.GetBytes(listing), [Adapter], _ => 7);
        if (present) Assert.True(Assert.Single(peers).Relayed);
        else Assert.Empty(peers);
    }

    [Fact]
    public void RejectsAmbiguousPeersAndDisappearingRoutes()
    {
        const string duplicate = """
            [{"ipv4":"10.164.211.1","cost":"Local"},
             {"ipv4":"10.164.211.2","hostname":"tablet","cost":"p2p"},
             {"ipv4":"10.164.211.2","hostname":"another tablet","cost":"p2p"}]
            """;
        Assert.Empty(EasyTierPeers.Parse(Encoding.UTF8.GetBytes(duplicate), new[] { Adapter }, _ => Adapter.Index));

        var peer = new EasyTierPeer(Adapter.Id, Adapter.Name, Local, Remote, "tablet", false);
        Assert.True(EasyTierPeers.Matches(peer, new[] { Adapter }, Adapter.Index));
        Assert.False(EasyTierPeers.Matches(peer, new[] { Adapter }, -1));
        Assert.False(EasyTierPeers.Matches(peer, new[] { Adapter with { Id = "different" } }, Adapter.Index));
        Assert.False(EasyTierPeers.Matches(peer, new[] { Adapter, Adapter with { Id = "duplicate", Index = 19 } }, Adapter.Index));
        Assert.False(EasyTierPeers.Matches(peer, new[] { Adapter, Adapter with { Id = "peer-is-local", Index = 19, Local = Remote } }, Adapter.Index));
    }

    [Theory]
    [InlineData("Ethernet", "Intel Ethernet", NetworkInterfaceType.Ethernet, false)]
    [InlineData("EasyTier", "Loopback", NetworkInterfaceType.Loopback, false)]
    [InlineData("Other VPN", "Wintun Userspace Tunnel", NetworkInterfaceType.Tunnel, false)]
    [InlineData("et_physics", "Wintun Userspace Tunnel", NetworkInterfaceType.Ethernet, true)]
    [InlineData("Physics room", "EasyTier Virtual Adapter", NetworkInterfaceType.Tunnel, true)]
    public void RecognizesEasyTierInterfacesWithoutClaimingOtherTunnels(string name, string description, NetworkInterfaceType type, bool expected) =>
        Assert.Equal(expected, EasyTierPeers.IsVirtualAdapter(name, description, type));

    [Fact]
    public void LocalCliCommandHasOneReadOnlyOperationAndNoInheritedSearchPath()
    {
        string directory = Path.GetFullPath("easy-tier-test-fixture");
        var command = EasyTierPeers.StartInfo(directory, 15888);
        Assert.Equal(Path.Combine(directory, "easytier-cli.exe"), command.FileName);
        Assert.Equal(new[] { "--rpc-portal", "127.0.0.1:15888", "--output", "json", "peer" }, command.ArgumentList);
        Assert.Equal(Environment.SystemDirectory, command.Environment["PATH"]);
        Assert.True(command.CreateNoWindow);
        Assert.False(command.UseShellExecute);
        Assert.Throws<InvalidOperationException>(() => EasyTierPeers.StartInfo(directory, 80));
        Assert.Throws<InvalidOperationException>(() => EasyTierPeers.StartInfo(directory, 65536));
    }

    [Fact]
    public async Task RejectsAnUnverifiedExecutableBeforeOpeningAnyConnection()
    {
        var fake = Directory.CreateTempSubdirectory("InkCanvas-EasyTier-Test-");
        string path = Path.Combine(fake.FullName, "easytier-cli.exe");
        try
        {
            await File.WriteAllTextAsync(path, "Synthetic unverified test payload.");
            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => EasyTierPeers.ReadAsync(fake.FullName, 15888, CancellationToken.None));
            Assert.Equal("app.easyTier.untrustedCli", failure.Message);
        }
        finally { File.Delete(path); fake.Delete(); }
    }

    [Fact]
    public async Task PeerListingEnforcesTheOutputLimit()
    {
        using var withinLimit = new MemoryStream(new byte[EasyTierPeers.MaxOutput]);
        using var overLimit = new MemoryStream(new byte[EasyTierPeers.MaxOutput + 1]);
        Assert.Equal(EasyTierPeers.MaxOutput, (await EasyTierPeers.CollectAsync(withinLimit, CancellationToken.None)).Length);
        await Assert.ThrowsAsync<InvalidDataException>(() => EasyTierPeers.CollectAsync(overLimit, CancellationToken.None));
    }
}
