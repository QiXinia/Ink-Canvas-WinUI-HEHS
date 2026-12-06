using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using InkCanvas.Features.Board;
using InkCanvas.Core.Localization;
using InkCanvas.Host.Contracts;
using Microsoft.UI.Xaml.Media;

namespace InkCanvas.Modules.Library;

internal sealed class LibraryEntry : INotifyPropertyChanged
{
    public string Path { get; init; }
    public string Name { get; init; }
    public bool IsFolder { get; init; }
    public long Length { get; init; }
    public DateTime Modified { get; init; }
    public DateTime Created { get; init; }
    public BoardFileType FileType { get; init; }
    public string Details => IsFolder ? Loc.T("modules.library.window.folder") : $"{FileType.Label} · {Modified:g} · {Length / 1024d:N0} KB";
    public string Icon => IsFolder ? "\uF41D" : "\uF379";
    public Microsoft.UI.Xaml.Visibility FileVisibility => IsFolder ? Microsoft.UI.Xaml.Visibility.Collapsed : Microsoft.UI.Xaml.Visibility.Visible;
    private int _pages;
    public int Pages { get => _pages; set { _pages = value; Changed(nameof(PageLabel)); } }
    public string PageLabel => Pages > 0 ? Loc.T("modules.library.store.pageLabel", Pages) : Loc.T("modules.library.store.boardDocument");
    private bool _favorite;
    public bool Favorite { get => _favorite; set { _favorite = value; Changed(nameof(FavoriteGlyph)); Changed(nameof(FavoriteHint)); } }
    public string FavoriteGlyph => "\uF719";
    public string FavoriteHint => Favorite ? Loc.T("modules.library.inspector.removeFavorite") : Loc.T("modules.library.inspector.addFavorite");
    private ImageSource _preview;
    public ImageSource Preview { get => _preview; set { _preview = value; Changed(); } }
    public event PropertyChangedEventHandler PropertyChanged;
    private void Changed([CallerMemberName] string name = null) => PropertyChanged?.Invoke(this, new(name));
}

internal sealed class LibraryState
{
    public List<string> Locations { get; set; } = new();
    public List<string> Favorites { get; set; } = new();
    public List<string> Recent { get; set; } = new();
    public string LastFolder { get; set; }
    public bool ListView { get; set; }
    public bool CompactView { get; set; }
    public string EducationLevel { get; set; } = AcademicSubjects.DefaultLevel;
    public int Sort { get; set; }
}

internal sealed record LibraryLocation(string Title, string Path, string Icon) : INotifyPropertyChanged
{
    private bool _selected;
    public bool Selected
    {
        get => _selected;
        set { _selected = value; PropertyChanged?.Invoke(this, new(nameof(Indicator))); }
    }
    public Microsoft.UI.Xaml.Visibility Indicator => Selected ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;
    public event PropertyChangedEventHandler PropertyChanged;
}

internal sealed class LibraryStore
{
    private readonly IBoardLibraryHost _host;
    private string DirectoryPath => _host.DataDirectory;
    private readonly SemaphoreSlim _previewGate = new(1);
    private readonly SemaphoreSlim _stateGate = new(1);
    public LibraryState State { get; private set; } = new();
    private Task _loading;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (long Length, DateTime Modified, BoardArchiveMetadata Metadata)> _metadata = new(StringComparer.OrdinalIgnoreCase);
    public LibraryStore(IBoardLibraryHost host) => _host = host;

