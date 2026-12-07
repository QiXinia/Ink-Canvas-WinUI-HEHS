using InkCanvas.Core.Localization;
using InkCanvas.Core.Update;
using InkCanvas.Core.Versioning;
using InkCanvas.Features.Update;
using Microsoft.UI.Dispatching;

namespace InkCanvas.App.Services;

/// <summary>Check, stage and install on the configured schedule, while the canvas is idle.</summary>
public sealed class UpdateCoordinator : IDisposable
{
    private readonly AppServices _services;
    private readonly UpdateService _update;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private readonly DispatcherQueueTimer _timer;
    private bool _running, _disposed;
    private DateTime _lastCheck = DateTime.MinValue;
    private DateTime _retryAfter = DateTime.MinValue;
    private ReleaseInfo _pending;
    private string _archive, _plan;
    private string _cachedTag;
    private IReadOnlyList<ExtensionRelease> _extensionCatalog;
    private readonly HashSet<AppVersion> _extensionsCheckedFor = new();
    private CancellationTokenSource _operation;
    private int _operationId;
    private bool _maintenanceRunning;

    public UpdateCoordinator(AppServices services, UpdateService update = null)
    {
        _services = services;
        _update = update ?? new UpdateService(cache: services.UpdateCache);
        _update.ProgressChanged += OnProgress;
        _timer = _dispatcher.CreateTimer();
        _timer.Interval = TimeSpan.FromMinutes(1);
        _timer.Tick += async (_, _) =>
        {
            MaintainCache();
            if (_disposed || !services.Settings.Startup.IsAutoUpdate || DateTime.UtcNow < _retryAfter) return;
            if (_pending is not null || DateTime.UtcNow - _lastCheck > TimeSpan.FromHours(6)) await CheckAsync(false);
        };
        _timer.Start();
        MaintainCache();
    }

    public Func<string, string, Task<bool>> Confirm { get; set; }
    public Func<ReleaseInfo, Task<bool>> ConfirmRelease { get; set; }
    public Func<string, string, Task> Notify { get; set; }
    public Func<IReadOnlyList<ReleaseInfo>, Task<ReleaseInfo>> ChooseRelease { get; set; }
    public Func<bool> CanInstallSilently { get; set; }
    public Func<bool, Task<bool>> PrepareForInstall { get; set; }
    public Action ExitForInstall { get; set; }
    public AppVersion CurrentVersion => _update.CurrentVersion;
    public string Status { get; private set; } = Loc.T("app.update.status.notChecked");
    public UpdateProgress Progress { get; private set; } = new(UpdateStage.Idle);
    public bool IsBusy => _running;
    public bool IsSyncingExtensions { get; private set; }
    public bool CanCancel => _running && Progress.Stage is UpdateStage.Checking or UpdateStage.Downloading
        or UpdateStage.Verifying or UpdateStage.Preparing or UpdateStage.SwitchingSource;
    public UpdateCache Cache => _update.Cache;
    public DateTime? LastCheckUtc { get; private set; }
    public string TargetVersion => _pending?.Tag;
    public void Cancel() { if (CanCancel) _operation?.Cancel(); }
    private CancellationToken Token => _operation?.Token ?? _lifetime.Token;
    public event Action StatusChanged;
    public event Action ProgressChanged;

    public async Task CheckAsync(bool interactive)
    {
        if (_running || _disposed || !interactive && !_services.Settings.Startup.IsAutoUpdate) return;
        _running = true;
        StartOperation();
        try
        {
            if (_pending is null || interactive || DateTime.UtcNow - _lastCheck > TimeSpan.FromHours(6))
            {
                var releases = await ReadReleaseCatalogAsync();
                var release = releases.FirstOrDefault();
                if (release is null || !release.IsNewerThan(CurrentVersion))
                {
                    _pending = null;
                    await SynchronizeExtensionsAsync(CurrentVersion);
                    SetStatus(release is null ? Loc.T("app.update.status.noStableRelease") : Loc.T("app.update.status.upToDate", CurrentVersion, _update.LastSource), UpdateStage.Idle);
                    if (interactive) await Say(Loc.T("app.update.check.title"), _extensionsCheckedFor.Contains(CurrentVersion)
                        ? Status + "\n\n" + _services.ExtensionUpdates.Status : Status);
                    return;
                }
                if (_cachedTag != release.Tag) { _archive = null; _plan = null; _cachedTag = release.Tag; }
                _pending = release;
            }
            await InstallPendingAsync(interactive);
        }
        catch (OperationCanceledException) when (Token.IsCancellationRequested) { if (!_disposed) { _pending = null; SetStatus(Loc.T("app.update.status.canceled"), UpdateStage.Canceled); } }
        catch (Exception exception) { await FailedAsync(exception, interactive); }
        finally { FinishOperation(); }
    }

