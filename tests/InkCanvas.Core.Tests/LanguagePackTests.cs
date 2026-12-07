using System.IO.Compression;
using System.Text.Json;
using InkCanvas.Core.Localization;
using Xunit;

namespace InkCanvas.Core.Tests;

/// <summary>
/// Covers the Task 4 language-pack security boundary: manifest validation, string-table
/// validation, discovery, ZIP/directory import and removal.
/// </summary>
public sealed class LanguagePackTests : IDisposable
{
    private const string PackId = "inkcanvas.lang.de-de";

    private static readonly IReadOnlySet<string> Supported =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "en-US", "de-DE" };

    private static readonly IReadOnlyDictionary<string, string> Baseline =
        new Dictionary<string, string>
        {
            ["greeting"] = "Hello, {0}!",
            ["plain"] = "Plain text",
        };

    private readonly string _root = Path.Combine(Path.GetTempPath(), "inkcanvas-language-pack-" + Guid.NewGuid().ToString("N"));
    private readonly string _app;
    private readonly string _user;

    public LanguagePackTests()
    {
        _app = Path.Combine(_root, "app", "LanguagePacks");
        _user = Path.Combine(_root, "user", "LanguagePacks");
        Directory.CreateDirectory(_app);
        Directory.CreateDirectory(_user);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public void ValidManifestPasses()
    {
        LanguagePack pack = WritePack(Path.Combine(_app, "de-DE"));

        Assert.Null(LanguagePackValidator.ValidateManifest(pack, Supported));
    }

    [Fact]
    public void ApiVersionOtherThanOneIsRejected()
    {
        LanguagePack pack = WritePack(Path.Combine(_app, "de-DE"), apiVersion: 2);

        Assert.NotNull(LanguagePackValidator.ValidateManifest(pack, Supported));
    }

    [Fact]
    public void UnsupportedLocaleIsRejected()
    {
        LanguagePack pack = WritePack(Path.Combine(_app, "fr-FR"), locale: "fr-FR");

        Assert.NotNull(LanguagePackValidator.ValidateManifest(pack, Supported));
    }

    [Fact]
    public void StringsPathEscapingThePackDirectoryIsRejected()
    {
        LanguagePack pack = WritePack(Path.Combine(_app, "de-DE"), stringsPath: "../evil.json");

        Assert.NotNull(LanguagePackValidator.ValidateManifest(pack, Supported));
    }

    [Fact]
    public void RootedStringsPathIsRejected()
    {
        LanguagePack pack = WritePack(Path.Combine(_app, "de-DE"), stringsPath: @"C:\evil.json");

        Assert.NotNull(LanguagePackValidator.ValidateManifest(pack, Supported));
    }

    [Fact]
    public void MissingKeyIsReported()
    {
        var strings = GoodStrings();
        strings.Remove("plain");

        IReadOnlyList<string> errors = LanguagePackValidator.ValidateStrings(strings, Baseline);

        Assert.Contains("plain", errors);
    }

    [Fact]
    public void ExtraKeyIsReported()
    {
        var strings = GoodStrings();
        strings["unexpected"] = "Überraschung";

        IReadOnlyList<string> errors = LanguagePackValidator.ValidateStrings(strings, Baseline);

        Assert.Contains("unexpected", errors);
    }

    [Fact]
    public void PlaceholderMismatchIsReportedForKey()
    {
        var strings = GoodStrings();
        strings["greeting"] = "Hallo, {1}!";

        IReadOnlyList<string> errors = LanguagePackValidator.ValidateStrings(strings, Baseline);

        Assert.Contains("greeting", errors);
    }

    [Fact]
    public void MatchingTablesProduceNoErrors()
    {
        Assert.Empty(LanguagePackValidator.ValidateStrings(GoodStrings(), Baseline));
    }

    [Fact]
    public void ZipImportThenDiscoverFindsThePack()
    {
        string archive = Path.Combine(_root, "de-de.iclang");
        CreateArchive(archive, strings: GoodStrings());

        var store = new LanguagePackStore(_app, _user, Supported, Baseline);
        string error = store.Import(archive);

        Assert.Null(error);
        LanguagePack pack = Assert.Single(store.Discover());
        Assert.Equal(PackId, pack.Id);
        Assert.Equal("de-DE", pack.Locale);
        Assert.Equal(Path.Combine(_user, PackId), pack.Directory);
        Assert.Equal("Hallo, {0}!", store.LoadStrings(pack)["greeting"]);
    }

    [Fact]
    public void DirectoryImportThenDiscoverFindsThePack()
    {
        string source = Path.Combine(_root, "source-pack");
        WritePack(source, strings: GoodStrings());

        var store = new LanguagePackStore(_app, _user, Supported, Baseline);
        string error = store.Import(source);

        Assert.Null(error);
        Assert.Contains(store.Discover(), pack => pack.Id == PackId);
    }

    [Fact]
    public void ZipImportOnlyExtractsTheWhitelistedFiles()
    {
        string archive = Path.Combine(_root, "de-de.iclang");
        CreateArchive(archive, strings: GoodStrings(), extraEntries: new[] { ("payload.exe", "MZ") });

        var store = new LanguagePackStore(_app, _user, Supported, Baseline);
        Assert.Null(store.Import(archive));

        string installed = Path.Combine(_user, PackId);
        string[] files = Directory.GetFiles(installed, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(installed, file))
            .OrderBy(file => file, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(new[] { "langpack.json", "strings.json" }, files);
    }

    [Fact]
    public void ZipImportRejectsManifestPathEscape()
    {
        string archive = Path.Combine(_root, "escape.iclang");
        CreateArchive(archive, stringsPath: "../evil.json");

        var store = new LanguagePackStore(_app, _user, Supported, Baseline);
        string error = store.Import(archive);

        Assert.NotNull(error);
        Assert.Empty(store.Discover());
        Assert.False(File.Exists(Path.Combine(_user, "..", "evil.json")));
    }

    [Fact]
    public void OversizedPackIsRejected()
    {
        var strings = GoodStrings();
        strings["greeting"] = new string('a', 4 * 1024 * 1024 + 1);
        string archive = Path.Combine(_root, "huge.iclang");
        CreateArchive(archive, strings: strings);

        var store = new LanguagePackStore(_app, _user, Supported, Baseline);
        string error = store.Import(archive);

        Assert.NotNull(error);
        Assert.Empty(store.Discover());
        Assert.False(Directory.Exists(Path.Combine(_user, PackId)));
    }

    [Fact]
    public void ImportRejectsMissingRequiredKey()
    {
        var strings = GoodStrings();
        strings.Remove("plain");
        string archive = Path.Combine(_root, "missing.iclang");
        CreateArchive(archive, strings: strings);

        var store = new LanguagePackStore(_app, _user, Supported, Baseline);

        Assert.NotNull(store.Import(archive));
        Assert.Empty(store.Discover());
    }

    [Fact]
    public void RemoveDeletesUserPackAndItIsNoLongerDiscovered()
    {
        string archive = Path.Combine(_root, "de-de.iclang");
        CreateArchive(archive, strings: GoodStrings());
        var store = new LanguagePackStore(_app, _user, Supported, Baseline);
        Assert.Null(store.Import(archive));
        Assert.Single(store.Discover());

        store.Remove(PackId);

        Assert.Empty(store.Discover());
        Assert.False(Directory.Exists(Path.Combine(_user, PackId)));
    }

    [Fact]
    public void RemoveNeverDeletesAnAppDirectoryPack()
    {
        LanguagePack appPack = WritePack(Path.Combine(_app, "de-DE"), strings: GoodStrings());
        var store = new LanguagePackStore(_app, _user, Supported, Baseline);

        store.Remove(appPack.Id);

        Assert.True(Directory.Exists(appPack.Directory));
        Assert.Single(store.Discover());
    }

    [Fact]
    public void DiscoverPrefersTheHigherVersionForTheSameLocale()
    {
        WritePack(Path.Combine(_app, "de-old"), version: "1.0.0", strings: GoodStrings());
        WritePack(Path.Combine(_user, "de-new"), version: "2.1.0", strings: GoodStrings());

        var store = new LanguagePackStore(_app, _user, Supported, Baseline);
        LanguagePack pack = Assert.Single(store.Discover());

        Assert.Equal("2.1.0", pack.Version);
        Assert.Equal(Path.Combine(_user, "de-new"), pack.Directory);
    }

    [Fact]
    public void DiscoverOrderIsDeterministicByLocale()
    {
        WritePack(Path.Combine(_app, "de"), locale: "de-DE", strings: GoodStrings());
        WritePack(Path.Combine(_app, "en"), id: "inkcanvas.lang.en-gb", locale: "en-GB", strings: GoodStrings());

        var supported = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "de-DE", "en-GB" };
        var store = new LanguagePackStore(_app, _user, supported, Baseline);

        Assert.Equal(new[] { "de-DE", "en-GB" }, store.Discover().Select(pack => pack.Locale));
    }

    [Fact]
    public void DiscoverSkipsDirectoriesWithoutAManifest()
    {
        Directory.CreateDirectory(Path.Combine(_app, "not-a-pack"));
        File.WriteAllText(Path.Combine(_app, "not-a-pack", "readme.txt"), "nope");

        var store = new LanguagePackStore(_app, _user, Supported, Baseline);

        Assert.Empty(store.Discover());
    }

    [Fact]
    public void DiscoverSkipsLeftoverStagingAndBackupDirectories()
    {
        // These are exactly the names Import creates; a crashed import can leave a complete
        // or partial pack behind. None of them may surface as an installed pack.
        WritePack(Path.Combine(_user, ".staging-" + Guid.NewGuid().ToString("N")), strings: GoodStrings());
        WritePack(Path.Combine(_user, "staging-leftover"), strings: GoodStrings());
        WritePack(Path.Combine(_user, "backup-leftover"), strings: GoodStrings());

        var store = new LanguagePackStore(_app, _user, Supported, Baseline);

        Assert.Empty(store.Discover());
    }

    [Fact]
    public void DiscoverSkipsUnreadablePackAndContinuesWithOthers()
    {
        WritePack(
            Path.Combine(_app, "en-US"),
            id: "inkcanvas.lang.en-us",
            locale: "en-US",
            strings: GoodStrings());

        string broken = Path.Combine(_user, "de-DE");
        WritePack(broken, strings: GoodStrings());

        // Replace langpack.json with a directory: the manifest now exists as a name but cannot
        // be read as a file. This is the same class of failure as a manifest that disappears or
        // is locked between discovery's first read and validation's re-read.
        File.Delete(Path.Combine(broken, "langpack.json"));
        Directory.CreateDirectory(Path.Combine(broken, "langpack.json"));

        var store = new LanguagePackStore(_app, _user, Supported, Baseline);

        LanguagePack pack = Assert.Single(store.Discover());
        Assert.Equal("en-US", pack.Locale);
    }

    private static Dictionary<string, string> GoodStrings() => new()
    {
        ["greeting"] = "Hallo, {0}!",
        ["plain"] = "Nur Text",
    };

    private static LanguagePack WritePack(
        string directory,
        string stringsPath = "strings.json",
        string id = PackId,
        string name = "Deutsch",
        string locale = "de-DE",
        string version = "1.0.0",
        int apiVersion = 1,
        IReadOnlyDictionary<string, string> strings = null)
    {
        Directory.CreateDirectory(directory);
        var manifest = new
        {
            Id = id,
            Name = name,
            Locale = locale,
            Version = version,
            ApiVersion = apiVersion,
            Strings = stringsPath,
        };
        File.WriteAllText(Path.Combine(directory, "langpack.json"), JsonSerializer.Serialize(manifest));
        if (stringsPath == "strings.json")
        {
            File.WriteAllText(
                Path.Combine(directory, stringsPath),
                JsonSerializer.Serialize(strings ?? GoodStrings()));
        }

        return new LanguagePack(id, name, locale, version, apiVersion, directory);
    }

    private static void CreateArchive(
        string path,
        IReadOnlyDictionary<string, string> strings = null,
        string stringsPath = "strings.json",
        string id = PackId,
        string locale = "de-DE",
        string version = "1.0.0",
        int apiVersion = 1,
        IEnumerable<(string Name, string Content)> extraEntries = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        using ZipArchive archive = ZipFile.Open(path, ZipArchiveMode.Create);
        string manifest = JsonSerializer.Serialize(new
        {
            Id = id,
            Name = "Deutsch",
            Locale = locale,
            Version = version,
            ApiVersion = apiVersion,
            Strings = stringsPath,
        });

        AddEntry(archive, "langpack.json", manifest);
        if (stringsPath == "strings.json")
        {
            AddEntry(archive, stringsPath, JsonSerializer.Serialize(strings ?? GoodStrings()));
        }

        if (extraEntries is not null)
        {
            foreach ((string name, string content) in extraEntries)
            {
                AddEntry(archive, name, content);
            }
        }
    }

    private static void AddEntry(ZipArchive archive, string name, string content)
    {
        ZipArchiveEntry entry = archive.CreateEntry(name);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream);
        writer.Write(content);
    }
}
