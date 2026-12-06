using InkCanvas.Core.Localization;
using InkCanvas.Features.Persistence;

namespace InkCanvas.App.Services;

public sealed partial class ShellController
{
    private long _lastCleanup;
    private bool _cleanupRunning;
    private string _cleanupConfiguration;

    private void MaintainAutomation()
    {
        _ = Services.Archives.SaveIfDueAsync();
        if (_board is null && !DocumentActive && Services.ScreenArchives.TakeScheduledSave(_lastSlideShowState))
            _ = SaveScreenArchiveAsync(Loc.T("app.archiveReason.timed"));
        var automation = Services.Settings.Automation;
        long now = Environment.TickCount64;
        if (!automation.AutoDelSavedFiles) { _cleanupConfiguration = null; return; }
        string configuration = automation.AutoSavedStrokesLocation + "|" + automation.AutoDelSavedFilesDaysThreshold;
        if (_cleanupRunning || configuration == _cleanupConfiguration && now - _lastCleanup < 3_600_000) return;
        _cleanupConfiguration = configuration;
        _lastCleanup = now;
        _cleanupRunning = true;
        var snapshot = new Core.Settings.AutomationSettings { AutoDelSavedFiles = true,
            AutoDelSavedFilesDaysThreshold = automation.AutoDelSavedFilesDaysThreshold,
            AutoSavedStrokesLocation = automation.AutoSavedStrokesLocation };
        _ = CleanupAsync(snapshot);
    }

    private async Task CleanupAsync(Core.Settings.AutomationSettings settings)
    {
        try { await Task.Run(() => new AutoSaveService(settings).Prune()); }
        finally { _cleanupRunning = false; }
    }

}
