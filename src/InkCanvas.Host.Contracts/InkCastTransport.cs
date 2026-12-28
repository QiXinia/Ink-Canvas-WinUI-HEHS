using System.Net;
using System.Net.NetworkInformation;
using Microsoft.UI.Xaml;

namespace InkCanvas.Host.Contracts;

/// <summary>A user-approved interface and a single remote IPv4 address. The callback verifies the same active route.</summary>
public sealed record InkCastTransportRoute(string Name, IPAddress Local, IPAddress Remote, Func<bool> IsCurrent);

public interface IInkCastTransportProvider
{
    string Name { get; }
    bool OwnsInterface(NetworkInterface adapter);
    Task<InkCastTransportRoute> SelectRouteAsync(Window owner, CancellationToken token);
}

public interface IInkCastTransportRegistry
{
    /// <summary>Register a transport for InkCast. Dispose the registration to remove it and cancel its active sessions.</summary>
    IDisposable Register(IInkCastTransportProvider provider);
}