    public Task LoadAsync() => _loading ??= LoadCoreAsync();
    private async Task LoadCoreAsync()
    {
        try
        {
            using var stream = File.OpenRead(System.IO.Path.Combine(DirectoryPath, "library.json"));
            State = await JsonSerializer.DeserializeAsync<LibraryState>(stream) ?? new();
            State.Locations ??= new(); State.Favorites ??= new(); State.Recent ??= new();
            if (!AcademicSubjects.Levels.Contains(State.EducationLevel)) State.EducationLevel = AcademicSubjects.DefaultLevel;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { State = new(); }
    }

    public async Task<BoardArchiveMetadata> ReadMetadataAsync(string path, CancellationToken token)
    {
        var file = new FileInfo(path);
        long length = file.Length;
        DateTime modified = file.LastWriteTimeUtc;
        if (_metadata.TryGetValue(path, out var cached) && cached.Length == length && cached.Modified == modified) return cached.Metadata;
        var metadata = BoardFileType.Pdf.Matches(path)
            ? await _host.ReadPdfClassificationAsync(path, token).ConfigureAwait(false)
            : await BoardService.ReadArchiveMetadataAsync(path, token).ConfigureAwait(false);
        if (_metadata.Count >= 2048) _metadata.Clear();
        _metadata[path] = (length, modified, metadata);
        return metadata;
    }

    public bool CanClassify(LibraryEntry entry) => entry is { IsFolder: false } &&
        (entry.FileType == BoardFileType.Native || entry.FileType == BoardFileType.Pdf && _host.SupportsPdfClassification);

    public async Task WriteClassificationAsync(LibraryEntry entry, string level, string subject, long length, DateTime modified, CancellationToken token)
    {
        if (entry.FileType == BoardFileType.Pdf)
            await _host.WritePdfClassificationAsync(entry.Path, level, subject, length, modified, token);
        else
            await BoardService.UpdateArchiveDetailsAsync(entry.Path, null, null, length, modified, level, subject, false, token);
        _metadata.TryRemove(entry.Path, out _);
    }

    public async Task SaveAsync()
    {
        await _stateGate.WaitAsync();
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            var snapshot = new LibraryState { Locations = State.Locations.ToList(), Favorites = State.Favorites.ToList(), Recent = State.Recent.ToList(), LastFolder = State.LastFolder,
                ListView = State.ListView, CompactView = State.CompactView, Sort = State.Sort, EducationLevel = State.EducationLevel };
            string temporary = System.IO.Path.Combine(DirectoryPath, "library.json.tmp");
            await using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous))
                await JsonSerializer.SerializeAsync(stream, snapshot);
            File.Move(temporary, System.IO.Path.Combine(DirectoryPath, "library.json"), true);
        }
        finally { _stateGate.Release(); }
    }

    public Task<List<LibraryEntry>> ListAsync(string folder, IEnumerable<string> selectedPaths, string query, bool recursive, CancellationToken token,
        IReadOnlyList<string> extensions = null)
    {
        var types = _host.BoardFileTypes.Where(type => extensions is null || extensions.Contains(type.Extension, StringComparer.OrdinalIgnoreCase))
            .ToDictionary(type => type.Extension, StringComparer.OrdinalIgnoreCase);
        return ListAsync(folder, selectedPaths, query, recursive, types, token);
    }

    private static Task<List<LibraryEntry>> ListAsync(string folder, IEnumerable<string> selectedPaths, string query, bool recursive,
        Dictionary<string, BoardFileType> types, CancellationToken token) => Task.Run(() =>
    {
        var paths = selectedPaths ?? Directory.EnumerateFileSystemEntries(folder, "*", new EnumerationOptions
        {
            RecurseSubdirectories = recursive && !string.IsNullOrWhiteSpace(query),
            IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System,
        });
        var result = new List<LibraryEntry>();
        foreach (string path in paths)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists && !Directory.Exists(path)) continue;
                bool isFolder = (info.Attributes & FileAttributes.Directory) != 0;
                BoardFileType type = null;
                if (!isFolder && !types.TryGetValue(info.Extension, out type)) continue;
                if (!string.IsNullOrWhiteSpace(query) && !info.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)) continue;
                result.Add(new() { Path = info.FullName, Name = isFolder ? info.Name : System.IO.Path.GetFileNameWithoutExtension(info.Name),
                    IsFolder = isFolder, FileType = type, Length = isFolder ? 0 : info.Length, Modified = info.LastWriteTime, Created = info.CreationTime });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return result;
    }, token);

    public void Remember(string path)
    {
        State.Recent.RemoveAll(value => value.Equals(path, StringComparison.OrdinalIgnoreCase));
        State.Recent.Insert(0, path);
        if (State.Recent.Count > 100) State.Recent.RemoveRange(100, State.Recent.Count - 100);
    }
    public void RelocatePaths(string source, string destination)
    {
        string Relocate(string path)
        {
            if (path is null) return null;
            if (path.Equals(source, StringComparison.OrdinalIgnoreCase)) return destination;
            return path.StartsWith(source.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) ? destination + path[source.Length..] : path;
        }
        State.Favorites = State.Favorites.Select(Relocate).ToList();
        State.Recent = State.Recent.Select(Relocate).ToList();
        State.Locations = State.Locations.Select(Relocate).ToList();
        State.LastFolder = Relocate(State.LastFolder);
    }

    public async Task<(int Pages, byte[] Png)> PreviewAsync(string path, int page, CancellationToken token)
    {
        var type = FileType(path) ?? throw new InvalidOperationException(Loc.T("modules.library.store.formatUnavailable"));
        await _previewGate.WaitAsync(token);
        try
        {
            var file = new FileInfo(path);
            string identity = $"{file.FullName}|{file.Length}|{file.LastWriteTimeUtc.Ticks}|{page}";
            if (type.CompanionSuffix is { } suffix && new FileInfo(path + suffix) is { Exists: true } companion)
                identity += $"|{companion.Length}|{companion.LastWriteTimeUtc.Ticks}";
            string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
            string cache = System.IO.Path.Combine(DirectoryPath, "Previews", key + ".png");
            int pages = 0;
            if (page == 0 && type == BoardFileType.Native)
            {
                var embedded = await BoardPreview.ReadAsync(path, token);
                pages = embedded.Info?.PageCount ?? 0;
                if (embedded.Cover is not null) return (pages, embedded.Cover);
            }
            if (File.Exists(cache) && File.Exists(cache + ".pages") && new FileInfo(cache).Length <= BoardPreview.MaximumCoverBytes)
            {
                if (int.TryParse(await File.ReadAllTextAsync(cache + ".pages", token), out int cachedPages) && cachedPages > page)
                    return (cachedPages, await File.ReadAllBytesAsync(cache, token));
            }
            var rendered = await _host.PreviewBoardAsync(path, page, token);
            if (rendered.Png is null || rendered.PageCount <= page) throw new InvalidDataException(Loc.T("modules.library.store.pageUnreadable"));
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(cache));
            await File.WriteAllBytesAsync(cache, rendered.Png, token);
            await File.WriteAllTextAsync(cache + ".pages", rendered.PageCount.ToString(), token);
            await Task.Run(() =>
            {
                long size = 0;
                foreach (var entry in new DirectoryInfo(System.IO.Path.GetDirectoryName(cache)).EnumerateFiles("*.png").OrderByDescending(info => info.LastWriteTimeUtc))
                {
                    size += entry.Length;
                    if (size > 128L * 1024 * 1024) try { entry.Delete(); File.Delete(entry.FullName + ".pages"); } catch (IOException) { }
                }
            }, token);
            return rendered;
        }
        finally { _previewGate.Release(); }
    }

    public BoardFileType FileType(string path) => _host.BoardFileTypes.FirstOrDefault(type => type.Matches(path));

    public string NameWithoutFileType(string name) => FileType(name) is { } type ? name[..^type.Extension.Length] : name;

    internal async Task TransferAsync(LibraryEntry entry, string destination, bool copy, CancellationToken token)
    {
        await _previewGate.WaitAsync(token);
        try { await TransferDocumentAsync(entry, destination, copy, token); }
        finally { _previewGate.Release(); }
    }

    private static async Task TransferDocumentAsync(LibraryEntry entry, string destination, bool copy, CancellationToken token)
    {
        string source = entry.Path;
        string suffix = entry.FileType.CompanionSuffix;
        string sourceCompanion = suffix is null ? null : source + suffix;
        string destinationCompanion = suffix is null ? null : destination + suffix;
        bool samePathIgnoringCase = source.Equals(destination, StringComparison.OrdinalIgnoreCase);
        if (!samePathIgnoringCase && (File.Exists(destination) || destinationCompanion is not null && File.Exists(destinationCompanion)))
            throw new IOException(Loc.T("modules.library.store.nameConflict"));

        bool companionTransferred = false;
        try
        {
            if (File.Exists(sourceCompanion))
            {
                await TransferFileAsync(sourceCompanion, destinationCompanion, copy, token);
                companionTransferred = true;
            }
            await TransferFileAsync(source, destination, copy, token);
        }
        catch
        {
            if (companionTransferred)
            {
                if (copy) File.Delete(destinationCompanion);
                else File.Move(destinationCompanion, sourceCompanion);
            }
            throw;
        }
    }

    private static async Task TransferFileAsync(string source, string destination, bool copy, CancellationToken token)
    {
        if (!copy)
        {
            await Task.Run(() => File.Move(source, destination), token);
            return;
        }

        string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan))
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous))
            {
                await input.CopyToAsync(output, token);
                await output.FlushAsync(token);
            }
            token.ThrowIfCancellationRequested();
            File.Move(temporary, destination);
        }
        finally { File.Delete(temporary); }
    }

    public static string NamedPath(string folder, string name, string extension = "")
    {
        name = name.Trim();
        if (extension.Length > 0 && name.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) name = name[..^extension.Length];
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0
            || name.EndsWith('.') || name.EndsWith(' ')) throw new ArgumentException(Loc.T("modules.library.store.invalidName"));
        string stem = name.Split('.')[0].ToUpperInvariant();
        if (new[] { "CON", "PRN", "AUX", "NUL" }.Contains(stem)
            || stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsDigit(stem[3])) throw new ArgumentException(Loc.T("modules.library.store.reservedName"));
        return System.IO.Path.Combine(folder, name + extension);
    }
}
