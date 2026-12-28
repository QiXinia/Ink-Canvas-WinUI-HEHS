#!/usr/bin/env dotnet
#:include ../src/InkCanvas.Modules.EasyTier/EasyTierPeers.cs
#:include ../src/InkCanvas.Modules.EasyTier/EasyTierRoutes.cs
#:property PublishAot=false
#:property NuGetAudit=false
#:property Nullable=disable
// Run only against the three local-only fixtures owned by check-easytier-loopback.py.
using System.Net;
using System.Runtime.Versioning;
using InkCanvas.Modules.EasyTier;
[assembly: SupportedOSPlatform("windows")]

if (args.Length != 4) return 2;
using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(22));
string[] hosts = ["board", "tablet", "phone"];
for (int i = 0; i < 3; i++)
{
    if (!int.TryParse(args[i + 1], out int port)) return 2;
    var bytes = await EasyTierPeers.ReadAsync(args[0], port, deadline.Token);
    var local = IPAddress.Parse($"10.164.211.{i + 1}");
    var adapter = new EasyTierPeers.Adapter("fixture", "EasyTier Lab", 7, local);
    var peers = EasyTierPeers.Parse(bytes, [adapter], _ => 7);
    if (peers.Count != 2 || EasyTierPeers.Parse(bytes, [adapter], _ => -1).Count != 0 ||
        EasyTierPeers.Parse(bytes, [], _ => 7).Count != 0) return 1;
    for (int j = 0; j < 3; j++)
    {
        if (j == i) continue;
        var remote = IPAddress.Parse($"10.164.211.{j + 1}");
        var peer = peers.Single(p => p.Remote.Equals(remote));
        if (peer.Device != hosts[j] || peer.Relayed != (i != 0 && j != 0) ||
            !peer.Local.Equals(local) || EasyTierPeers.RouteValid(peer)) return 1;
    }
}
Console.WriteLine("PASS pinned CLI, direct and relay peer listings, missing tunnel and wrong-route rejection");
return 0;
