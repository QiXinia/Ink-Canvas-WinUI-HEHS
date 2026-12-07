using System.Text.Json;
using System.Runtime.InteropServices;
using InkCanvas.Core.Localization;
using InkCanvas.Core.Update;
using InkCanvas.Core.Versioning;
using InkCanvas.Extensions;
using InkCanvas.Features.Update;
using Microsoft.UI.Dispatching;

namespace InkCanvas.App.Services;

/// <summary>Repository package operations share the application updater's transport, hashes and cache leases.</summary>
public sealed partial class ExtensionUpdateCoordinator : IDisposable
{
    private readonly AppServices _services;
    private readonly UpdateService _update;
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private readonly CancellationTokenSource _lifetime = new();
    private CancellationTokenSource _operation;
    private TaskCompletionSource _operationCompletion;
    private bool _disposed;
    private int _operationId;
    private readonly string _catalogPath;
    public event Action Changed;
    public event Action ProgressChanged;
    private ExtensionRelease[] _catalog = Array.Empty<ExtensionRelease>();
    public IReadOnlyList<ExtensionRelease> Catalog => _catalog
        .Where(item => !ExtensionFeed.IsDeveloperOnly(item.Id) || _services.Settings.Advanced.EnableDeveloperOptions)
        .ToArray();
    public string Status { get; private set; } = Loc.T("app.extensionStatus.idle");
    public UpdateProgress Progress { get; private set; } = new(UpdateStage.Idle);
    public bool IsBusy { get; private set; }
    public bool HasChecked { get; private set; }
    public string ActiveId { get; private set; }
    public AppVersion HostVersion => _update.CurrentVersion;
    public IReadOnlyList<PendingExtension> Pending => _services.ExtensionInstalls.Pending
        .Where(item => !ExtensionFeed.IsDeveloperOnly(item.Id) || _services.Settings.Advanced.EnableDeveloperOptions)
        .ToArray();
    public bool HasReadyInstall => Pending.Any(item => item.CanApplyOn(HostVersion));

    internal bool HasInstalledRepositoryPlugins =>
        _services.Modules.Status.Concat(_services.Plugins.Status).Any(item =>
            item.State != ExtensionState.NotInstalled && Version.TryParse(item.Version, out _)
            && ExtensionFeed.Known.TryGetValue(item.Id, out var known) && known.Kind != RepositoryExtensionKind.Explorer);

    public ExtensionUpdateCoordinator(AppServices services, UpdateService update = null)
    {
        _services = services;
        _update = update ?? new UpdateService(cache: services.UpdateCache);
        _update.ProgressChanged += OnProgress;
        _catalogPath = Path.Combine(services.Store.Directory, "ExtensionUpdates", "catalog.json");
        ReadExplorerVersion();
        try
        {
            if (File.Exists(_catalogPath)) _catalog = (JsonSerializer.Deserialize<ExtensionRelease[]>(File.ReadAllText(_catalogPath)) ?? Array.Empty<ExtensionRelease>())
                .Where(item => item?.Asset is not null && ExtensionFeed.Known.TryGetValue(item.Id ?? "", out var metadata)
                    && metadata.Kind == item.Kind && Version.TryParse(item.Version, out _) && ExtensionFeed.Trusted(item.Asset.Url, _update.Repository)
                    && IsCompatible(item)).ToArray();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException) { }
    }

    public string InstalledVersion(ExtensionRelease release) => release.Kind == RepositoryExtensionKind.Explorer ? _explorerVersion
        : (release.Kind == RepositoryExtensionKind.Module ? _services.Modules.Status : _services.Plugins.Status)
            .FirstOrDefault(item => item.Id == release.Id && item.State != ExtensionState.NotInstalled)?.Version;
    public bool HasUpdate(ExtensionRelease release) => Version.TryParse(InstalledVersion(release), out var installed)
        && Version.Parse(release.Version) > installed;
    public bool FailedInstall(string id) => _services.ExtensionInstalls.Results.Any(item => item.Id == id && !item.Success);
    public string UnavailableReason(ExtensionRelease release) => UnavailableReason(release, HostVersion);

