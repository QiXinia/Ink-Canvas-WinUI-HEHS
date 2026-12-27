using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using InkCanvas.Core.Update;
using InkCanvas.Core.Versioning;
using InkCanvas.Extensibility;
using InkCanvas.Extensions;
using InkCanvas.App.Services;
using InkCanvas.App.Views;
using InkCanvas.Controls.Controls;
using InkCanvas.Features.Update;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace InkCanvas.App.Diagnostics;

internal static class StorageUpdateRegression
{
    public static async Task Run(string directory)
    {
        Directory.CreateDirectory(directory);
        var checks = new List<object>();
        var keeper = new Window { Content = new Grid() }; keeper.Activate(); keeper.AppWindow.Hide();
        using var services = new AppServices(Path.Combine(directory, "settings"));
        services.Settings.Startup.IsAutoUpdate = false;
        services.Settings.Storage.AutomaticallyCleanCache = false;
        services.SaveSettings();
        var handler = new DownloadHandler();
        using var coordinator = new UpdateCoordinator(services, new UpdateService(
            transport: new UpdateTransport(handler, new[] { "https://ghfile.geekertao.top/" }), cache: services.UpdateCache));
        coordinator.Confirm = (_, _) => Task.FromResult(true);
        coordinator.Notify = (_, _) => Task.CompletedTask;
        SettingsWindow window = null;
        try
        {
            await CheckPluginSync(Path.Combine(directory, "plugin-sync"), Check);
            window = new SettingsWindow(services, coordinator); window.Activate();
            await Task.Delay(200);
            window.SelectCategory("存储与缓存");
            await Task.Delay(200);
            Check("storage page exposes cache and user configuration", Texts(window).Contains("更新缓存") && Texts(window).Contains("用户配置"));
            Check("cache settings are searchable", window.SearchSettings("缓存").Any(entry => entry.Title == "更新缓存"));
            await BoardWindowRegression.SaveVisual((FrameworkElement)window.Content, Path.Combine(directory, "storage.png"));
            var update = coordinator.CheckAsync(true);
            await Wait(() => coordinator.Progress.Stage == UpdateStage.SwitchingSource);
            var card = Descendants(window.Content).OfType<UpdateStatusCard>().Single();
            var bar = Descendants(card).OfType<ProgressBar>().Single();
            var cancel = Descendants(card).OfType<Button>().Single();
            await Wait(() => card.ActualHeight > 0 && bar.Value == 0 && cancel.Visibility == Visibility.Visible
                && Descendants(card).OfType<TextBlock>().Any(text => text.Text == "正在切换更新源…"));
            double switchingHeight = card.ActualHeight;
            Check("source switch clears the old download and keeps the cancel button available",
                coordinator.Progress is { DownloadedBytes: 0, BytesPerSecond: 0, Source: null } && !bar.IsIndeterminate && coordinator.CanCancel);
            handler.AllowMirror.TrySetResult();
            await Wait(() => coordinator.Progress.DownloadedBytes > 0 && coordinator.Progress.BytesPerSecond > 0);
            await Wait(() => bar.Value > 0);
            Check("source switch keeps the progress card height stable", Math.Abs(card.ActualHeight - switchingHeight) < 1);
            Check("download progress includes bytes speed and mirror", coordinator.Progress.Fraction > 0 && coordinator.Progress.TotalBytes > 0
                && coordinator.Progress.BytesPerSecond > 0 && coordinator.Progress.Source == "ghfile.geekertao.top");
            Check("cache cleanup disabled while updating", !Descendants(window.Content).OfType<Button>()
                .Single(button => AutomationProperties.GetName(button) == "清理未使用的缓存").IsEnabled);
            var refreshers = (List<Action>)typeof(SettingsWindow).GetField("_refreshControls", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(window);
            var availability = (Microsoft.UI.Dispatching.DispatcherQueueTimer)typeof(SettingsWindow)
                .GetField("_availabilityTimer", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(window);
            var timestamps = new List<long>();
            int pageRefreshes = 0;
            void CountPageRefresh() => pageRefreshes++;
            void RecordProgress() => timestamps.Add(Stopwatch.GetTimestamp());
            availability.Stop();
            refreshers.Add(CountPageRefresh);
            coordinator.ProgressChanged += RecordProgress;
            try
            {
                await Wait(() => timestamps.Count >= 3);
                Check("download progress does not refresh unrelated settings controls", pageRefreshes == 0);
                Check("download progress is limited to roughly four UI updates per second", Stopwatch.GetElapsedTime(timestamps[0], timestamps[2]) >= TimeSpan.FromMilliseconds(440));
            }
            finally
            {
                coordinator.ProgressChanged -= RecordProgress;
                refreshers.Remove(CountPageRefresh);
                availability.Start();
            }
            window.SelectCategory("画板选项");
            await Task.Delay(60);
            Check("progress persists across settings pages", Descendants(window.Content).OfType<ProgressBar>()
                .Any(progressBar => AutomationProperties.GetName(progressBar) == "更新进度" && progressBar.Visibility == Visibility.Visible && progressBar.Value > 0));
            await BoardWindowRegression.SaveVisual((FrameworkElement)window.Content, Path.Combine(directory, "download.png"));
            window.Close(); window = new SettingsWindow(services, coordinator); window.Activate();
            await Task.Delay(100);
            Check("reopening settings retains ongoing download", coordinator.IsBusy && Descendants(window.Content).OfType<UpdateStatusCard>().Single().Visibility == Visibility.Visible);
            coordinator.Cancel(); await update;
            Check("cancel stops download and clears partial files", !coordinator.IsBusy && coordinator.Progress.Stage == UpdateStage.Canceled
                && Directory.GetFiles(services.UpdateCache.Root, "*.partial", SearchOption.AllDirectories).Length == 0);
            window.SelectCategory("存储与缓存");
            await Task.Delay(150);
            Check("storage cleanup becomes available after cancellation", Descendants(window.Content).OfType<Button>()
                .Single(button => AutomationProperties.GetName(button) == "清理未使用的缓存").IsEnabled);
            string disposable = services.UpdateCache.PackageDirectory(new string('e', 64));
            Directory.CreateDirectory(disposable);
            File.WriteAllBytes(Path.Combine(disposable, "package.zip"), new byte[4096]);
            var clean = Descendants(window.Content).OfType<Button>()
                .Single(button => AutomationProperties.GetName(button) == "清理未使用的缓存");
            ((IInvokeProvider)new ButtonAutomationPeer(clean).GetPattern(PatternInterface.Invoke)).Invoke();
            await Wait(() => !Directory.Exists(disposable));
            Check("normal cleanup action removes unused packages and preserves settings", File.Exists(services.Store.SettingsPath));
            string temporary = Path.Combine(Path.GetTempPath(), "inkcache-install-check-" + Guid.NewGuid().ToString("N"));
            try
            {
                string target = Path.Combine(temporary, "target"), work = Path.Combine(temporary, "cache", "install"), payload = Path.Combine(work, "payload");
                Directory.CreateDirectory(target); Directory.CreateDirectory(payload);
                File.WriteAllText(Path.Combine(target, "InkCanvas.exe"), "isolated installation fixture");
                File.WriteAllText(Path.Combine(payload, "InkCanvas.Core.dll"), "new payload");
                string hash = Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("new payload")));
                var plan = new UpdatePlan(target, payload, "99.0.0", new[] { new UpdateFile("InkCanvas.Core.dll", hash) }, 0, 0, null, false);
                string planPath = Path.Combine(work, "plan.json");
                await File.WriteAllTextAsync(planPath, JsonSerializer.Serialize(plan));
                using var helper = UpdateService.LaunchUpdate(planPath);
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await helper.WaitForExitAsync(timeout.Token);
                var result = JsonSerializer.Deserialize<UpdateResult>(await File.ReadAllTextAsync(Path.Combine(work, "result.json")));
                Check("external installer acquires cache lease and applies isolated payload", helper.ExitCode == 0 && result.Success
                    && File.ReadAllText(Path.Combine(target, "InkCanvas.Core.dll")) == "new payload");
            }
            finally { Directory.Delete(temporary, recursive: true); }
        }
        catch (Exception ex) { checks.Add(new { check = "storage and progress regression exception", passed = false, error = ex.ToString() }); }
        finally
        {
            window?.Close();
            await File.WriteAllTextAsync(Path.Combine(directory, "storage-update.json"), JsonSerializer.Serialize(checks, new JsonSerializerOptions { WriteIndented = true }));
            coordinator.Dispose(); services.Dispose(); keeper.Close(); Application.Current.Exit();
        }
        void Check(string name, bool passed) => checks.Add(new { check = name, passed });
    }

