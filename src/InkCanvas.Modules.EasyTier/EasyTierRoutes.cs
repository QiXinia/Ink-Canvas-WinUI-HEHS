using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;

namespace InkCanvas.Modules.EasyTier;

internal sealed record EasyTierPeer(string InterfaceId, string Network, IPAddress Local,
    IPAddress Remote, string Device, bool Relayed);

internal static partial class EasyTierPeers
{
    internal sealed record Adapter(string Id, string Name, int Index, IPAddress Local);

    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetBestInterface(uint destination, out uint index);

    internal static bool IsEasyTier(NetworkInterface adapter) =>
        IsVirtualAdapter(adapter.Name, adapter.Description, adapter.NetworkInterfaceType);

    internal static bool IsVirtualAdapter(string name, string description, NetworkInterfaceType type)
    {
        if (type == NetworkInterfaceType.Loopback || string.IsNullOrEmpty(name)) return false;
        const StringComparison ignoreCase = StringComparison.OrdinalIgnoreCase;
        if (description?.StartsWith("EasyTier", ignoreCase) == true) return true;
        bool tunnel = type == NetworkInterfaceType.Tunnel || description?.Contains("Wintun", ignoreCase) == true;
        return tunnel && (name.StartsWith("et_", ignoreCase) || name.StartsWith("EasyTier", ignoreCase));
    }

    private static int RouteIndex(IPAddress remote)
    {
        // GetBestInterface expects an IPAddr with its bytes already in network order.
        uint address = BitConverter.ToUInt32(remote.GetAddressBytes());
        return GetBestInterface(address, out uint index) == 0 && index <= int.MaxValue ? (int)index : -1;
    }

    internal static bool IsPrivate(IPAddress address) => address?.GetAddressBytes() is
        [10, _, _, _] or [172, >= 16 and <= 31, _, _] or [192, 168, _, _];

    private static Adapter[] Interfaces()
    {
        var result = new List<Adapter>();
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (!IsEasyTier(adapter) || adapter.OperationalStatus != OperationalStatus.Up ||
                !adapter.Supports(NetworkInterfaceComponent.IPv4)) continue;
            var properties = adapter.GetIPProperties();
            int index = properties.GetIPv4Properties().Index;
            if (index <= 0) continue;
            foreach (var unicast in properties.UnicastAddresses)
            {
                if (unicast.Address.AddressFamily != AddressFamily.InterNetwork || !IsPrivate(unicast.Address) ||
                    unicast.DuplicateAddressDetectionState is not DuplicateAddressDetectionState.Preferred) continue;
                result.Add(new(adapter.Id, Label(adapter.Name), index, unicast.Address));
            }
        }
        return result.ToArray();
    }

    internal static bool RouteValid(EasyTierPeer peer)
    {
        if (peer is null || !IsPrivate(peer.Local) || !IsPrivate(peer.Remote) || peer.Local.Equals(peer.Remote)) return false;
        try { return Matches(peer, Interfaces(), RouteIndex(peer.Remote)); }
        catch (Exception ex) when (ex is NetworkInformationException or InvalidOperationException or NotSupportedException
            or SocketException or UnauthorizedAccessException or DllNotFoundException or EntryPointNotFoundException)
        {
            // Interface enumeration can race a VPN disconnect. End the lease, never use a default route.
            return false;
        }
    }

    internal static bool Matches(EasyTierPeer peer, IReadOnlyList<Adapter> adapters, int routeIndex) =>
        routeIndex > 0 && IsPrivate(peer.Local) && IsPrivate(peer.Remote) && !peer.Local.Equals(peer.Remote) &&
        !adapters.Any(item => item.Local.Equals(peer.Remote)) &&
        adapters.Count(item => item.Local.Equals(peer.Local)) == 1 &&
        adapters.Any(item => item.Id == peer.InterfaceId && item.Index == routeIndex && item.Local.Equals(peer.Local));

    private static string Label(string value)
    {
        var result = new StringBuilder();
        foreach (var rune in (value ?? "").EnumerateRunes())
        {
            if (result.Length >= 64) break;
            if (Rune.IsLetterOrDigit(rune) || rune.Value is ' ' or '-' or '_' or '.' or '(' or ')')
                result.Append(rune.ToString());
        }
        return result.ToString().Trim();
    }
}
