using System.Diagnostics;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Localization;
using InkCanvas.Features.Persistence;
using InkCanvas.Features.Update;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace InkCanvas.App.Views;

public sealed partial class SettingsWindow
{
    private UpdateStatusCard _updateCard;
    private int _storagePageGeneration;
    private bool _storageCleaning;

    private void BuildStorageSettings()
    {
        S.Storage ??= new();
        var storage = new AppStorage(_services.Store, _updater?.Cache ?? _services.UpdateCache);
        var cache = _updater?.Cache ?? _services.UpdateCache;
        int generation = _storagePageGeneration;
        AddSection(Loc.T("settings.storage.section.cache"));
        var updateBytes = new TextBlock { Text = Loc.T("settings.storage.calculating"), TextWrapping = TextWrapping.Wrap };
        var temporaryBytes = new TextBlock { Text = Loc.T("settings.storage.calculating"), TextWrapping = TextWrapping.Wrap };
        var configurationBytes = new TextBlock { Text = Loc.T("settings.storage.calculating"), TextWrapping = TextWrapping.Wrap };
        var userBytes = new TextBlock { Text = Loc.T("settings.storage.calculating"), TextWrapping = TextWrapping.Wrap };
        var saveState = new TextBlock { TextWrapping = TextWrapping.Wrap };
        _content.Children.Add(Searchable(Card(Row(Loc.T("settings.storage.updateCache.title"), updateBytes, Loc.T("settings.storage.updateCache.note"), 240)), Loc.T("settings.storage.updateCache.title"), Loc.T("settings.storage.updateCache.keywords")));
        _content.Children.Add(Searchable(Card(Row(Loc.T("settings.storage.temp.title"), temporaryBytes, Loc.T("settings.storage.temp.note"), 240)), Loc.T("settings.storage.temp.title"), Loc.T("settings.storage.temp.keywords")));
        _content.Children.Add(ToggleRow(Loc.T("settings.storage.autoClean.title"), () => S.Storage.AutomaticallyCleanCache, value => S.Storage.AutomaticallyCleanCache = value,
            note: Loc.T("settings.storage.autoClean.note")));
        int[] days = { 1, 3, 7, 14, 30 };
        _content.Children.Add(ComboRow(Loc.T("settings.storage.retention.title"), days.Select(value => Loc.T("settings.common.days", value)).ToArray(),
            () => Math.Max(0, Array.IndexOf(days, S.Storage.UpdateCacheDays)), index => S.Storage.UpdateCacheDays = days[index]));
        var clean = ButtonRow(Loc.T("settings.storage.clean.title"), Loc.T("settings.storage.clean.note"), async () =>
        {
            if (_updater?.IsBusy == true || _storageCleaning) return;
            _storageCleaning = true; RefreshControls();
            try
            {
                var result = await Task.Run(() =>
                {
                    var updates = cache.Cleanup(S.Storage.UpdateCacheDays, allUnused: true);
                    var temporary = storage.CleanupTemporaryFiles();
                    return new CacheCleanupResult(updates.FreedBytes + temporary.FreedBytes,
                        updates.RemovedItems + temporary.RemovedItems, updates.SkippedItems + temporary.SkippedItems);
                });
                if (!_closed) ShowNotification(Loc.T("settings.storage.clean.done", FormatBytes(result.FreedBytes), result.RemovedItems, result.SkippedItems));
                await Refresh();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { if (!_closed) ShowNotification(Loc.T("settings.storage.clean.failed", ex.Message), InfoBarSeverity.Error); }
            finally { _storageCleaning = false; if (!_closed) RefreshControls(); }
        }, Loc.T("settings.storage.clean.action"));
        _content.Children.Add(Require(clean, () => _storageCleaning ? Loc.T("settings.storage.clean.running") : _updater?.IsBusy == true ? Loc.T("settings.storage.clean.updateRunning") : null));
        _content.Children.Add(ButtonRow(Loc.T("settings.storage.refresh.title"), Loc.T("settings.storage.refresh.note"), async () => await Refresh(), Loc.T("settings.storage.refresh.action")));
        _content.Children.Add(ButtonRow(Loc.T("settings.storage.openCache.title"), cache.Root, () => OpenStorageFolder(cache.Root), Loc.T("settings.common.openFolder")));
        AddSection(Loc.T("settings.storage.section.userData"));
        _content.Children.Add(Searchable(Card(Row(Loc.T("settings.storage.config.title"), configurationBytes, Loc.T("settings.storage.config.note"), 240)), Loc.T("settings.storage.config.title"), Loc.T("settings.storage.config.keywords")));
        _content.Children.Add(Card(saveState));
        _content.Children.Add(Searchable(Card(Row(Loc.T("settings.storage.other.title"), userBytes, Loc.T("settings.storage.other.note"), 240)), Loc.T("settings.storage.other.title"), Loc.T("settings.storage.other.keywords")));
        _content.Children.Add(ButtonRow(Loc.T("settings.storage.openConfig.title"), _services.Store.Directory, () => OpenStorageFolder(_services.Store.Directory), Loc.T("settings.common.openFolder")));
        _content.Children.Add(InfoRow(Loc.T("settings.storage.info.save")));
        if (!_indexingSearch) _ = Refresh();

        async Task Refresh()
        {
            try
            {
                var info = await Task.Run(storage.Inspect);
                if (_closed || generation != _storagePageGeneration) return;
                updateBytes.Text = Loc.T("settings.storage.cacheSummary", FormatBytes(info.Updates.Bytes), info.Updates.Packages)
                    + (info.Updates.LastCleanupUtc is DateTime last ? "\n" + Loc.T("settings.storage.lastCleanup", last.ToLocalTime().ToString("MM-dd HH:mm")) : "");
                temporaryBytes.Text = FormatBytes(info.TemporaryBytes);
                configurationBytes.Text = FormatBytes(info.ConfigurationBytes);
                userBytes.Text = FormatBytes(info.UserDataBytes);
                saveState.Text = info.SaveError is not null ? Loc.T("settings.storage.saveError", info.SaveError)
                    : (info.RecoveredFromBackup ? Loc.T("settings.storage.recovered") + "\n" : "")
                        + (info.LastSavedUtc is DateTime saved ? Loc.T("settings.storage.lastSaved", saved.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")) : Loc.T("settings.storage.neverSaved"))
                        + (info.HasBackup ? Loc.T("settings.storage.hasBackup") : "");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { if (!_closed && generation == _storagePageGeneration) updateBytes.Text = Loc.T("settings.storage.inspectFailed", ex.Message); }
        }
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = { "B", "KB", "MB", "GB" };
        double value = Math.Max(0, bytes); int unit = 0;
        while (value >= 1024 && unit < units.Length - 1) { value /= 1024; unit++; }
        return $"{value:0.#} {units[unit]}";
    }

    private void OpenStorageFolder(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            Process.Start(new ProcessStartInfo(directory) { UseShellExecute = true });
        }
        catch (Exception ex) { ShowNotification(Loc.T("settings.storage.openFailed", ex.Message), InfoBarSeverity.Error); }
    }
}
