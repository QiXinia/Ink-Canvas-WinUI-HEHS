using System.Text.Json;
using InkCanvas.Extensibility;

namespace InkCanvas.Extensions;

internal sealed class ExtensionFailureHistory(string path)
{
    public const string PauseMessage = "30 分钟内故障达到 3 次，已暂停自动启动。可稍后重试，或在设置中手动重试。";
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(30);
    private readonly object _gate = new();
    private Failure[] _entries;

    private sealed record Failure(string Id, string Version, DateTimeOffset Time);

    public bool IsPaused(ExtensionManifest manifest)
    {
        lock (_gate) return Current().Count(entry => Matches(entry, manifest)) >= 3;
    }

    public bool Record(ExtensionManifest manifest)
    {
        lock (_gate)
        {
            _entries = [.. Current().TakeLast(255), new(manifest.Id, manifest.Version, DateTimeOffset.UtcNow)];
            Save();
            return _entries.Count(entry => Matches(entry, manifest)) >= 3;
        }
    }

    public void Reset(ExtensionManifest manifest)
    {
        lock (_gate)
        {
            var entries = Current();
            if (!entries.Any(entry => Matches(entry, manifest))) return;
            _entries = entries.Where(entry => !Matches(entry, manifest)).ToArray();
            Save();
        }
    }

    private Failure[] Current()
    {
        _entries ??= Load();
        var now = DateTimeOffset.UtcNow;
        _entries = _entries.Where(entry => entry is not null && entry.Time > now - Window && entry.Time <= now).ToArray();
        return _entries;
    }

    private Failure[] Load()
    {
        try
        {
            if (path is null || new FileInfo(path).Length > 128 * 1024) return [];
            return JsonSerializer.Deserialize<Failure[]>(File.ReadAllBytes(path)) ?? [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }

    private void Save()
    {
        if (path is null) return;
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(_entries));
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Core.Diagnostics.FileLog.WriteLogToFile("Extension recovery history: " + ex.GetType().Name);
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static bool Matches(Failure entry, ExtensionManifest manifest)
        => entry.Id == manifest.Id && entry.Version == manifest.Version;
}
