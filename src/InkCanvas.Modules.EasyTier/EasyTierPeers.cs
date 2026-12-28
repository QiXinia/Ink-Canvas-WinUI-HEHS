using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text.Json;

namespace InkCanvas.Modules.EasyTier;

/// <summary>Read one approved peer listing from a local client. Never read node configuration or change the VPN.</summary>
internal static partial class EasyTierPeers
{
    internal const string Version = "2.7.2";
    private const string Cli = "easytier-cli.exe";
    private const string Unavailable = "app.easyTier.unavailable";
    private const string Untrusted = "app.easyTier.untrustedCli";
    internal const int MaxOutput = 1024 * 1024;
    internal static readonly IReadOnlyDictionary<string, string> Pins = new Dictionary<string, string>
    {
        [Cli] = "2fe5d84768fa6e9942715310306f6759fc108a8f7715a446ac9e75eb6d3ac611",
        ["Packet.dll"] = "c7c03a87eac7243ccbe331554624b18803010b740e311fc8cfddb573096eacac",
        ["wintun.dll"] = "e5da8447dc2c320edc0fc52fa01885c103de8c118481f683643cacc3220dafce"
    };

    internal static async Task<IReadOnlyList<EasyTierPeer>> DiscoverAsync(int rpcPort, CancellationToken token)
    {
        if (rpcPort is < 1024 or > 65535) throw new InvalidOperationException(Unavailable);
        token.ThrowIfCancellationRequested();
        try
        {
            var bytes = await ReadAsync(FindClient(), rpcPort, token).ConfigureAwait(false);
            return Parse(bytes, Interfaces(), RouteIndex);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (InvalidOperationException e) when (e.Message is "app.easyTier.missingCli" or Untrusted) { throw; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception
            or OperationCanceledException or JsonException or InvalidOperationException or InvalidDataException
            or ArgumentException or NotSupportedException or CryptographicException or DllNotFoundException or EntryPointNotFoundException)
        {
            // CLI diagnostics can contain host names and addresses. Do not log them or forward them to UI.
            throw new InvalidOperationException(Unavailable);
        }
    }

    private static string FindClient()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var apps = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string[] paths = [Path.Combine(local, "InkCanvas", "EasyTier", Version),
            Path.Combine(apps, "EasyTier"), Path.Combine(apps, "EasyTier", "resources")];
        return paths.FirstOrDefault(p => Path.IsPathFullyQualified(p) && File.Exists(Path.Combine(p, Cli)))
            ?? throw new InvalidOperationException("app.easyTier.missingCli");
    }

    internal static ProcessStartInfo StartInfo(string directory, int port)
    {
        if (port is < 1024 or > 65535) throw new InvalidOperationException(Unavailable);
        string rpc = "127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture);
        var info = new ProcessStartInfo(Path.Combine(directory, Cli))
        {
            WorkingDirectory = directory, CreateNoWindow = true, UseShellExecute = false,
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            ArgumentList = { "--rpc-portal", rpc, "--output", "json", "peer" }
        };
        info.Environment.Clear();
        info.Environment["PATH"] = Environment.SystemDirectory;
        info.Environment["SystemRoot"] = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        info.Environment["WINDIR"] = info.Environment["SystemRoot"];
        info.Environment["TEMP"] = info.Environment["TMP"] = directory;
        return info;
    }

