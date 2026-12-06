using System.Text.Json;
using InkCanvas.Core.Localization;
using InkCanvas.Extensibility;
using InkCanvas.Features.Board;
using InkCanvas.Host.Contracts;

namespace InkCanvas.Modules.Library;

internal sealed partial class LibraryService
{
    internal void RegisterAssistant(IModuleContext context)
    {
        const string owner = "inkcanvas.library";
        AssistantPlugin.Context(context, owner, async token =>
        {
            await _store.LoadAsync().WaitAsync(token);
            return JsonSerializer.Serialize(new { folder = _store.State.LastFolder ?? host.DefaultDirectory,
                locations = _store.State.Locations, recent = _store.State.Recent.Take(8), favorites = _store.State.Favorites.Take(8) });
        });
        AssistantPlugin.Tool(context, new("library_list", Loc.T("modules.library.assistant.listDescription"), """
            {"type":"object","properties":{"folder":{"type":"string"},"query":{"type":"string"},"recursive":{"type":"boolean"},"offset":{"type":"integer","minimum":0}},"additionalProperties":false}
            """) { Owner = owner, ReadOnly = true }, async (args, token) =>
        {
            await _store.LoadAsync().WaitAsync(token);
            string folder = args.TryGetProperty("folder", out var directory) ? directory.GetString() : _store.State.LastFolder ?? host.DefaultDirectory;
            string query = args.TryGetProperty("query", out var search) ? search.GetString() : "";
            int offset = args.TryGetProperty("offset", out var start) ? start.GetInt32() : 0;
            if (offset < 0) throw new ArgumentOutOfRangeException(nameof(offset));
            var entries = await _store.ListAsync(folder, null, query, args.TryGetProperty("recursive", out var recursive) && recursive.GetBoolean(), token);
            return new(JsonSerializer.Serialize(new { total = entries.Count, offset, nextOffset = offset + 80 < entries.Count ? (int?)(offset + 80) : null,
                entries = entries.OrderBy(entry => entry.Name).Skip(offset).Take(80).Select(entry => new { entry.Path, entry.Name, entry.IsFolder, entry.Length, entry.Modified }) }));
        });
        AssistantPlugin.Tool(context, new("library_preview", Loc.T("modules.library.assistant.previewDescription"), """
            {"type":"object","properties":{"path":{"type":"string"},"page":{"type":"integer","minimum":1}},"required":["path"],"additionalProperties":false}
            """) { Owner = owner, ReadOnly = true }, async (args, token) =>
        {
            string path = BoardPath(args); int page = args.TryGetProperty("page", out var index) ? index.GetInt32() - 1 : 0;
            if (page < 0) throw new ArgumentOutOfRangeException(nameof(page));
            var preview = await _store.PreviewAsync(path, page, token);
            var metadata = _store.FileType(path) == BoardFileType.Native ? await BoardService.ReadArchiveMetadataAsync(path, token) : null;
            return new(JsonSerializer.Serialize(new { path, page = page + 1, pages = preview.Pages, metadata }), preview.Png);
        });
        AssistantPlugin.Tool(context, new("library_open", Loc.T("modules.library.assistant.openDescription"), """
            {"type":"object","properties":{"path":{"type":"string"}},"required":["path"],"additionalProperties":false}
            """) { Owner = owner, ChangesTarget = true, OpensBoardDocument = true }, async (args, token) =>
        {
            token.ThrowIfCancellationRequested(); string path = BoardPath(args);
            var (opened, documentId) = await host.OpenBoardForAssistantAsync(path, token);
            if (!opened) return new(Loc.T("modules.library.assistant.openFailed")) { IsError = true };
            string message = Loc.T("modules.library.assistant.opened") + " " + path;
            try { await _store.LoadAsync(); _store.Remember(path); await _store.SaveAsync(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            { message += Loc.T("modules.library.assistant.recentSaveFailed") + " " + error.Message; }
            return new(message) { OpenedBoardDocumentId = documentId };
        });
    }
    private string BoardPath(JsonElement args)
    {
        string path = Path.GetFullPath(args.GetProperty("path").GetString());
        if (_store.FileType(path) is null) throw new ArgumentException(Loc.T("modules.library.assistant.unsupported"));
        return path;
    }
}