    public async Task ShowVersionsAsync()
    {
        if (_running || _disposed) return;
        _running = true;
        StartOperation();
        try
        {
            var releases = await ReadReleaseCatalogAsync();
            SetStatus(Loc.T("app.update.status.releasesFetched", releases.Count, _update.LastSource), UpdateStage.Idle);
            var selected = ChooseRelease is null ? null : await ChooseRelease(releases);
            if (selected is null) return;
            if (!selected.IsNewerThan(CurrentVersion)) { await Say(Loc.T("app.update.versions.title"), Loc.T("app.update.versions.notNewer")); return; }
            if (_cachedTag != selected.Tag) { _archive = null; _plan = null; _cachedTag = selected.Tag; }
            _pending = selected;
            await InstallPendingAsync(true);
        }
        catch (OperationCanceledException) when (Token.IsCancellationRequested) { if (!_disposed) { _pending = null; SetStatus(Loc.T("app.update.status.canceled"), UpdateStage.Canceled); } }
        catch (Exception exception) { await FailedAsync(exception, true); }
        finally { FinishOperation(); }
    }

    private async Task<IReadOnlyList<ReleaseInfo>> ReadReleaseCatalogAsync()
    {
        SetStatus(Loc.T("app.update.status.fetchingCatalog"), UpdateStage.Checking);
        var (releases, extensions) = await _update.GetReleaseCatalogAsync(_services.ExtensionUpdates.HasInstalledRepositoryPlugins, Token);
        _lastCheck = DateTime.UtcNow;
        LastCheckUtc = _lastCheck;
        _extensionCatalog = extensions;
        _extensionsCheckedFor.Clear();
        return releases;
    }

    private async Task SynchronizeExtensionsAsync(AppVersion hostVersion)
    {
        if (!_services.Settings.Startup.IsAutoUpdateExtensions || _extensionCatalog is null
            || _extensionsCheckedFor.Contains(hostVersion)) return;
        IsSyncingExtensions = true;
        try
        {
            SetStatus(Loc.T("app.update.status.syncingExtensions"), UpdateStage.Preparing);
            await _services.ExtensionUpdates.SynchronizeAsync(_extensionCatalog, hostVersion, Token);
            Token.ThrowIfCancellationRequested();
            _extensionsCheckedFor.Add(hostVersion);
        }
        finally { IsSyncingExtensions = false; }
    }

    private async Task InstallPendingAsync(bool interactive)
    {
        var release = _pending;
        bool silentEnabled = _services.Settings.Startup.IsAutoUpdateWithSilence;
        bool silent = !interactive && UpdatePolicy.MayInstallSilently(_services.Settings.Startup, DateTime.Now);
        if (!interactive && silentEnabled && !silent)
        {
            await SynchronizeExtensionsAsync(CurrentVersion);
            SetStatus(Loc.T("app.update.status.foundWaitingWindow", release.Tag), UpdateStage.Waiting);
            return;
        }
        if (silent && CanInstallSilently?.Invoke() != true)
        {
            await SynchronizeExtensionsAsync(CurrentVersion);
            SetStatus(Loc.T("app.update.status.foundWaitingIdle", release.Tag), UpdateStage.Waiting);
            return;
        }
        if (!silent)
        {
            SetStatus(Loc.T("app.update.status.foundNewVersion", release.Tag), UpdateStage.Waiting);
            string notes = release.Notes ?? "";
            if (notes.Length > 600) notes = notes[..600] + "…";
            bool accepted = ConfirmRelease is not null ? await ConfirmRelease(release)
                : Confirm is not null && await Confirm(Loc.T("app.update.dialog.title"), Loc.T("app.update.dialog.message", release.Tag, CurrentVersion, notes));
            if (!accepted)
            {
                _pending = null;
                SetStatus(Loc.T("app.update.status.thisUpdateCanceled"), UpdateStage.Canceled);
                return;
            }
        }
        string previousArchive = _archive;
        if (_archive is null || !File.Exists(_archive)) _plan = null;
        SetStatus(Loc.T("app.update.status.fetchingAndVerifying", release.Tag), UpdateStage.Downloading);
        _archive = await _update.DownloadAsync(release, cancellation: Token);
        if (_archive != previousArchive) _plan = null;
        if (silent && (!UpdatePolicy.MayInstallSilently(_services.Settings.Startup, DateTime.Now) || CanInstallSilently?.Invoke() != true))
        {
            await SynchronizeExtensionsAsync(CurrentVersion);
            SetStatus(Loc.T("app.update.status.verifiedWaiting"), UpdateStage.Waiting);
            return;
        }
        SetStatus(Loc.T("app.update.status.preparing"), UpdateStage.Preparing);
        if (_plan is null || !File.Exists(_plan))
            _plan = await _update.PrepareAsync(release, _archive, AppContext.BaseDirectory, token: Token);
        await SynchronizeExtensionsAsync(release.Version);
        Token.ThrowIfCancellationRequested();
        if (silent && (!UpdatePolicy.MayInstallSilently(_services.Settings.Startup, DateTime.Now) || CanInstallSilently?.Invoke() != true))
        { SetStatus(Loc.T("app.update.status.preparedWaitingWindow"), UpdateStage.Waiting); return; }
        SetStatus(Loc.T("app.update.status.preparedSavingCanvas"), UpdateStage.Waiting);
        if (PrepareForInstall is null || !await PrepareForInstall(silent))
        {
            if (interactive) _pending = null;
            SetStatus(Loc.T("app.update.status.preparedWaitingInstall"), UpdateStage.Waiting); return;
        }
        if (silent && !UpdatePolicy.MayInstallSilently(_services.Settings.Startup, DateTime.Now)) return;
        using var helper = UpdateService.LaunchUpdate(_plan);
        SetStatus(Loc.T("app.update.status.exitingAndInstalling"), UpdateStage.Installing);
        ExitForInstall?.Invoke();
    }

