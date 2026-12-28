using System.Buffers.Text;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace InkCanvas.Modules.InkCast;

internal sealed record InkCastPeer(IPAddress Address, string Number);
internal sealed record InkCastPageState(int Index, int Count, bool Busy);
internal sealed record InkCastBoundRoute(IPAddress Local, IPAddress Remote, Func<bool> IsCurrent, CancellationToken Lifetime);

/// <summary>
/// An explicitly started, one-purpose session. Only the chosen interface listens. The phone
/// gets a short-lived certificate and a one-use credential through the desktop's pairing code.
/// No drawing is sent before the desktop user verifies the number shown on the phone.
/// </summary>
internal sealed class InkCastSession : IDisposable
{
    private static readonly JsonSerializerOptions Json = new()
    {
        MaxDepth = 2,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };
    private static readonly byte[] Ready = "{\"Version\":2,\"Type\":\"ready\"}\n"u8.ToArray();
    private static readonly byte[] Received = "{\"Version\":2,\"Type\":\"received\"}\n"u8.ToArray();
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _timeout = new();
    private readonly X509Certificate2 _certificate;
    private readonly byte[] _credential;
    private readonly byte[] _outgoing;
    private readonly IPAddress _address;
    private readonly string _mode;
    private readonly Func<int, CancellationToken, Task<InkCastPageState>> _pages;
    private readonly Func<InkCastPresentation, CancellationToken, Task> _present;
    private readonly Func<CancellationToken, Task<byte[]>> _project;
    private readonly InkCastLiveMode _liveMode;
    private readonly InkCastBoundRoute _route;
    private readonly bool _live;
    private int _started;
    private bool _disposed;

    private sealed class Greeting
    {
        public required int Version { get; init; }
        public required string Type { get; init; }
        public required string Mode { get; init; }
        public required string Token { get; init; }
    }

    internal string Ticket { get; private set; }
    internal IPEndPoint Endpoint { get; }

    internal static bool IsPrivate(IPAddress address) => address?.GetAddressBytes() is
        [10, _, _, _] or [172, >= 16 and <= 31, _, _] or [192, 168, _, _];

    internal static IPAddress[] LocalAddresses(Func<NetworkInterface, bool> exclude = null)
    {
        var addresses = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
            .Where(n => exclude is null || !exclude(n))
            .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(it => it.Address).Where(IsPrivate);
        return addresses.Distinct().Append(IPAddress.Loopback).ToArray();
    }

    internal static bool AllowedPeer(IPAddress local, IPAddress remote) =>
        local.Equals(IPAddress.Loopback) ? remote.Equals(IPAddress.Loopback) :
        IsPrivate(local) && IsPrivate(remote) && !local.Equals(remote);

