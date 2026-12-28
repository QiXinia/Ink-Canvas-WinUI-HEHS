using System.IO.Compression;
using System.Security.Cryptography;

namespace InkCanvas.Modules.EasyTier;

internal static class EasyTierCliInstaller
{
    internal const string InvalidArchive = "app.easyTier.invalidCliArchive";
    internal const string Conflict = "app.easyTier.cliInstallConflict";
    internal const string ImportFailed = "app.easyTier.cliImportFailed";

    // The archive digest must match shared/plugins/easytier-win-x64.json and the EasyTierPeers file pins.
    private const string ArchiveDigest = "db80fa6721df18cd2a11df9a9ee5061fc39d6ce2ffca005f213eb2b5d9c8bc95";
    private const string ArchiveDirectory = "easytier-windows-x86_64/";
    private const int MaxFileBytes = 64 * 1024 * 1024;

    internal static string InstallationDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "InkCanvas", "EasyTier", EasyTierPeers.Version);

    internal static async Task ImportAsync(string archivePath, string destination, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            if (!IsLocalPath(archivePath)) throw new InvalidOperationException(InvalidArchive);
            if (!IsLocalPath(destination)) throw new InvalidOperationException(Conflict);
            archivePath = Path.GetFullPath(archivePath);
            destination = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
            var parent = Directory.GetParent(destination) ?? throw new InvalidOperationException(Conflict);
            CheckDirectoryChain(Path.GetDirectoryName(archivePath), InvalidArchive);
            if ((File.GetAttributes(archivePath) & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Offline)) != 0)
                throw new InvalidOperationException(InvalidArchive);

            // The same read-only handle remains open from the archive hash through extraction.
            await using var input = OpenRead(archivePath);
            if (!await MatchesAsync(input, ArchiveDigest, token).ConfigureAwait(false))
                throw new InvalidOperationException(InvalidArchive);
            input.Position = 0;
            using var archive = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true);
            var entries = ReadEntries(archive);

            CheckDirectoryChain(parent.FullName, Conflict);
            if (await IsVerifiedInstallationAsync(destination, token).ConfigureAwait(false)) return;

            parent.Create();
            CheckDirectoryChain(parent.FullName, Conflict);
            string staging = Path.Combine(parent.FullName, ".easytier-import-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            try
            {
                CheckDirectoryChain(staging, Conflict);
                foreach (var (name, entry) in entries)
                {
                    token.ThrowIfCancellationRequested();
                    string path = Path.Combine(staging, name);
                    await using var source = entry.Open();
                    await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                        64 * 1024, FileOptions.Asynchronous);
                    await source.CopyToAsync(output, token).ConfigureAwait(false);
                    if (output.Length != entry.Length) throw new InvalidOperationException(InvalidArchive);
                }
                if (!await IsVerifiedInstallationAsync(staging, token, InvalidArchive).ConfigureAwait(false))
                    throw new InvalidOperationException(InvalidArchive);

                token.ThrowIfCancellationRequested();
                CheckDirectoryChain(parent.FullName, Conflict);
                try { Directory.Move(staging, destination); }
                catch (IOException) when (AttributesIfPresent(destination) is not null)
                {
                    // A concurrent import may already have published the identical complete package.
                    if (!await IsVerifiedInstallationAsync(destination, token).ConfigureAwait(false)) throw;
                }
            }
            finally { RemoveStaging(staging); }
        }
        catch (InvalidDataException error) { throw new InvalidOperationException(InvalidArchive, error); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or CryptographicException)
        {
            throw new InvalidOperationException(ImportFailed, error);
        }
    }

    private static Dictionary<string, ZipArchiveEntry> ReadEntries(ZipArchive archive)
    {
        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
        foreach (var entry in archive.Entries)
        {
            int attributes = entry.ExternalAttributes;
            if (((attributes >> 16) & 0xF000) == 0xA000 || (attributes & (int)FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException(InvalidArchive);
            if (entry.FullName != ArchiveDirectory + entry.Name || !EasyTierPeers.Pins.ContainsKey(entry.Name)) continue;
            if (entry.Length is < 1 or > MaxFileBytes || (attributes & (int)FileAttributes.Directory) != 0
                || !entries.TryAdd(entry.Name, entry))
                throw new InvalidOperationException(InvalidArchive);
        }
        if (entries.Count != EasyTierPeers.Pins.Count) throw new InvalidOperationException(InvalidArchive);
        return entries;
    }

    private static async Task<bool> IsVerifiedInstallationAsync(string path, CancellationToken token, string errorKey = Conflict)
    {
        if (AttributesIfPresent(path) is not { } attributes) return false;
        if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
            throw new InvalidOperationException(errorKey);

        string[] files = Directory.GetFileSystemEntries(path);
        if (files.Length != EasyTierPeers.Pins.Count) throw new InvalidOperationException(errorKey);
        foreach (string file in files)
        {
            token.ThrowIfCancellationRequested();
            if (!EasyTierPeers.Pins.TryGetValue(Path.GetFileName(file), out string digest)
                || (File.GetAttributes(file) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                throw new InvalidOperationException(errorKey);
            await using var stream = OpenRead(file);
            if (!await MatchesAsync(stream, digest, token).ConfigureAwait(false)) throw new InvalidOperationException(errorKey);
        }
        return true;
    }

    private static void CheckDirectoryChain(string path, string errorKey)
    {
        var directories = new Stack<string>();
        for (var item = new DirectoryInfo(path); item is not null; item = item.Parent)
            directories.Push(item.FullName);
        foreach (string directory in directories)
        {
            if (AttributesIfPresent(directory) is { } attributes
                && (attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
                throw new InvalidOperationException(errorKey);
        }
    }

    private static bool IsLocalPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) return false;
        string root = Path.GetPathRoot(path);
        return root is { Length: 3 } && root[1] == ':'
            && new DriveInfo(root).DriveType is DriveType.Fixed or DriveType.Removable or DriveType.CDRom or DriveType.Ram;
    }

    private static FileAttributes? AttributesIfPresent(string path)
    {
        try { return File.GetAttributes(path); }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    private static FileStream OpenRead(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.Read,
        64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);

    private static async Task<bool> MatchesAsync(FileStream file, string digest, CancellationToken token) =>
        file.Length is > 0 and <= MaxFileBytes && Convert.ToHexStringLower(await SHA256.HashDataAsync(file, token).ConfigureAwait(false)) == digest;

    private static void RemoveStaging(string path)
    {
        try
        {
            CheckDirectoryChain(Path.GetDirectoryName(path), Conflict);
            if (AttributesIfPresent(path) is not { } attributes
                || (attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory) return;
            foreach (string name in EasyTierPeers.Pins.Keys) File.Delete(Path.Combine(path, name));
            Directory.Delete(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException) { }
    }
}