    private void StartOperation()
    {
        _operationId++;
        _operation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        StatusChanged?.Invoke();
    }
    private void FinishOperation()
    {
        _running = false; _operation?.Dispose(); _operation = null;
        if (_archive is null) _update.ReleaseCache();
        if (!_disposed) StatusChanged?.Invoke();
    }
    private void OnProgress(UpdateProgress progress)
    {
        int operation = _operationId;
        void Apply()
        {
            if (_disposed || !_running || operation != _operationId) return;
            Progress = progress;
            Status = progress.Stage switch
            {
                UpdateStage.Downloading => progress.Fraction is double value
                    ? Loc.T("app.update.status.downloadingPercent", _pending?.Tag, value.ToString("P0"))
                    : Loc.T("app.update.status.downloading", _pending?.Tag),
                UpdateStage.SwitchingSource => Loc.T("app.update.status.switchingSource"),
                UpdateStage.Verifying => Loc.T("app.update.status.verifyingPackage"),
                UpdateStage.Preparing => Loc.T("app.update.status.preparing"),
                _ => Status,
            };
            ProgressChanged?.Invoke();
        }
        if (_dispatcher.HasThreadAccess) Apply();
        else _dispatcher.TryEnqueue(Apply);
    }
    private void SetStatus(string status, UpdateStage stage)
    {
        Status = status;
        Progress = new(stage, Source: Progress.Source);
        StatusChanged?.Invoke();
    }
    private void MaintainCache()
    {
        if (_maintenanceRunning || !_services.Settings.Storage.AutomaticallyCleanCache) return;
        _maintenanceRunning = true;
        int days = _services.Settings.Storage.UpdateCacheDays;
        _ = Task.Run(() =>
        {
            try
            {
                if (Cache.LastCleanupUtc is DateTime last && DateTime.UtcNow - last < TimeSpan.FromHours(24)) return;
                Cache.Cleanup(days);
                new Features.Persistence.AppStorage(_services.Store, Cache).CleanupTemporaryFiles();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { Core.Diagnostics.FileLog.WriteLogToFile("缓存维护失败 · " + ex.Message); }
            finally { _maintenanceRunning = false; }
        });
    }
    private async Task FailedAsync(Exception exception, bool interactive)
    {
        _retryAfter = DateTime.UtcNow.AddMinutes(15);
        _lastCheck = DateTime.UtcNow - TimeSpan.FromHours(6);
        SetStatus(Loc.T("app.update.status.failed", exception.Message), UpdateStage.Failed);
        Core.Diagnostics.FileLog.WriteLogToFile(Status, Core.Diagnostics.LogType.Error);
        if (interactive) await Say(Loc.T("app.update.failed.title"), exception.Message);
    }
    private Task Say(string title, string message) => Notify?.Invoke(title, message) ?? Task.CompletedTask;
    public void Dispose()
    {
        if (_disposed) return; _disposed = true;
        _timer.Stop(); _lifetime.Cancel(); _update.ProgressChanged -= OnProgress; _update.Dispose();
    }
}
