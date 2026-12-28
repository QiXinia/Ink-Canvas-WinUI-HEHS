using System.Security.Cryptography;
using System.Text;
using InkCanvas.Extensibility;

namespace InkCanvas.Extensions;

/// <summary>An explicit user approval for one external package and its declared permissions.</summary>
public sealed record PluginApproval(string Directory, string Fingerprint, long CreatedUtcTicks, string Version,
    string EntryAssembly, string EntryType, PluginCapability[] Capabilities, string[] ImportExtensions)
{
    public bool Matches(PluginApproval current) => current is not null
        && string.Equals(Directory, current.Directory, StringComparison.OrdinalIgnoreCase)
        && string.Equals(Fingerprint, current.Fingerprint, StringComparison.Ordinal)
        && CreatedUtcTicks == current.CreatedUtcTicks
        && Capabilities is not null && Capabilities.SequenceEqual(current.Capabilities)
        && ImportExtensions is not null && ImportExtensions.SequenceEqual(current.ImportExtensions, StringComparer.OrdinalIgnoreCase);

    internal bool CanCarryTo(PluginApproval next) =>
        System.Version.TryParse(Version, out var previousVersion) && System.Version.TryParse(next.Version, out var nextVersion)
        && nextVersion > previousVersion && nextVersion.Major == previousVersion.Major
        && string.Equals(EntryAssembly, next.EntryAssembly, StringComparison.OrdinalIgnoreCase)
        && string.Equals(EntryType, next.EntryType, StringComparison.Ordinal)
        && Capabilities is not null && Capabilities.SequenceEqual(next.Capabilities)
        && ImportExtensions is not null && ImportExtensions.SequenceEqual(next.ImportExtensions, StringComparer.OrdinalIgnoreCase);

    internal static PluginApproval Read(string directory, out ExtensionManifest manifest)
    {
        directory = Path.GetFullPath(directory);
        var info = new DirectoryInfo(directory);
        if (!info.Exists) throw new DirectoryNotFoundException("Plugin package is missing.");
        var files = new List<FileInfo>();
        var directories = new Stack<DirectoryInfo>();
        directories.Push(info);
        while (directories.TryPop(out var current))
        {
            if ((current.Attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Plugin package contains a link.");
            foreach (var item in current.EnumerateFileSystemInfos())
            {
                if ((item.Attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Plugin package contains a link.");
                if (item is DirectoryInfo subdirectory) directories.Push(subdirectory);
                else files.Add((FileInfo)item);
            }
        }

        manifest = ExtensionPackages.Read(Path.Combine(directory, "plugin.json"));
        if (!File.Exists(ExtensionPackages.EntryPath(directory, manifest.EntryAssembly)))
            throw new InvalidDataException("Plugin entry assembly is missing.");

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var file in files.OrderBy(file => file.FullName, StringComparer.Ordinal))
        {
            string relative = Path.GetRelativePath(directory, file.FullName).Replace('\\', '/');
            hash.AppendData(Encoding.UTF8.GetBytes(relative + "\0"));
            using var input = file.OpenRead();
            hash.AppendData(SHA256.HashData(input));
        }
        return new(directory, Convert.ToHexStringLower(hash.GetHashAndReset()), info.CreationTimeUtc.Ticks, manifest.Version,
            manifest.EntryAssembly, manifest.EntryType, manifest.Capabilities.Distinct().Order().ToArray(),
            manifest.ImportExtensions.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray());
    }
}
