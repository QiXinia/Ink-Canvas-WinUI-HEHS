using System.Runtime.CompilerServices;
using System.Text.Json;
using InkCanvas.Core.Localization;

internal static class LocalizationTestSetup
{
    [ModuleInitializer]
    internal static void Initialize() => Reset();

    internal static void Reset()
    {
        string root = FindRepoRoot();
        var strings = Load(root, "en-US");
        foreach (var pair in Load(root, "zh-Hans")) strings[pair.Key] = pair.Value;
        Loc.Initialize(new LocalizationService("zh-Hans", strings, false));
    }

    private static string FindRepoRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (Directory.Exists(Path.Combine(directory.FullName, "parity", "i18n", "catalog")))
                return directory.FullName;
        throw new InvalidOperationException("Repository root with parity/i18n/catalog was not found.");
    }

    private static Dictionary<string, string> Load(string root, string tag)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string file in Directory.EnumerateFiles(Path.Combine(root, "parity", "i18n", "catalog", tag), "*.json"))
        {
            var values = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file));
            if (values is null) continue;
            foreach (var pair in values) result[pair.Key] = pair.Value;
        }
        return result;
    }
}