    internal static async Task<byte[]> ReadAsync(string source, int port, CancellationToken token)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(7));
        var temporary = Directory.CreateTempSubdirectory("InkCanvas-EasyTier-");
        try
        {
            // Execute only these three verified files in a fresh directory. Neither the
            // source directory nor the ambient PATH may supply extra DLLs to the loader.
            foreach (var (name, digest) in Pins)
            {
                string input = Path.Combine(source, name);
                if (!File.Exists(input) || (File.GetAttributes(input) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException(Untrusted);
                await using var stream = new FileStream(input, FileMode.Open, FileAccess.Read, FileShare.Read,
                    64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
                if (stream.Length is < 1 or > 64 * 1024 * 1024) throw new InvalidOperationException(Untrusted);
                byte[] hash = await SHA256.HashDataAsync(stream, limit.Token).ConfigureAwait(false);
                if (Convert.ToHexStringLower(hash) != digest) throw new InvalidOperationException(Untrusted);
                stream.Position = 0;
                await using var output = new FileStream(Path.Combine(temporary.FullName, name), FileMode.CreateNew,
                    FileAccess.Write, FileShare.None, 64 * 1024, FileOptions.Asynchronous);
                await stream.CopyToAsync(output, limit.Token).ConfigureAwait(false);
            }

            var info = StartInfo(temporary.FullName, port);
            using var process = new Process { StartInfo = info };
            limit.Token.ThrowIfCancellationRequested();
            if (!process.Start()) throw new InvalidOperationException(Unavailable);
            Task errors = Task.CompletedTask;
            try
            {
                process.StandardInput.Close();
                errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null, limit.Token);
                var bytes = await CollectAsync(process.StandardOutput.BaseStream, limit.Token).ConfigureAwait(false);
                await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
                if (process.ExitCode != 0) throw new InvalidOperationException(Unavailable);
                return bytes;
            }
            finally
            {
                if (!process.HasExited)
                {
                    try { process.Kill(); process.WaitForExit(1000); }
                    catch (InvalidOperationException) { }
                }
                // Observe the stderr drain on every exit path, including excess stdout and cancellation.
                try { await errors.ConfigureAwait(false); }
                catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException) { }
            }
        }
        finally
        {
            try
            {
                foreach (var name in Pins.Keys) File.Delete(Path.Combine(temporary.FullName, name));
                temporary.Delete();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    internal static async Task<byte[]> CollectAsync(Stream stream, CancellationToken token)
    {
        var chunk = new byte[8192];
        using var bytes = new MemoryStream();
        int count;
        while ((count = await stream.ReadAsync(chunk, token).ConfigureAwait(false)) > 0)
        {
            if (bytes.Length + count > MaxOutput) throw new InvalidDataException();
            bytes.Write(chunk, 0, count);
        }
        return bytes.ToArray();
    }

    private static string Field(JsonElement element, string key) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out var field) &&
        field.ValueKind == JsonValueKind.String ? field.GetString() : null;

    private static IPAddress Address(JsonElement item)
    {
        var raw = Field(item, "ipv4");
        if (raw is null || raw.Length > 15 || !IPAddress.TryParse(raw, out var address) || !IsPrivate(address) ||
            address.ToString() != raw) return null;
        return address;
    }

    private static bool IsRelay(string cost)
    {
        if (cost == "relay") return true;
        return cost is { Length: >= 8 and <= 10 } && cost.StartsWith("relay(", StringComparison.Ordinal) &&
            cost[^1] == ')' && cost[6] != '0' &&
            int.TryParse(cost.AsSpan(6, cost.Length - 7), NumberStyles.None, CultureInfo.InvariantCulture, out int hops) &&
            hops is >= 2 and <= 255;
    }

    internal static IReadOnlyList<EasyTierPeer> Parse(ReadOnlyMemory<byte> bytes,
        IReadOnlyList<Adapter> adapters, Func<IPAddress, int> route)
    {
        if (bytes.Length > MaxOutput) throw new InvalidDataException();
        using var document = JsonDocument.Parse(bytes, new() { AllowDuplicateProperties = false, MaxDepth = 6 });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() > 4096) throw new InvalidDataException();
        var matches = new List<EasyTierPeer>();
        if (root.GetArrayLength() == 0) return matches;
        if (root[0].ValueKind == JsonValueKind.Object && root[0].TryGetProperty("result", out _))
        {
            if (root.GetArrayLength() > 32) throw new InvalidDataException();
            foreach (var instance in root.EnumerateArray())
            {
                if (instance.ValueKind != JsonValueKind.Object || !instance.TryGetProperty("result", out var peers))
                    throw new InvalidDataException();
                Add(peers, Label(Field(instance, "instance_name")));
            }
        }
        else Add(root, "");
        // Overlapping instances or multiple nodes advertising the same address are ambiguous.
        return matches.GroupBy(p => (p.Local, p.Remote)).Where(g => g.Count() == 1).Select(g => g.First()).ToArray();

        void Add(JsonElement list, string name)
        {
            if (list.ValueKind != JsonValueKind.Array || list.GetArrayLength() > 4096) throw new InvalidDataException();
            var self = list.EnumerateArray().Where(item => Field(item, "cost") == "Local").ToArray();
            if (self.Length != 1 || Address(self[0]) is not { } local) return;
            var bindings = adapters.Where(a => a.Local.Equals(local)).ToArray();
            if (bindings.Length != 1) return;
            var binding = bindings[0];
            foreach (var item in list.EnumerateArray())
            {
                var remote = Address(item);
                var cost = Field(item, "cost");
                bool relayed = IsRelay(cost);
                if (remote is null || remote.Equals(local) || (cost != "p2p" && !relayed)) continue;
                var device = Label(Field(item, "hostname"));
                var peer = new EasyTierPeer(binding.Id, name.Length > 0 ? name : binding.Name, local, remote,
                    device.Length > 0 ? device : remote.ToString(), relayed);
                if (Matches(peer, adapters, route(remote))) matches.Add(peer);
            }
        }
    }
}
