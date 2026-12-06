using InkCanvas.App.Services;
using InkCanvas.Core.Localization;
using InkCanvas.Core.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace InkCanvas.App.Views;

public sealed partial class SettingsWindow
{
    private void BuildArchiveSettings()
    {
        AddSection(Loc.T("settings.archive.section.defaultDir"));
        _content.Children.Add(ArchiveDirectoryRow(Loc.T("settings.archive.manualDir.title"), () => S.Archive.DefaultDirectory, path => S.Archive.DefaultDirectory = path));
        _content.Children.Add(ArchiveDirectoryRow(Loc.T("settings.archive.autoDir.title"), () => S.Archive.AutomaticDirectory, path => S.Archive.AutomaticDirectory = path));
        _content.Children.Add(InfoRow(Loc.T("settings.archive.defaultDir.note")));
        _content.Children.Add(ArchiveDirectoryRow(Loc.T("settings.archive.strokesDir.title"), () => S.Automation.AutoSavedStrokesLocation, path => S.Automation.AutoSavedStrokesLocation = path, shortcuts: PathShortcuts()));

        AddSection(Loc.T("settings.archive.section.boardAutoSave"));
        _content.Children.Add(ToggleRow(Loc.T("settings.archive.saveOnExit.title"), () => S.Archive.SaveOnExit, value => S.Archive.SaveOnExit = value,
            note: Loc.T("settings.archive.saveOnExit.note")));
        _content.Children.Add(ToggleRow(Loc.T("settings.archive.autoSave.title"), () => S.Archive.AutoSaveEnabled, value => S.Archive.AutoSaveEnabled = value,
            note: Loc.T("settings.archive.autoSave.note")));
        _content.Children.Add(Require(ArchiveNumberRow(Loc.T("settings.archive.interval.title"), () => S.Archive.AutoSaveMinutes, value => S.Archive.AutoSaveMinutes = value, 1, 120),
            () => S.Archive.AutoSaveEnabled ? null : Loc.T("settings.require.autoSave")));
        _content.Children.Add(ToggleRow(Loc.T("settings.archive.onlyChanged.title"), () => S.Archive.OnlyWhenChanged, value => S.Archive.OnlyWhenChanged = value,
            note: Loc.T("settings.archive.onlyChanged.note")));
        _content.Children.Add(ToggleRow(Loc.T("settings.archive.skipEmpty.title"), () => S.Archive.SkipEmptyBoards, value => S.Archive.SkipEmptyBoards = value,
            note: Loc.T("settings.archive.skipEmpty.note")));
        _content.Children.Add(ToggleRow(Loc.T("settings.archive.dateFolders.title"), () => S.Archive.UseDateFolders, value => S.Archive.UseDateFolders = value));
        _content.Children.Add(ArchiveNumberRow(Loc.T("settings.archive.keepCount.title"), () => S.Archive.AutomaticCopiesToKeep, value => S.Archive.AutomaticCopiesToKeep = value, 1, 200));
        _content.Children.Add(InfoRow(Loc.T("settings.archive.autoSave.info")));

        AddSection(Loc.T("settings.archive.section.screenshots"));
        _content.Children.Add(ToggleRow(Loc.T("settings.archive.capture.title"), () => S.Archive.ScreenCapture.Enabled, value => S.Archive.ScreenCapture.Enabled = value,
            note: Loc.T("settings.archive.capture.note")));
        _content.Children.Add(ToggleRow(Loc.T("settings.archive.capture.ordinary.title"), () => S.Archive.ScreenCapture.IncludeOrdinaryAnnotation,
            value => S.Archive.ScreenCapture.IncludeOrdinaryAnnotation = value, note: Loc.T("settings.archive.capture.ordinary.note")));
        _content.Children.Add(ArchiveDirectoryRow(Loc.T("settings.archive.capture.dir.title"), () => S.Archive.ScreenCapture.Directory, value => S.Archive.ScreenCapture.Directory = value));
        _content.Children.Add(InfoRow(Loc.T("settings.archive.capture.dir.info")));
        _content.Children.Add(Require(ArchiveNumberRow(Loc.T("settings.archive.capture.interval.title"), () => S.Archive.ScreenCapture.IntervalMinutes,
            value => S.Archive.ScreenCapture.IntervalMinutes = value, 1, 120),
            () => S.Archive.ScreenCapture.Enabled ? null : Loc.T("settings.require.screenArchive")));
        _content.Children.Add(ToggleRow(Loc.T("settings.archive.capture.saveOnMouse.title"), () => S.Archive.ScreenCapture.SaveOnMouseMode, value => S.Archive.ScreenCapture.SaveOnMouseMode = value));
        _content.Children.Add(ToggleRow(Loc.T("settings.archive.capture.saveOnClear.title"), () => S.Archive.ScreenCapture.SaveOnClear, value => S.Archive.ScreenCapture.SaveOnClear = value));
        _content.Children.Add(ToggleRow(Loc.T("settings.archive.capture.saveOnExit.title"), () => S.Archive.ScreenCapture.SaveOnExit, value => S.Archive.ScreenCapture.SaveOnExit = value));
        _content.Children.Add(ToggleRow(Loc.T("settings.archive.capture.onlyChanged.title"), () => S.Archive.ScreenCapture.OnlyWhenChanged, value => S.Archive.ScreenCapture.OnlyWhenChanged = value));
        _content.Children.Add(ArchiveNumberRow(Loc.T("settings.archive.capture.keepCount.title"), () => S.Archive.ScreenCapture.CopiesToKeep, value => S.Archive.ScreenCapture.CopiesToKeep = value, 1, 200));
        _content.Children.Add(ButtonRow(Loc.T("settings.archive.capture.saveNow.title"), Loc.T("settings.archive.capture.saveNow.note"), async () =>
        {
            if (_shell is not ShellController shell) return;
            var result = await shell.SaveScreenArchiveAsync(Loc.T("settings.archive.reason.manualScreen"), force: true);
            if (!_closed) ShowNotification(result is null ? _services.ScreenArchives.LastError ?? Loc.T("settings.archive.capture.saveNow.failed") : Loc.T("settings.archive.capture.saveNow.success", result.Path),
                result is null ? InfoBarSeverity.Informational : InfoBarSeverity.Success);
        }, Loc.T("settings.archive.capture.saveNow.action")));

        AddSection(Loc.T("settings.archive.section.inkScreenshots"));
        _content.Children.Add(ToggleRow(Loc.T("settings.archive.clearShot.title"), () => S.Automation.IsAutoSaveStrokesAtClear,
            v => S.Automation.IsAutoSaveStrokesAtClear = v));
        _content.Children.Add(ToggleRow(Loc.T("settings.archive.shotDateFolders.title"), () => S.Automation.IsSaveScreenshotsInDateFolders,
            v => S.Automation.IsSaveScreenshotsInDateFolders = v));
        _content.Children.Add(ToggleRow(Loc.T("settings.archive.shotSaveInk.title"), () => S.Automation.IsAutoSaveStrokesAtScreenshot,
            v => S.Automation.IsAutoSaveStrokesAtScreenshot = v));
        _content.Children.Add(SliderRow(Loc.T("settings.archive.minStrokes.title"),
            () => S.Automation.MinimumAutomationStrokeNumber, 0, 10,
            v => S.Automation.MinimumAutomationStrokeNumber = (int)v));
        AddSection(Loc.T("settings.archive.section.cleanup"));
        var retentionDays = OriginalMenuCatalog.AutoDeleteDays.Append(S.Automation.AutoDelSavedFilesDaysThreshold)
            .Where(day => day > 0).Distinct().Order().ToArray();
        _content.Children.Add(Require(ToggleRow(Loc.T("settings.archive.autoDelete.title"), () => S.Automation.AutoDelSavedFiles,
            value => S.Automation.AutoDelSavedFiles = value,
            note: Loc.T("settings.archive.autoDelete.note")), SaveDirectoryRequirement));
        _content.Children.Add(Require(ComboRow(Loc.T("settings.archive.retention.title"), retentionDays.Select(day => Loc.T("settings.common.days", day)).ToArray(),
            () => Math.Max(0, Array.IndexOf(retentionDays, S.Automation.AutoDelSavedFilesDaysThreshold)),
            index => S.Automation.AutoDelSavedFilesDaysThreshold = retentionDays[index]),
            () => !S.Automation.AutoDelSavedFiles ? Loc.T("settings.require.autoDelete") : SaveDirectoryRequirement()));

        AddSection(Loc.T("settings.archive.section.fileName"));
        _content.Children.Add(TextRow(Loc.T("settings.archive.title.title"), () => S.Archive.Title, value => S.Archive.Title = value));
        _content.Children.Add(TextRow(Loc.T("settings.archive.class.title"), () => S.Archive.ClassName, value => S.Archive.ClassName = value));
        _content.Children.Add(TextRow(Loc.T("settings.archive.teacher.title"), () => S.Archive.Teacher, value => S.Archive.Teacher = value));
        _content.Children.Add(TextRow(Loc.T("settings.archive.template.title"), () => S.Archive.FileNameTemplate, value => S.Archive.FileNameTemplate = value));
        _content.Children.Add(InfoRow(Loc.T("settings.archive.template.info")));
        var preview = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        _content.Children.Add(Searchable(Card(Row(Loc.T("settings.archive.preview.title"), preview, editorWidth: 360)), Loc.T("settings.archive.preview.title"), Loc.T("settings.archive.preview.keywords")));
        _refreshControls.Add(() =>
        {
            try { preview.Text = ArchivePolicy.FileName(S.Archive, DateTimeOffset.Now, _services.Board.PageCount, Loc.T("settings.archive.reason.exitBoard")); }
            catch (Exception ex) { preview.Text = ex.Message; }
        });
        _content.Children.Add(InfoRow(Loc.T("settings.archive.info.recorded")));

        AddSection(Loc.T("settings.archive.section.state"));
        var state = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        _content.Children.Add(Searchable(Card(state), Loc.T("settings.archive.state.title"), Loc.T("settings.archive.state.keywords")));
        _refreshControls.Add(() =>
        {
            var archives = _services.Archives;
            string last = archives.LastSave is { } saved
                ? Loc.T("settings.archive.state.savedAt", saved.SavedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"), saved.PageCount, FormatBytes(saved.Bytes), saved.Path) : Loc.T("settings.archive.state.noArchive");
            string automatic = archives.LastAutomaticSave is { } auto
                ? Loc.T("settings.archive.state.lastAuto", auto.SavedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"), auto.Reason, auto.Path) : Loc.T("settings.archive.state.noAuto");
            state.Text = (archives.IsSaving ? Loc.T("settings.archive.state.saving") : "") + last + automatic
                + (archives.NextSaveUtc is { } next ? Loc.T("settings.archive.state.nextCheck", next.ToLocalTime().ToString("HH:mm:ss")) : Loc.T("settings.archive.state.autoOff"))
                + (archives.LastError is { } error ? Loc.T("settings.archive.state.saveFailed", error) : "")
                + (_services.AutoSave.LastPath is { } snapshot ? Loc.T("settings.archive.state.snapshot", snapshot) : "")
                + (_services.AutoSave.LastError is { } snapshotError ? Loc.T("settings.archive.state.snapshotFailed", snapshotError) : "");
            var screenArchives = _services.ScreenArchives;
            if (screenArchives.IsSaving) state.Text += Loc.T("settings.archive.state.captureSaving");
            if (screenArchives.LastSave is { } screen) state.Text += Loc.T("settings.archive.state.lastCapture", screen.SavedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"), FormatBytes(screen.Bytes), screen.Path);
            if (screenArchives.LastError is { } screenError) state.Text += Loc.T("settings.archive.state.captureFailed", screenError);
            if (screenArchives.NextSaveUtc is { } screenNext) state.Text += Loc.T("settings.archive.state.nextCapture", screenNext.ToLocalTime().ToString("HH:mm:ss"));
        });
        _content.Children.Add(ButtonRow(Loc.T("settings.archive.backupNow.title"), Loc.T("settings.archive.backupNow.note"), async () =>
        {
            try
            {
                var result = await _services.Archives.SaveAutomaticAsync(Loc.T("app.archiveReason.manualBackup"), force: true);
                if (!_closed) ShowNotification(result is null ? Loc.T("settings.archive.backupNow.empty") : Loc.T("settings.archive.backupNow.success", result.Path));
            }
            catch (Exception ex) { if (!_closed) ShowNotification(Loc.T("settings.archive.backupNow.failed", ex.GetBaseException().Message), InfoBarSeverity.Error); }
        }, Loc.T("settings.archive.backupNow.action")));
        _content.Children.Add(ButtonRow(Loc.T("settings.archive.openAutoDir.title"), Loc.T("settings.archive.openAutoDir.note"), () =>
        {
            try { OpenStorageFolder(ArchivePolicy.AutomaticDirectory(S.Archive)); }
            catch (Exception ex) { ShowNotification(ex.Message, InfoBarSeverity.Error); }
        }, Loc.T("settings.archive.openAutoDir.action")));
        foreach (var refresh in _refreshControls.ToArray()) refresh();
    }

    private UIElement ArchiveNumberRow(string title, Func<int> get, Action<int> set, int min, int max)
    {
        var number = new NumberBox { Minimum = min, Maximum = max, Value = get(), MinHeight = 40, Width = 180,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
        Accessible(number, title);
        number.ValueChanged += (_, args) =>
        {
            if (_building || _synchronizingControls || !double.IsFinite(args.NewValue)) return;
            int value = (int)Math.Clamp(args.NewValue, min, max);
            if (get() == value) return;
            set(value); QueueNumericCommit();
        };
        _refreshControls.Add(() => number.Value = get());
        return Searchable(Card(Row(title, number)), title);
    }

    private UIElement ArchiveDirectoryRow(string title, Func<string> get, Action<string> set, FrameworkElement shortcuts = null)
    {
        var browse = new Button { Content = Loc.T("settings.archive.chooseFolder"), MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Right };
        Accessible(browse, Loc.T("settings.archive.chooseFolder.accessible", title));
        browse.Click += async (_, _) =>
        {
            try
            {
                string initial = string.IsNullOrWhiteSpace(get()) ? S.Archive.DefaultDirectory : get();
                string selected = await ImageFilePicker.PickFolderAsync(WindowChrome.GetWorkArea(this), initial);
                if (_closed || selected is null) return;
                set(selected); Commit();
            }
            catch (Exception ex) { if (!_closed) ShowNotification(Loc.T("settings.archive.chooseFailed", ex.Message), InfoBarSeverity.Error); }
        };
        FrameworkElement actions = browse;
        if (shortcuts is not null)
        {
            var panel = new StackPanel { Spacing = 8 };
            panel.Children.Add(browse);
            panel.Children.Add(shortcuts);
            actions = panel;
        }
        return TextRow(title, get, set, actions);
    }
}
