using System.Runtime.InteropServices;
using System.Text.Json;
using InkCanvas.Core.Update;
using Xunit;

namespace InkCanvas.Core.Tests;

public sealed class ReleaseArchitectureTests
{
    private const string Repository = "example/ink";
    private const string Tag = "v3.23.0";
    private const string Download = "https://github.com/" + Repository + "/releases/download/" + Tag + "/";
    private const string X64Zip = "InkCanvas-WinUI3-3.23.0-win-x64.zip";
    private const string ArmZip = "InkCanvas-WinUI3-3.23.0-win-arm64.zip";
    private const string ArmMsi = "InkCanvas-WinUI3-3.23.0-win-arm64.msi";
    private const string ArmChecksums = "SHA256SUMS-win-arm64.txt";

    [Theory]
    [InlineData(Architecture.X64, false, X64Zip, "SHA256SUMS.txt")]
    [InlineData(Architecture.Arm64, false, ArmZip, ArmChecksums)]
    [InlineData(Architecture.Arm64, true, ArmMsi, ArmChecksums)]
    public void AppReleaseSelectsArchitectureAcrossAllSources(Architecture architecture, bool preferMsi, string package, string checksums)
    {
        string[] names = [X64Zip, ArmMsi, ArmZip, "SHA256SUMS.txt", ArmChecksums];
        var release = Assert.Single(ReleaseFeed.ParseStableList(CreateFeed(names), preferMsi, architecture));
        Assert.Equal(package, release.AssetName);
        Assert.Equal(Download + checksums, release.ChecksumsUrl);

        string html = string.Concat(names.Select(name => $"<li><a href='/{Repository}/releases/download/{Tag}/{name}'>{name}</a></li>"));
        var webRelease = ReleaseWebFeed.ReadAssets(html, Repository, new(Tag, Tag, ""), preferMsi, architecture);
        Assert.Equal(package, webRelease.AssetName);
        Assert.Equal(Download + checksums, webRelease.ChecksumsUrl);

        string sums = string.Join('\n', names.Take(3).Select(name => new string('a', 64) + "  " + name));
        var fallback = ReleaseFeed.ParseLatestChecksums(sums, Repository, preferMsi, architecture);
        Assert.Equal(package, fallback.AssetName);
        Assert.EndsWith("/" + checksums, fallback.ChecksumsUrl);
    }

    [Fact]
    public void Arm64IgnoresOldX64AndUnqualifiedInstallers()
    {
        Assert.Empty(ReleaseFeed.ParseStableList(CreateFeed(X64Zip, "InkCanvas-Setup.exe"), architecture: Architecture.Arm64));
        Assert.Null(ReleaseFeed.ParseLatestChecksums(new string('b', 64) + "  " + X64Zip, Repository, architecture: Architecture.Arm64));
    }

    [Fact]
    public void ModuleAndExplorerPackagesMatchTheirRespectiveArchitectures()
    {
        const string x64Module = "inkcanvas.pdf-1.2.0.zip";
        const string armModule = "inkcanvas.pdf-1.1.0-win-arm64.zip";
        const string x64Explorer = "inkcanvas.shell-preview-1.0.0-win-x64.zip";
        const string armExplorer = "inkcanvas.shell-preview-1.0.0-win-arm64.zip";
        var json = CreateFeed(x64Module, armModule, x64Explorer, armExplorer, "SHA256SUMS.txt", ArmChecksums);
        var nativeArm = ExtensionFeed.Parse(json, Repository, Architecture.Arm64).ToDictionary(extension => extension.Kind);
        Assert.Equal(armModule, nativeArm[RepositoryExtensionKind.Module].Asset.Name);
        Assert.Equal(Download + ArmChecksums, nativeArm[RepositoryExtensionKind.Module].Asset.ChecksumsUrl);
        Assert.Equal(armExplorer, nativeArm[RepositoryExtensionKind.Explorer].Asset.Name);
        var emulatedX64 = ExtensionFeed.Parse(json, Repository, Architecture.X64, Architecture.Arm64).ToDictionary(extension => extension.Kind);
        Assert.Equal(x64Module, emulatedX64[RepositoryExtensionKind.Module].Asset.Name);
        Assert.Equal(armExplorer, emulatedX64[RepositoryExtensionKind.Explorer].Asset.Name);
        Assert.Equal(Download + ArmChecksums, emulatedX64[RepositoryExtensionKind.Explorer].Asset.ChecksumsUrl);
    }

    private static string CreateFeed(params string[] files) => JsonSerializer.Serialize(new[]
    {
        new { tag_name = Tag, assets = files.Select(name => new { name, browser_download_url = Download + name }) },
    });
}