    private static async Task CheckPluginSync(string directory, Action<string, bool> check)
    {
        const string module = "inkcanvas.pdf", broken = "inkcanvas.shape-expansion", uninstalled = "inkcanvas.library";
        const string plugin = "sample.guide-lines", repository = UpdateService.DefaultRepository;
        string user = Path.Combine(directory, "user");
        string pluginPath = Path.Combine(user, "Plugins", plugin);
        Directory.CreateDirectory(pluginPath);
        File.WriteAllText(Path.Combine(pluginPath, "plugin.json"), Manifest(plugin, "1.0.0"));
        File.WriteAllText(Path.Combine(pluginPath, "Extension.dll"), "previous plugin");
        var host = UpdateService.CurrentApplicationVersion;
        var nextHost = new AppVersion(host.Major, host.Minor, host.Patch + 1, 0);
        bool arm = RuntimeInformation.ProcessArchitecture == Architecture.Arm64;
        string platform = arm ? "arm64" : "x64";
        string currentTag = "v" + host, nextTag = "v" + nextHost;
        string app = $"InkCanvas-WinUI3-{host}-win-{platform}.zip", nextApp = $"InkCanvas-WinUI3-{nextHost}-win-{platform}.zip";
        var packages = new Dictionary<string, byte[]>();
        object[] compatible = [Asset(app, currentTag, [1]), Package(module, "1.1.0", currentTag),
            Package(broken, "1.1.0", currentTag, valid: false), Package(plugin, "1.1.0", currentTag, nativeModule: false),
            Package(uninstalled, "1.1.0", currentTag)];
        object futureModule = Package(module, "2.0.0", nextTag);
        string feed = Feed(futureModule);
        int feedRequests = 0, packageRequests = 0;
        var cache = new UpdateCache(Path.Combine(directory, "cache"));
        using var services = new AppServices(user, MakeService());
        services.Settings.Startup.IsAutoUpdate = false;
        foreach (string id in new[] { module, broken })
            services.Modules.Register(new ExtensionManifest { Id = id, Name = id, EntryType = "Fixture", Version = "1.0.0" },
                () => throw new InvalidOperationException("This diagnostic only needs the installed module manifest."));
        using var update = new UpdateCoordinator(services, MakeService());
        string notice = null;
        update.Notify = (_, message) => { notice = message; return Task.CompletedTask; };
        var window = new SettingsWindow(services, update);
        try
        {
            window.Activate();
            await Task.Delay(100);
            window.SelectCategory("关于与更新");
            var toggle = Descendants(window.Content).OfType<ToggleSwitch>().Single(item =>
                AutomationProperties.GetName(item) == "插件自动更新");
            check("plugin auto-update has its own default-on settings switch", toggle.IsOn && toggle.IsEnabled);
            toggle.IsOn = false;
            await update.CheckAsync(interactive: true);
            check("manual app check respects the independent plugin switch", feedRequests == 1 && packageRequests == 0
                && services.ExtensionInstalls.Pending.Count == 0);
            toggle.IsOn = true;
            await update.CheckAsync(interactive: true);
            var pending = services.ExtensionInstalls.Pending;
            check("current app and plugin batch reuse one release list per check", feedRequests == 2 && packageRequests == 3);
            check("only installed, host-compatible modules and plugins are staged", pending.Count == 2
                && pending.Any(item => item.Id == module && item.Version == "1.1.0") && pending.Any(item => item.Id == plugin));
            check("malformed plugin is isolated and reported alongside successful updates", notice.Contains("1 个未完成")
                && update.Progress.Stage == UpdateStage.Idle);
            check("the about page offers restart when compatible plugins are ready", Descendants(window.Content).OfType<Button>().Any(
                button => Equals(button.Content, "重启并应用插件") && button.Visibility == Visibility.Visible && button.IsEnabled));

            services.Settings.Startup.IsAutoUpdate = true;
            services.Settings.Startup.IsAutoUpdateWithSilence = true;
            update.CanInstallSilently = () => false;
            compatible = [.. compatible, Package(plugin, "1.2.0", currentTag, nativeModule: false)];
            feed = Feed(futureModule, Asset(nextApp, nextTag, [2]));
            await update.CheckAsync(interactive: false);
            int requestsBeforeRetry = packageRequests;
            await update.CheckAsync(interactive: false);
            check("automatic app checks respect silent waiting and avoid duplicate plugin batches",
                update.Status.Contains("等待画布空闲") && feedRequests == 3 && packageRequests == requestsBeforeRetry
                && services.ExtensionInstalls.Pending.Any(item => item.Id == plugin && item.Version == "1.2.0")
                && services.ExtensionInstalls.Pending.All(item => item.MinimumHostVersion == host));

            var (_, candidates) = await MakeCatalogAsync();
            await services.ExtensionUpdates.SynchronizeAsync(candidates, nextHost, CancellationToken.None);
            check("a plugin for the selected future app version is deferred", services.ExtensionInstalls.Pending.Any(
                item => item.Id == module && item.Version == "2.0.0" && !item.CanApplyOn(host) && item.CanApplyOn(nextHost)));
        }
        finally { window.Close(); }

        async Task<(IReadOnlyList<ReleaseInfo>, IReadOnlyList<ExtensionRelease>)> MakeCatalogAsync()
        {
            using var service = MakeService();
            return await service.GetReleaseCatalogAsync(includeExtensions: true);
        }

        UpdateService MakeService() => new(transport: new UpdateTransport(new PluginSyncHandler(request =>
        {
            if (request.RequestUri.Host == "api.github.com") { feedRequests++; return new(HttpStatusCode.OK) { Content = new StringContent(feed) }; }
            packageRequests++;
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent(packages[Path.GetFileName(request.RequestUri.AbsolutePath)]) };
        }), Array.Empty<string>()), cache: cache, preferMsi: false);
        string Feed(params object[] recent) => JsonSerializer.Serialize(new[]
        {
            new { tag_name = nextTag, assets = recent },
            new { tag_name = currentTag, assets = compatible },
        });
        object Package(string id, string version, string tag, bool valid = true, bool nativeModule = true)
        {
            using var data = new MemoryStream();
            using (var zip = new ZipArchive(data, ZipArchiveMode.Create, leaveOpen: true))
            {
                using (var writer = new StreamWriter(zip.CreateEntry(id + (nativeModule ? "/module.json" : "/plugin.json")).Open()))
                    writer.Write(Manifest(id, valid ? version : "9.0.0"));
                using var assembly = new StreamWriter(zip.CreateEntry(id + "/Extension.dll").Open());
                assembly.Write(id);
            }
            return Asset(id + "-" + version + (arm ? "-win-arm64" : "") + ".zip", tag, data.ToArray());
        }
        object Asset(string name, string tag, byte[] data)
        {
            packages.Add(name, data);
            return new { name, size = data.Length, digest = "sha256:" + Convert.ToHexStringLower(SHA256.HashData(data)),
                browser_download_url = $"https://github.com/{repository}/releases/download/{tag}/{name}" };
        }
        static string Manifest(string id, string version) => JsonSerializer.Serialize(new
        { Id = id, Name = id, Version = version, EntryType = "Fixture", EntryAssembly = "Extension.dll" });
    }

    private sealed class PluginSyncHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            => Task.FromResult(respond(request));
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        yield return parent;
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
            foreach (var child in Descendants(VisualTreeHelper.GetChild(parent, index))) yield return child;
    }
    private static string Texts(Window window) => string.Join(" ", Descendants(window.Content).OfType<TextBlock>().Select(block => block.Text));
    private static async Task Wait(Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds > 5000) throw new TimeoutException("Update progress did not arrive.");
            await Task.Delay(10);
        }
    }
    private sealed class DownloadHandler : HttpMessageHandler
    {
        private readonly byte[] _package = new byte[4 * 1024 * 1024];
        public TaskCompletionSource AllowMirror { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.RequestUri.AbsolutePath.EndsWith(".zip"))
            {
                bool direct = request.RequestUri.Host == "github.com";
                if (!direct) await AllowMirror.Task.WaitAsync(token);
                var content = new StreamContent(new SlowStream(direct ? _package[..(256 * 1024)] : _package));
                content.Headers.ContentLength = _package.Length;
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
            }
            string digest = "sha256:" + Convert.ToHexStringLower(SHA256.HashData(_package));
            string feed = JsonSerializer.Serialize(new[] { new { tag_name = "v99.0.0", assets = new[] {
                new { name = "InkCanvas-WinUI3-99.0.0-win-x64.zip", size = _package.Length, digest,
                    browser_download_url = "https://github.com/QiXinia/Ink-Canvas-WinUI-HEHS/releases/download/v99.0.0/InkCanvas-WinUI3-99.0.0-win-x64.zip" } } } });
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(feed) };
        }
    }
    private sealed class SlowStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(20, cancellationToken);
            return await base.ReadAsync(buffer[..Math.Min(buffer.Length, 8192)], cancellationToken);
        }
    }
}