    private string UnavailableReason(ExtensionRelease release, AppVersion hostVersion)
    {
        if (ExtensionFeed.IsDeveloperOnly(release.Id) && !_services.Settings.Advanced.EnableDeveloperOptions)
            return Loc.T("app.extensionStatus.developerOnlyRequired");
        if (!IsCompatible(release)) return Loc.T("app.extensionStatus.incompatible");
        if (release.Kind == RepositoryExtensionKind.Module && release.HostVersion > hostVersion) return Loc.T("app.extensionStatus.hostUpdateRequired", release.HostVersion);
        if (string.IsNullOrWhiteSpace(release.Asset.Sha256) && string.IsNullOrWhiteSpace(release.Asset.ChecksumsUrl)) return Loc.T("app.extensionStatus.missingChecksum");
        return null;
    }

    private static bool IsCompatible(ExtensionRelease release) => ExtensionFeed.MatchesArchitecture(release.Asset.Name,
        release.Kind == RepositoryExtensionKind.Explorer ? RuntimeInformation.OSArchitecture : RuntimeInformation.ProcessArchitecture);
    public bool CanInstall(ExtensionRelease release) => !IsBusy && UnavailableReason(release) is null
        && !AlreadyPrepared(release)
        && (!Version.TryParse(InstalledVersion(release), out var installed) || Version.Parse(release.Version) > installed);

    private bool AlreadyPrepared(ExtensionRelease release) => !FailedInstall(release.Id)
        && Pending.Any(item => item.Id == release.Id && Version.Parse(item.Version) >= Version.Parse(release.Version));

    public Task CheckAsync() => RunAsync(async token =>
    {
        HasChecked = true;
        SetStatus(Loc.T("app.extensionStatus.fetchingCatalog"), UpdateStage.Checking);
        var catalog = await _update.GetExtensionsAsync(token);
        _catalog = catalog.ToArray();
        string path = _catalogPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        try
        {
            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(_catalog), token);
            File.Move(path, _catalogPath, true);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
        SetStatus(Loc.T("app.extensionStatus.catalogFetched", Catalog.Count, _update.LastSource), UpdateStage.Idle);
    });

    public Task InstallAsync(ExtensionRelease release) => RunAsync(async token =>
    {
        if (UnavailableReason(release) is string reason) throw new InvalidOperationException(reason);
        if (Version.TryParse(InstalledVersion(release), out var installed) && Version.Parse(release.Version) <= installed)
        { SetStatus(Loc.T("app.extensionStatus.sameOrNewerInstalled"), UpdateStage.Idle); return; }
        if (AlreadyPrepared(release))
        { SetStatus(Loc.T("app.extensionStatus.readyRestart"), UpdateStage.Waiting); return; }
        await InstallCoreAsync(release, token);
        SetStatus(release.Kind == RepositoryExtensionKind.Explorer ? Loc.T("app.extensionStatus.explorerInstalled", release.Name, release.Version)
            : Loc.T("app.extensionStatus.preparedRestart", release.Name, release.Version), UpdateStage.Waiting);
    });

    public Task UpdateAllAsync() => RunAsync(token => UpdateAllCoreAsync(Catalog, HostVersion, automatic: false, token));

    internal async Task SynchronizeAsync(IReadOnlyList<ExtensionRelease> candidates, AppVersion hostVersion, CancellationToken token)
    {
        while (_operationCompletion is { } active)
            await active.Task.WaitAsync(token);
        token.ThrowIfCancellationRequested();
        if (!_services.Settings.Startup.IsAutoUpdateExtensions) return;
        var compatible = ExtensionFeed.LatestById(candidates.Where(item => item.Kind != RepositoryExtensionKind.Explorer
            && item.HostVersion <= hostVersion && UnavailableReason(item, hostVersion) is null));
        await RunAsync(operationToken => UpdateAllCoreAsync(compatible, hostVersion, automatic: true, operationToken), token);
    }