    internal InkCastSession(IPAddress local, InkAction outgoing = null, TimeSpan? lifetime = null,
        Func<int, CancellationToken, Task<InkCastPageState>> pages = null,
        Func<InkCastPresentation, CancellationToken, Task> present = null, bool live = false,
        InkCastLiveMode liveMode = InkCastLiveMode.None, Func<CancellationToken, Task<byte[]>> project = null,
        InkCastBoundRoute route = null, Func<NetworkInterface, bool> exclude = null)
    {
        if (pages is not null && outgoing is not null) throw new ArgumentException("Pair one operation at a time.", nameof(pages));
        if ((present is not null && (pages is not null || outgoing is not null)) || (live && present is null))
            throw new ArgumentException("Pair one operation at a time.", nameof(present));
        if (liveMode switch
            {
                InkCastLiveMode.None => project is not null,
                InkCastLiveMode.Lab or InkCastLiveMode.Screen => present is null || live || project is not null,
                InkCastLiveMode.Project => project is null || present is not null || pages is not null || outgoing is not null,
                _ => true,
            }) throw new ArgumentException("Choose one presentation source or destination.", nameof(liveMode));
        var duration = lifetime ?? TimeSpan.FromMinutes(2);
        if (duration <= TimeSpan.Zero || duration > TimeSpan.FromMinutes(2)) throw new ArgumentOutOfRangeException(nameof(lifetime));
        if (route is null)
        {
            if (!local.Equals(IPAddress.Loopback) && !LocalAddresses(exclude).Contains(local))
                throw new ArgumentException("Choose a private address of this device.", nameof(local));
        }
        else if (!local.Equals(route.Local) || !AllowedPeer(route.Local, route.Remote) || !RouteValid(route))
            throw new InvalidOperationException("The selected InkCast route is unavailable.");
        _address = local;
        _route = route;
        _outgoing = outgoing?.Encode();
        _pages = pages;
        _present = present;
        _project = project;
        _live = live;
        _liveMode = liveMode;
        _mode = liveMode switch
        {
            InkCastLiveMode.Lab => "lab",
            InkCastLiveMode.Screen => "screen",
            InkCastLiveMode.Project => "project",
            _ => present is not null ? (live ? "live" : "media") :
                pages is not null ? "pages" : outgoing is null ? "push" : "pull",
        };
        _credential = Encoding.ASCII.GetBytes(Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(24)));
        var now = DateTimeOffset.UtcNow;
        _certificate = SessionCertificate(local, now);
        _listener = new TcpListener(local, 0) { ExclusiveAddressUse = true };
        try
        {
            _listener.Start(2);
            Endpoint = (IPEndPoint)_listener.LocalEndpoint;
            Ticket = string.Join('|', "INKCAST2", _mode, local.ToString(), Endpoint.Port.ToString(CultureInfo.InvariantCulture),
                now.Add(duration).ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture),
                Encoding.ASCII.GetString(_credential), Base64Url.EncodeToString(_certificate.RawData));
            _timeout.Token.Register(_listener.Stop);
            _timeout.CancelAfter(duration);
        }
        catch { Dispose(); throw; }
    }

    private static X509Certificate2 SessionCertificate(IPAddress address, DateTimeOffset now)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=InkCast", key, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddIpAddress(address);
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, true));
        using var certificate = request.CreateSelfSigned(now.AddMinutes(-5), now.AddMinutes(5));
        // Schannel cannot use an ephemeral certificate key. Import into a temporary key container
        // whose lifetime is tied to this certificate. Never add it to a Windows trust store.
        byte[] pfx = certificate.Export(X509ContentType.Pfx);
        try { return X509CertificateLoader.LoadPkcs12(pfx, null); }
        finally { CryptographicOperations.ZeroMemory(pfx); }
    }

    internal async Task<InkAction> ExchangeAsync(Func<InkCastPeer, CancellationToken, Task<bool>> approve,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Interlocked.Exchange(ref _started, 1) != 0) throw new InvalidOperationException("InkCast session already used.");
        using var life = CancellationTokenSource.CreateLinkedTokenSource(_timeout.Token, cancellationToken, _route?.Lifetime ?? CancellationToken.None);
        var routeGuard = _route is null ? Task.CompletedTask : GuardRouteAsync(life);
        try
        {
            var options = new SslServerAuthenticationOptions
            {
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                ServerCertificateContext = SslStreamCertificateContext.Create(_certificate, null, offline: true)
            };
            for (int attempt = 0; attempt < 5; attempt++)
            {
                life.Token.ThrowIfCancellationRequested();
                using var socket = await _listener.AcceptTcpClientAsync(life.Token).ConfigureAwait(false);
                if (socket.Client.RemoteEndPoint is not IPEndPoint peer || !AcceptsPeer(peer.Address)) continue;
                using var stream = new SslStream(socket.GetStream(), leaveInnerStreamOpen: false);
                if (!await AuthenticateAsync(stream, options, life.Token).ConfigureAwait(false)) continue;
                if (_route is not null && !RouteValid(_route)) life.Cancel();
                life.Token.ThrowIfCancellationRequested();

                // The authenticated connection consumes this ticket even if the user declines it.
                _listener.Stop();
                ForgetTicket();
                string number = RandomNumberGenerator.GetInt32(1000000).ToString("D6", CultureInfo.InvariantCulture);
                var verify = Encoding.ASCII.GetBytes("{\"Version\":2,\"Type\":\"check\",\"Number\":\"" + number + "\"}\n");
                await stream.WriteAsync(verify, life.Token).ConfigureAwait(false);
                if (!await approve(new InkCastPeer(peer.Address, number), life.Token).WaitAsync(life.Token).ConfigureAwait(false))
                    throw new OperationCanceledException();
                if (_route is not null && !RouteValid(_route)) life.Cancel();
                life.Token.ThrowIfCancellationRequested();

                if (_pages is not null)
                {
                    // The listening socket and credential were destroyed above. The
                    // longer timeout applies only to this already-approved connection.
                    life.Token.ThrowIfCancellationRequested();
                    _timeout.CancelAfter(TimeSpan.FromMinutes(30));
                    await stream.WriteAsync(Ready, life.Token).ConfigureAwait(false);
                    await ServePagesAsync(stream, life.Token).ConfigureAwait(false);
                    return null;
                }

                if (_liveMode != InkCastLiveMode.None)
                {
                    life.Token.ThrowIfCancellationRequested();
                    _timeout.CancelAfter(TimeSpan.FromMinutes(30));
                    await stream.WriteAsync(Ready, life.Token).ConfigureAwait(false);
                    if (_project is null) await ReceiveLiveAsync(stream, life.Token).ConfigureAwait(false);
                    else await ProjectAsync(stream, life.Token).ConfigureAwait(false);
                    return null;
                }

                if (_present is not null)
                {
                    life.Token.ThrowIfCancellationRequested();
                    _timeout.CancelAfter(_live ? TimeSpan.FromMinutes(30) : TimeSpan.FromSeconds(75));
                    await stream.WriteAsync(Ready, life.Token).ConfigureAwait(false);
                    await ServePresentationAsync(stream, life.Token).ConfigureAwait(false);
                    return null;
                }

                using var transfer = CancellationTokenSource.CreateLinkedTokenSource(life.Token);
                transfer.CancelAfter(TimeSpan.FromSeconds(20));
                var token = transfer.Token;
                token.ThrowIfCancellationRequested();
                await stream.WriteAsync(Ready, token).ConfigureAwait(false);
                if (_outgoing is not null)
                {
                    await stream.WriteAsync(_outgoing, token).ConfigureAwait(false);
                    await stream.WriteAsync("\n"u8.ToArray(), token).ConfigureAwait(false);
                    var reply = await ReadFrameAsync(stream, 128, token).ConfigureAwait(false);
                    if (!reply.AsSpan().SequenceEqual(Received.AsSpan(0, Received.Length - 1))) throw new InvalidDataException();
                    return null;
                }
                var bytes = await ReadFrameAsync(stream, InkAction.MaxBytes, token).ConfigureAwait(false);
                var action = InkAction.Parse(bytes);
                token.ThrowIfCancellationRequested();
                await stream.WriteAsync(Received, token).ConfigureAwait(false);
                return action;
            }
            throw new AuthenticationException("InkCast pairing refused.");
        }
        catch (Exception) when (life.IsCancellationRequested) { throw new OperationCanceledException(life.Token); }
        finally
        {
            _listener.Stop();
            ForgetTicket();
            await life.CancelAsync().ConfigureAwait(false);
            await routeGuard.ConfigureAwait(false);
        }
    }

    private bool AcceptsPeer(IPAddress remote) => _route is null
        ? AllowedPeer(_address, remote)
        : _route.Remote.Equals(remote) && RouteValid(_route);

    internal static bool RouteValid(InkCastBoundRoute route)
    {
        if (route.Lifetime.IsCancellationRequested || route.IsCurrent is null) return false;
        try { return route.IsCurrent(); }
        catch (Exception error) when (error is NetworkInformationException or InvalidOperationException or ArgumentException)
        { return false; }
    }

    private async Task GuardRouteAsync(CancellationTokenSource life)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(450));
            do
            {
                if (!RouteValid(_route)) { await life.CancelAsync().ConfigureAwait(false); return; }
            } while (await timer.WaitForNextTickAsync(life.Token).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (life.IsCancellationRequested) { }
    }

    private async Task ReceiveLiveAsync(SslStream stream, CancellationToken token)
    {
        int lastSequence = 0;
        bool received = false;
        while (true)
        {
            using var frameLifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
            frameLifetime.CancelAfter(TimeSpan.FromSeconds(45));
            var item = await InkCastPresentation.ReadLiveAsync(stream, _liveMode, frameLifetime.Token).ConfigureAwait(false);
            if (item is null)
            {
                if (received) return;
                throw new InvalidDataException("No presentation frame was received.");
            }
            if (item.Experiment is { } experiment)
            {
                if (experiment.Seq <= lastSequence || lastSequence == 0 && experiment.Seq != 1)
                    throw new InvalidDataException("Unexpected experiment frame sequence.");
                lastSequence = experiment.Seq;
            }

            await _present(item, frameLifetime.Token).WaitAsync(frameLifetime.Token).ConfigureAwait(false);
            await stream.WriteAsync(Received, frameLifetime.Token).ConfigureAwait(false);
            received = true;
        }
    }

    private async Task ProjectAsync(SslStream stream, CancellationToken token)
    {
        while (true)
        {
            using var frameLifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
            frameLifetime.CancelAfter(TimeSpan.FromSeconds(45));
            var frame = await _project(frameLifetime.Token).WaitAsync(frameLifetime.Token).ConfigureAwait(false);
            if (frame is null) return;
            await InkCastPresentation.WriteScreenAsync(stream, frame, frameLifetime.Token).ConfigureAwait(false);
            var reply = await ReadFrameAsync(stream, 128, frameLifetime.Token).ConfigureAwait(false);
            if (!reply.AsSpan().SequenceEqual(Received.AsSpan(0, Received.Length - 1))) throw new InvalidDataException();
            await Task.Delay(350, frameLifetime.Token).ConfigureAwait(false);
        }
    }

    private async Task ServePresentationAsync(SslStream stream, CancellationToken token)
    {
        bool received = false;
        do
        {
            using var frameLifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
            frameLifetime.CancelAfter(_live ? TimeSpan.FromSeconds(received ? 12 : 30) : TimeSpan.FromSeconds(65));
            InkCastPresentation item;
            try { item = await InkCastPresentation.ReadAsync(stream, _live, frameLifetime.Token).ConfigureAwait(false); }
            catch (EndOfStreamException) when (_live && received) { return; }
            if (_live && received) await Task.Delay(125, frameLifetime.Token).ConfigureAwait(false);
            await _present(item, frameLifetime.Token).WaitAsync(frameLifetime.Token).ConfigureAwait(false);
            await stream.WriteAsync(Received, frameLifetime.Token).ConfigureAwait(false);
            received = true;
        } while (_live);
    }

    private async Task ServePagesAsync(SslStream stream, CancellationToken token)
    {
        // This mode has no upload or download path. Accept only a status query
        // and single-step moves. The first frame must request the current state.
        bool initialized = false;
        long window = Stopwatch.GetTimestamp();
        int frames = 0;
        while (true)
        {
            using var request = CancellationTokenSource.CreateLinkedTokenSource(token);
            request.CancelAfter(TimeSpan.FromSeconds(45));
            byte[] frame;
            try { frame = await ReadFrameAsync(stream, 64, request.Token).ConfigureAwait(false); }
            catch (EndOfStreamException) when (initialized) { return; }
            if (Stopwatch.GetElapsedTime(window) >= TimeSpan.FromSeconds(1))
            {
                frames = 0;
                window = Stopwatch.GetTimestamp();
            }
            if (++frames > 6) throw new InvalidDataException();
            int step = frame.AsSpan().SequenceEqual("{\"Version\":2,\"Type\":\"page\",\"Step\":0}"u8) ? 0 :
                frame.AsSpan().SequenceEqual("{\"Version\":2,\"Type\":\"page\",\"Step\":1}"u8) ? 1 :
                frame.AsSpan().SequenceEqual("{\"Version\":2,\"Type\":\"page\",\"Step\":-1}"u8) ? -1 :
                throw new InvalidDataException();
            if (!initialized && step != 0) throw new InvalidDataException();
            request.CancelAfter(TimeSpan.FromSeconds(5));
            request.Token.ThrowIfCancellationRequested();
            var state = await _pages(step, request.Token).WaitAsync(request.Token).ConfigureAwait(false);
            if (state is null) return;
            if (state.Index < 1 || state.Index > state.Count) throw new InvalidDataException();
            var reply = Encoding.ASCII.GetBytes(FormattableString.Invariant(
                $"{{\"Version\":2,\"Type\":\"pages\",\"Index\":{state.Index},\"Count\":{state.Count},\"Busy\":{(state.Busy ? "true" : "false")}}}\n"));
            await stream.WriteAsync(reply, request.Token).ConfigureAwait(false);
            initialized = true;
        }
    }

    private async Task<bool> AuthenticateAsync(SslStream stream, SslServerAuthenticationOptions options, CancellationToken token)
    {
        using var handshake = CancellationTokenSource.CreateLinkedTokenSource(token);
        handshake.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            await stream.AuthenticateAsServerAsync(options, handshake.Token).ConfigureAwait(false);
            var bytes = await ReadFrameAsync(stream, 512, handshake.Token).ConfigureAwait(false);
            var greeting = JsonSerializer.Deserialize<Greeting>(bytes, Json);
            return greeting is { Version: 2, Type: "pair", Token.Length: 32 } && greeting.Mode == _mode &&
                CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(greeting.Token), _credential);
        }
        catch (Exception ex) when (ex is IOException or AuthenticationException or JsonException or InvalidDataException or OperationCanceledException)
        {
            token.ThrowIfCancellationRequested();
            return false;
        }
    }

    private static async Task<byte[]> ReadFrameAsync(Stream stream, int limit, CancellationToken token)
    {
        // Use InkCast's newline framing, with a hard cap before JSON allocation. Pipelining is
        // intentionally disallowed: the sender must wait for authorization on this socket.
        using var bytes = new MemoryStream();
        byte[] chunk = new byte[Math.Min(8192, limit + 1)];
        while (true)
        {
            int count = await stream.ReadAsync(chunk, token).ConfigureAwait(false);
            if (count == 0) throw new EndOfStreamException();
            int end = Array.IndexOf(chunk, (byte)'\n', 0, count);
            int payload = end < 0 ? count : end;
            if (bytes.Length + payload > limit || end >= 0 && end != count - 1) throw new InvalidDataException();
            bytes.Write(chunk, 0, payload);
            if (end >= 0) return bytes.ToArray();
        }
    }

    private void ForgetTicket()
    {
        Ticket = null;
        CryptographicOperations.ZeroMemory(_credential);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timeout.Cancel();
        _listener.Stop();
        ForgetTicket();
        _certificate.Dispose();
        _timeout.Dispose();
    }
}
