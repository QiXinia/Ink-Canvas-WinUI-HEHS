using System.Security.Cryptography;
using InkCanvas.Modules.EasyTier;
using Xunit;

namespace InkCanvas.Core.Tests;

public sealed class EasyTierCliInstallerTests : IDisposable
{
    private const string ArchiveVariable = "INKCANVAS_EASYTIER_TEST_ARCHIVE";
    private readonly DirectoryInfo _temp = Directory.CreateTempSubdirectory("InkCanvas-EasyTierImport-Test-");

    [Fact]
    public async Task RejectsAnUnpinnedArchiveWithoutCreatingAnInstallationDirectory()
    {
        string archive = Path.Combine(_temp.FullName, "untrusted.zip");
        string destination = Path.Combine(_temp.FullName, "missing-parent", "version");
        await File.WriteAllBytesAsync(archive, [0x50, 0x4b]);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => ImportAsync(archive, destination));

        Assert.Equal(EasyTierCliInstaller.InvalidArchive, error.Message);
        Assert.False(Directory.Exists(Path.GetDirectoryName(destination)));
    }

    [Fact]
    public async Task CanceledImportDoesNotOpenTheArchiveOrCreateFolders()
    {
        string archive = Path.Combine(_temp.FullName, "missing.zip");
        string destination = Path.Combine(_temp.FullName, "version");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ImportAsync(archive, destination, new CancellationToken(true)));

        Assert.Empty(_temp.EnumerateFileSystemInfos());
    }

    [Theory]
    [InlineData("relative.zip")]
    [InlineData(@"\\localhost\InkCanvas-test-share\automatic-retrieval.zip")]
    public async Task RequiresAnAbsoluteLocalArchivePath(string archive)
    {
        string destination = Path.Combine(_temp.FullName, "version");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => ImportAsync(archive, destination));

        Assert.Equal(EasyTierCliInstaller.InvalidArchive, error.Message);
        Assert.Empty(_temp.EnumerateFileSystemInfos());
    }

    [OfficialArchiveFact]
    public async Task ImportsOnlyVerifiedToolsAndTreatsConcurrentImportsAsIdempotent()
    {
        string archive = Environment.GetEnvironmentVariable(ArchiveVariable);
        string destination = Path.Combine(_temp.FullName, "version");

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => ImportAsync(archive, destination)));

        Assert.Equal(EasyTierPeers.Pins.Keys.Order(StringComparer.Ordinal),
            Directory.GetFileSystemEntries(destination).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Empty(_temp.EnumerateDirectories(".easytier-import-*"));
        foreach (var (name, digest) in EasyTierPeers.Pins)
        {
            using var file = File.OpenRead(Path.Combine(destination, name));
            Assert.Equal(digest, Convert.ToHexStringLower(SHA256.HashData(file)));
        }

        string dependency = Path.Combine(destination, "Packet.dll");
        DateTime lastWrite = File.GetLastWriteTimeUtc(dependency);
        await ImportAsync(archive, destination);
        Assert.Equal(lastWrite, File.GetLastWriteTimeUtc(dependency));
    }

    [OfficialArchiveFact]
    public async Task LeavesPartialAndUnknownInstallationsIntact()
    {
        string archive = Environment.GetEnvironmentVariable(ArchiveVariable);
        string destination = Path.Combine(_temp.FullName, "version");
        await ImportAsync(archive, destination);
        File.Delete(Path.Combine(destination, "wintun.dll"));

        var partial = await Assert.ThrowsAsync<InvalidOperationException>(() => ImportAsync(archive, destination));
        Assert.Equal(EasyTierCliInstaller.Conflict, partial.Message);
        Assert.False(File.Exists(Path.Combine(destination, "wintun.dll")));

        string unknown = Path.Combine(destination, "external.dll");
        await File.WriteAllTextAsync(unknown, "external file");
        var conflict = await Assert.ThrowsAsync<InvalidOperationException>(() => ImportAsync(archive, destination));
        Assert.Equal(EasyTierCliInstaller.Conflict, conflict.Message);
        Assert.Equal("external file", await File.ReadAllTextAsync(unknown));
        Assert.Empty(_temp.EnumerateDirectories(".easytier-import-*"));
    }

    public void Dispose() => _temp.Delete(recursive: true);

    private static Task ImportAsync(string archive, string destination, CancellationToken token = default) =>
        EasyTierCliInstaller.ImportAsync(archive, destination, token);

    public sealed class OfficialArchiveFactAttribute : FactAttribute
    {
        public OfficialArchiveFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ArchiveVariable)))
                Skip = $"Set {ArchiveVariable} to the official, pinned EasyTier ZIP to run this test.";
        }
    }
}