    private async Task UpdateAllCoreAsync(IEnumerable<ExtensionRelease> catalog, AppVersion hostVersion, bool automatic, CancellationToken token)
    {
        var updates = catalog.Where(item => HasUpdate(item) && UnavailableReason(item, hostVersion) is null
            && !AlreadyPrepared(item)).ToArray();
        int completed = 0; var errors = new List<string>();
        foreach (var release in updates)
        {
            token.ThrowIfCancellationRequested();
            if (automatic && !_services.Settings.Startup.IsAutoUpdateExtensions) break;
            try
            {
                await InstallCoreAsync(release, token, automatic);
                completed++;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                errors.Add(release.Name + " · " + exception.Message);
                Core.Diagnostics.FileLog.WriteLogToFile("插件更新 · " + release.Id + " · " + exception, Core.Diagnostics.LogType.Error);
            }
        }
        bool pending = Pending.Count > 0;
        SetStatus(errors.Count > 0 ? Loc.T("app.extensionStatus.preparedWithErrors", completed, errors.Count) + "\n" + string.Join("\n", errors)
            : pending ? (HasReadyInstall ? Loc.T("app.extensionStatus.readyRestart") : Loc.T("app.extensionStatus.preparedAfterHostUpgrade"))
            : completed > 0 ? Loc.T("app.extensionStatus.updatedCount", completed)
            : Loc.T("app.extensionStatus.allUpToDate"),
            errors.Count > 0 ? UpdateStage.Failed : pending ? UpdateStage.Waiting : UpdateStage.Idle);
    }

    private async Task InstallCoreAsync(ExtensionRelease release, CancellationToken token, bool automatic = false)
    {
        ActiveId = release.Id;
        SetStatus(Loc.T("app.extensionStatus.downloading", release.Name, release.Version), UpdateStage.Downloading);
        string archive = await _update.DownloadAssetAsync(release.Asset, cancellation: token);
        SetStatus(Loc.T("app.extensionStatus.verifyingAndPreparing", release.Name), UpdateStage.Preparing);
        if (release.Kind == RepositoryExtensionKind.Explorer) await InstallExplorerAsync(archive, release, token);
        else
        {
            AppVersion? minimumHostVersion = automatic || release.Kind == RepositoryExtensionKind.Module ? release.HostVersion : null;
            await Task.Run(() => _services.ExtensionInstalls.StageAsync(archive, release, token, minimumHostVersion,
                _services.Settings.Advanced.EnableDeveloperOptions), token);
        }
        _services.ExtensionInstalls.Results.RemoveAll(result => result.Id == release.Id);
        _update.ReleaseCache();
        Notify();
    }

    private async Task RunAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default)
    {
        if (_disposed || IsBusy) return;
        IsBusy = true; int id = ++_operationId;
        var completion = _operationCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _operation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token, cancellationToken);
        try
        {
            Notify();
            await operation(_operation.Token);
        }
        catch (OperationCanceledException) when (_operation.IsCancellationRequested) { if (!_disposed) SetStatus(Loc.T("app.extensionStatus.canceled"), UpdateStage.Canceled); }
        catch (Exception exception)
        {
            if (!_disposed) SetStatus(Loc.T("app.extensionStatus.failed", exception.Message), UpdateStage.Failed);
            Core.Diagnostics.FileLog.WriteLogToFile("插件更新 · " + exception, Core.Diagnostics.LogType.Error);
        }
        finally
        {
            _update.ReleaseCache(); _operation.Dispose(); _operation = null; ActiveId = null; IsBusy = false;
            _operationCompletion = null;
            completion.TrySetResult();
            if (!_disposed && id == _operationId) Notify();
        }
    }
    public void Cancel() { if (Progress.Stage != UpdateStage.Installing) _operation?.Cancel(); }
    private void SetStatus(string text, UpdateStage stage)
    { Status = text; Progress = new(stage, Source: Progress.Source); Notify(); }
    private void OnProgress(UpdateProgress progress)
    {
        int operation = _operationId;
        _dispatcher.TryEnqueue(() =>
        {
            if (_disposed || !IsBusy || operation != _operationId) return;
            Progress = progress;
            Status = progress.Stage switch
            {
                UpdateStage.SwitchingSource => Loc.T("app.extensionStatus.switchingSource"),
                UpdateStage.Downloading => Loc.T("app.extensionStatus.downloadingPlugin"),
                UpdateStage.Verifying => Loc.T("app.extensionStatus.verifyingSha"),
                _ => Status,
            };
            ProgressChanged?.Invoke();
        });
    }
    private void Notify() => Changed?.Invoke();
    public void Dispose()
    {
        if (_disposed) return; _disposed = true; _lifetime.Cancel();
        _update.ProgressChanged -= OnProgress; _update.Dispose();
    }
}
