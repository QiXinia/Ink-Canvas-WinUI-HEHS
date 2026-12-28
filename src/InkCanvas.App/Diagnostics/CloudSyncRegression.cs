using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Security;
using System.Reflection;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using InkCanvas.App.Services;
using InkCanvas.App.Views;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Localization;
using InkCanvas.Core.Presentation;
using InkCanvas.Host.Contracts;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace InkCanvas.App.Diagnostics;

internal static class CloudSyncRegression
{
    public static async Task Run(string directory)
    {
        Directory.CreateDirectory(directory);
        var checks = new List<object>();
        using var services = new AppServices(Path.Combine(directory, "settings"));
        services.Settings.Startup.IsAutoUpdate = false;
        services.Settings.PowerPoint.PowerPointSupport = false;
        services.Settings.Archive.DefaultDirectory = Path.Combine(directory, "boards");
        using var shell = new ShellController(services);
        shell.Start(); shell.StartInClickThrough();
        Window window = null;
        try
        {
            Check("cloud module exports its optional service", services.Modules.HasExport<ICloudSyncService>());
            var presentations = services.Modules.GetExport<ICloudPresentationService>();
            Check("cloud module exports its same-account presentation service", presentations is not null);
            Check("presentations require signing in", presentations?.OpenPresentationConnection() is null);
            Check("cloud module contributes its own settings page", services.ModuleSettings.Pages.Any(page => page.Name == "云同步"));
            string configuration = Environment.GetEnvironmentVariable("INKCANVAS_CLOUD_TEST_CONNECTION");
            using var testConnection = string.IsNullOrEmpty(configuration) ? null : JsonDocument.Parse(await File.ReadAllTextAsync(configuration));
            if (testConnection is not null && testConnection.RootElement.TryGetProperty("caFile", out var caPath))
            {
                string serviceUrl = testConnection.RootElement.GetProperty("serviceUrl").GetString();
                using var authority = InstallLoopbackDiagnosticClient(presentations, serviceUrl, caPath.GetString(), out var accessFixture);
                if (Environment.GetEnvironmentVariable("INKCANVAS_CLOUD_TEST_SHUTDOWN") == "1")
                {
                    var extensionSettings = new SettingsWindow(services, updater: null, shell, rosterDirectory: null,
                        initialCategory: Loc.T("settings.nav.modules"));
                    window = extensionSettings;
                    await CheckPublicationShutdownAsync(services, shell, extensionSettings, presentations, testConnection.RootElement, authority, Check);
                    return;
                }
                var view = (FrameworkElement)presentations.GetType().GetMethod("CreateSettingsView")!.Invoke(presentations, null);
                window = new Window { Content = new ScrollViewer { Content = view } };
                window.Activate();
                await Until(() => view.ActualWidth > 0);
                Descendants(view).OfType<TextBox>().Single(box => Equals(box.Header, Loc.T("modules.other.cloudSync.view.serviceHeader"))).Text = serviceUrl;
                Descendants(view).OfType<TextBox>().Single(box => Equals(box.Header, Loc.T("modules.other.cloudSync.view.account"))).Text = testConnection.RootElement.GetProperty("email").GetString();
                Descendants(view).OfType<PasswordBox>().Single(box => Equals(box.Header, Loc.T("modules.other.cloudSync.view.password"))).Password = testConnection.RootElement.GetProperty("password").GetString();
                Invoke(CloudButton("modules.other.cloudSync.view.signIn"));
                await Until(() => presentations.OpenPresentationConnection() is not null);
                Check("the production account view signs in over trusted loopback HTTPS", true);
                var publisher = presentations.OpenPresentationConnection();
                var viewer = presentations.OpenPresentationConnection();
                await CheckPresentationsAsync(shell, publisher, viewer, accessFixture, Check);
                Invoke(CloudButton("modules.other.cloudSync.view.logout"));
                await Until(() => Descendants(view).OfType<TextBlock>().Any(block => block.Text == Loc.T("modules.other.cloudSync.view.loggedOut")));
                Check("logging out revokes both presentation connections", publisher.AccountLifetime.IsCancellationRequested && viewer.AccountLifetime.IsCancellationRequested);
                return;

                Button CloudButton(string key) => Descendants(view).OfType<Button>()
                    .Single(button => AutomationProperties.GetName(button) == Loc.T(key));
            }
            var settings = new SettingsWindow(services, updater: null, shell, rosterDirectory: null, initialCategory: "云同步");
            window = settings;
            window.Activate();
            await Task.Delay(120);
            var root = (FrameworkElement)window.Content;
            var endpoint = Descendants(root).OfType<TextBox>().Single(box => box.Header?.ToString() == "HTTPS 同步服务地址");
            Check("distributed plugin has no built-in service address", string.IsNullOrEmpty(endpoint.Text));
            Check("cloud setup requires explicit opt-in", !Toggle("自动备份白板到云端").IsOn && !Toggle("同步个人书写和外观偏好").IsOn);
            var host = new CloudSyncHost(services);
            using (host)
            {
                var portable = JsonDocument.Parse(host.ExportPreferences());
                Check("preferences exclude credentials device paths and rosters", portable.RootElement.EnumerateObject().All(property =>
                    new[] { "appearance", "canvas", "gesture", "inkToShape", "behavior" }.Contains(property.Name)));
                bool rejected = false;
                try { host.ImportPreferences("{\"ai\":{\"endpoint\":\"blocked\"}}"); }
                catch (InvalidDataException) { rejected = true; }
                Check("import rejects sensitive settings groups", rejected);
            }
            if (testConnection is not null)
            {
                endpoint.Text = testConnection.RootElement.GetProperty("serviceUrl").GetString();
                Descendants(root).OfType<TextBox>().Single(box => box.Header?.ToString() == "账号").Text = testConnection.RootElement.GetProperty("email").GetString();
                Descendants(root).OfType<PasswordBox>().Single(box => box.Header?.ToString() == "密码").Password = testConnection.RootElement.GetProperty("password").GetString();
                Invoke(Button("登录 / 使用邀请码注册"));
                await Until(() => StatusStarts("已登录"));
                Check("native settings sign in over HTTPS", Toggle("自动备份白板到云端").IsEnabled);
                var stroke = new InkStroke(new StrokeAttributes()); stroke.AddPoint(40, 40); stroke.AddPoint(240, 140); stroke.Complete();
                services.Board.Current.Document.Add(stroke);
                Toggle("同步个人书写和外观偏好").IsOn = true;
                Invoke(Button("立即同步"));
                await Until(() => StatusStarts("同步完成"));
                Check("personal preferences sync independently without saving boards", !Directory.Exists(services.Settings.Archive.DefaultDirectory)
                    || Directory.GetFiles(services.Settings.Archive.DefaultDirectory, "*.icink", SearchOption.AllDirectories).Length == 0);
                Toggle("自动备份白板到云端").IsOn = true;
                await Until(() => Directory.Exists(services.Settings.Archive.DefaultDirectory)
                    && Directory.GetFiles(services.Settings.Archive.DefaultDirectory, "*.icink", SearchOption.AllDirectories).Length > 0 && StatusStarts("同步完成"));
                Check("automatic cloud sync saves an editable local board", Directory.GetFiles(services.Settings.Archive.DefaultDirectory, "*.icink", SearchOption.AllDirectories).Length > 0);
                Invoke(Button("查看云端文稿"));
                await Until(() => Descendants(root).OfType<SettingsRow>().Any());
                Check("cloud files are listed in native settings controls", Descendants(root).OfType<SettingsRow>().Any(row => row.Title.EndsWith(".icink")));
                Invoke(Descendants(root).OfType<Button>().First(button => button.Content?.ToString() == "恢复副本"));
                await Until(() => StatusStarts("已恢复副本"));
                string downloaded = Directory.GetFiles(Path.Combine(services.Settings.Archive.DefaultDirectory, "CloudDownloads"), "*.icink").Single();
                var restored = new Features.Board.BoardService();
                await restored.LoadBoardAsync(downloaded);
                Check("restored board retains editable ink", restored.Current.Document.Count == 1);
                foreach (var page in restored.Pages) page.Dispose();
                string state = File.ReadAllText(Path.Combine(services.Store.Directory, "PluginData", "inkcanvas.cloud-sync", "sync.json"));
                Check("plugin JSON contains no password or access tokens", !state.Contains(testConnection.RootElement.GetProperty("password").GetString())
                    && !state.Contains("access_token") && !state.Contains("refresh_token"));
                Toggle("自动备份白板到云端").IsOn = false;
                Invoke(Button("注销当前设备"));
                await Until(() => StatusStarts("已注销"));
                Check("logout disables cloud uploads", !Toggle("自动备份白板到云端").IsOn && !Toggle("自动备份白板到云端").IsEnabled);
            }
            Button Button(string label) => Descendants(root).OfType<Button>().Single(button => AutomationProperties.GetName(button) == label);
            ToggleSwitch Toggle(string header) => Descendants(root).OfType<ToggleSwitch>().Single(toggle => toggle.Header?.ToString() == header);
            bool StatusStarts(string text) => Descendants(root).OfType<TextBlock>().Any(block => block.Text.StartsWith(text, StringComparison.Ordinal));
        }
        catch (Exception error) { checks.Add(new { check = "cloud sync regression exception", passed = false, error = error.GetType().Name }); }
        finally
        {
            window?.Close();
            await File.WriteAllTextAsync(Path.Combine(directory, "cloud-sync.json"), JsonSerializer.Serialize(checks, new JsonSerializerOptions { WriteIndented = true }));
            shell.Dispose(); Application.Current.Exit();
        }
        void Check(string check, bool passed) => checks.Add(new { check, passed });
    }

    private static X509Certificate2 InstallLoopbackDiagnosticClient(ICloudPresentationService module, string serviceUrl, string caFile,
        out LoopbackAccessFixture accessFixture)
    {
        // The loopback fixture supplies a CA that only lives for this test. Production
        // CloudSync continues to use the operating system's normal HTTPS trust policy.
        if (!Uri.TryCreate(serviceUrl, UriKind.Absolute, out var address) || address.Scheme != Uri.UriSchemeHttps
            || !IPAddress.TryParse(address.Host, out var ip) || !ip.Equals(IPAddress.Loopback))
            throw new InvalidOperationException("The cloud diagnostic CA is restricted to a loopback HTTPS fixture.");
        var authority = X509Certificate2.CreateFromPem(File.ReadAllText(caFile));
        try
        {
            var field = module.GetType().GetField("_api", BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new InvalidOperationException("Cloud diagnostic could not locate the native client.");
            using var original = (HttpClient)field.GetValue(module);
            accessFixture = new LoopbackAccessFixture(LoopbackHandler(authority));
            field.SetValue(module, new HttpClient(accessFixture) { Timeout = TimeSpan.FromSeconds(20) });
            return authority;
        }
        catch { authority.Dispose(); throw; }
    }

    private static SocketsHttpHandler LoopbackHandler(X509Certificate2 authority) => new()
    {
        AllowAutoRedirect = false, UseProxy = false,
        SslOptions = new SslClientAuthenticationOptions
        {
            CertificateChainPolicy = new X509ChainPolicy
            {
                TrustMode = X509ChainTrustMode.CustomRootTrust,
                CustomTrustStore = { authority },
                DisableCertificateDownloads = true,
                RevocationMode = X509RevocationMode.NoCheck,
            },
        },
    };

    private static async Task CheckPublicationShutdownAsync(AppServices services, ShellController shell, SettingsWindow settings, ICloudPresentationService module,
        JsonElement fixture, X509Certificate2 authority, Action<string, bool> check)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(24));
        var token = deadline.Token;
        var endpoint = new Uri(fixture.GetProperty("serviceUrl").GetString().TrimEnd('/') + "/");
        using var peer = new HttpClient(LoopbackHandler(authority)) { BaseAddress = endpoint, Timeout = TimeSpan.FromSeconds(6) };
        var credentials = new { email = fixture.GetProperty("email").GetString(), password = fixture.GetProperty("password").GetString() };
        const BindingFlags privateFields = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = module.GetType();
        var native = (HttpClient)type.GetField("_api", privateFields)!.GetValue(module);
        using var nativeLogin = await native.PostAsJsonAsync(new Uri(endpoint, "v1/auth/login"), credentials, token);
        nativeLogin.EnsureSuccessStatusCode();
        using var lease = JsonDocument.Parse(await nativeLogin.Content.ReadAsByteArrayAsync(token));
        var account = lease.RootElement;
        var state = type.GetField("_state", privateFields)!.GetValue(module);
        state.GetType().GetProperty("ServiceUrl")!.SetValue(state, endpoint.AbsoluteUri);
        state.GetType().GetProperty("UserId")!.SetValue(state, account.GetProperty("user").GetProperty("id").GetString());
        type.GetField("_accessToken", privateFields)!.SetValue(module, account.GetProperty("access_token").GetString());
        type.GetField("_accessUntil", privateFields)!.SetValue(module, DateTimeOffset.UtcNow.AddSeconds(account.GetProperty("expires_in").GetInt32()));

        using var peerLogin = await peer.PostAsJsonAsync("v1/auth/login", credentials, token);
        peerLogin.EnsureSuccessStatusCode();
        using var peerLease = JsonDocument.Parse(await peerLogin.Content.ReadAsByteArrayAsync(token));
        peer.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", peerLease.RootElement.GetProperty("access_token").GetString());
        using var remote = await peer.PostAsJsonAsync("v1/presentations", new { kind = "lab", title = "Independent test publication" }, token);
        remote.EnsureSuccessStatusCode();
        using var remoteRoom = JsonDocument.Parse(await remote.Content.ReadAsByteArrayAsync(token));
        string other = remoteRoom.RootElement.GetProperty("id").GetString();
        var jpeg = await CreateDiagnosticJpegAsync(token);
        var frame = new ExperimentFrame(1, 1, "Synthetic samples", true, "Time", "s", [0, .25], [new("X", "m/s²", [4, -2])]);
        Window station = null;
        try
        {
            var first = module.OpenPresentationConnection();
            var initial = await PublishAsync(first);
            check("an independent peer sees both frames before account invalidation", await CanReadAsync(initial.Lab.Id) && await CanReadAsync(initial.Screen.Id));
            var change = (Task)type.GetMethod("InvalidatePresentationAccount", privateFields)!.Invoke(module, null);
            await change.WaitAsync(token);
            check("account invalidation removes only its own presentations", first.AccountLifetime.IsCancellationRequested
                && !await CanReadAsync(initial.Lab.Id) && !await CanReadAsync(initial.Screen.Id) && await CanReadAsync(other));

            var current = module.OpenPresentationConnection();
            var active = await PublishAsync(current);
            check("a new account lease can publish new frames before module shutdown", await CanReadAsync(active.Lab.Id) && await CanReadAsync(active.Screen.Id));
            shell.ToggleBoard();
            await Until(() => shell.MainBoardWindow is { AvailableForPageControl: true, BusyForPageControl: false });
            station = await OpenInkCastAsync(shell);
            check("InkCast offers viewing through its ready Cloud Sync dependency", CloudWatchVisible());
            settings.Activate();
            const string cloudId = "inkcanvas.cloud-sync";
            string toggleName = Loc.T("modules.other.cloudSync.module.name") + Loc.T("settings.extensions.moduleSuffix");
            await Until(() => CloudToggle() is { IsLoaded: true, IsEnabled: true, IsOn: true });
            ToggleCloud(CloudToggle());
            check("the Plugins switch persists the Cloud Sync opt-out", services.ExtensionStore.Load().DisabledModules.Contains(cloudId));
            check("the Plugins switch withdraws the cloud connection immediately", current.AccountLifetime.IsCancellationRequested
                && services.Modules.GetExport<ICloudPresentationService>() is null);
            bool cleared = false;
            for (int probe = 0; probe < 25; probe++)
            {
                if (!await CanReadAsync(active.Lab.Id) && !await CanReadAsync(active.Screen.Id)) { cleared = true; break; }
                await Task.Delay(120, token);
            }
            check("module shutdown removes both outgoing frames before the idle limit", cleared && await CanReadAsync(other));
            station.Activate();
            await Until(() => !CloudWatchVisible());
            Field<ComboBox>(station, "_addresses").SelectedItem = IPAddress.Loopback.ToString();
            Button receiveScreen = Field<List<Button>>(station, "_commands").Single(button =>
                Equals(button.Content, Loc.T("app.presentation.screenReceive")));
            Invoke(receiveScreen);
            var ticket = Field<TextBlock>(station, "_pairingText");
            await Until(() => ticket.Text.StartsWith("INKCAST2|screen|127.0.0.1|", StringComparison.Ordinal));
            check("InkCast can start local pairing with the optional cloud dependency disabled", true);
            Invoke(Field<Button>(station, "_stop"));
            await Until(() => ticket.Text.Length == 0);

            settings.Activate();
            await Until(() => CloudToggle() is { IsLoaded: true, IsEnabled: true, IsOn: false });
            ToggleCloud(CloudToggle());
            check("the Plugins switch enables a new cloud service without restarting",
                services.Modules.GetExport<ICloudPresentationService>() is { } replacement && !ReferenceEquals(module, replacement)
                && !services.ExtensionStore.Load().DisabledModules.Contains(cloudId)
                && current.AccountLifetime.IsCancellationRequested);
            station.Activate();
            await Until(CloudWatchVisible);
            check("the existing InkCast window finds a new ready optional cloud dependency", true);

            ToggleSwitch CloudToggle() => Descendants(settings.Content).OfType<ToggleSwitch>()
                .SingleOrDefault(toggle => AutomationProperties.GetName(toggle) == toggleName);
            static void ToggleCloud(ToggleSwitch toggle) =>
                ((IToggleProvider)new ToggleSwitchAutomationPeer(toggle).GetPattern(PatternInterface.Toggle)).Toggle();
            bool CloudWatchVisible()
            {
                var watch = Field<List<Button>>(station, "_commands").Single(button =>
                    Equals(button.Content, Loc.T("app.presentation.cloudWatch")));
                for (DependencyObject element = watch; element is not null; element = VisualTreeHelper.GetParent(element))
                    if (element is UIElement { Visibility: Visibility.Collapsed }) return false;
                return true;
            }
        }
        finally
        {
            station?.Close();
            using var stop = await peer.PostAsJsonAsync($"v1/presentations/{other}/stop", new { }, token);
        }

        async Task<(CloudPresentation Lab, CloudPresentation Screen)> PublishAsync(ICloudPresentationConnection connection)
        {
            var lab = await connection.StartAsync("lab", "Synthetic lab", token);
            var screen = await connection.StartAsync("screen", "Synthetic screen", token);
            await connection.PublishAsync(lab, new(1, Experiment: frame), token);
            await connection.PublishAsync(screen, new(1, Jpeg: jpeg), token);
            return (lab, screen);
        }

        async Task<bool> CanReadAsync(string id)
        {
            using var response = await peer.GetAsync($"v1/presentations/{id}/frame", token);
            if (response.StatusCode == HttpStatusCode.NotFound) return false;
            response.EnsureSuccessStatusCode();
            return true;
        }
    }

    private static async Task<byte[]> CreateDiagnosticJpegAsync(CancellationToken token)
    {
        using var target = new Microsoft.Graphics.Canvas.CanvasRenderTarget(Microsoft.Graphics.Canvas.CanvasDevice.GetSharedDevice(), 360, 240, 96);
        using (var draw = target.CreateDrawingSession()) draw.Clear(Microsoft.UI.Colors.SteelBlue);
        using var memory = new Windows.Storage.Streams.InMemoryRandomAccessStream();
        await target.SaveAsync(memory, Microsoft.Graphics.Canvas.CanvasBitmapFileFormat.Jpeg).AsTask(token);
        using var reader = new Windows.Storage.Streams.DataReader(memory.GetInputStreamAt(0));
        var jpeg = new byte[checked((int)memory.Size)];
        await reader.LoadAsync((uint)jpeg.Length).AsTask(token);
        reader.ReadBytes(jpeg);
        return jpeg;
    }

    private static async Task CheckPresentationsAsync(ShellController shell, ICloudPresentationConnection publisher,
        ICloudPresentationConnection viewer, LoopbackAccessFixture accessFixture, Action<string, bool> check)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = limit.Token;
        var lab = await publisher.StartAsync("lab", "Pendulum", token);
        var screen = await publisher.StartAsync("screen", "Screen", token);
        bool screenStopped = false;
        try
        {
            var rooms = await viewer.ListAsync(token);
            check("the second connection can list both presentations", rooms.Any(room => room.Id == lab.Id) && rooms.Any(room => room.Id == screen.Id));
            var reading = await viewer.ReceiveAsync(lab, 0, token);
            check("an empty presentation has not captured data", reading is { Revision: 0, Jpeg: null, Experiment: null });
            var frame = new ExperimentFrame(1, 1, "Pendulum", true, "Time", "s", [0, .25], [new("X", "m/s²", [4, -2])]);
            await publisher.PublishAsync(lab, new(1, Experiment: frame), token);
            reading = await viewer.ReceiveAsync(lab, 0, token);
            check("native cloud viewer decodes experiment metadata and samples", reading?.Experiment?.Channels[0].Unit == "m/s²" &&
                reading.Experiment.Channels[0].Values[1] == -2);
            var unchanged = await viewer.ReceiveAsync(lab, 1, token);
            check("polling an unchanged presentation returns its revision only", unchanged is { Revision: 1, Jpeg: null, Experiment: null });
            byte[] jpeg = await CreateDiagnosticJpegAsync(token);
            await publisher.PublishAsync(screen, new(1, Jpeg: jpeg), token);
            check("native cloud screen preserves the published JPEG", (await viewer.ReceiveAsync(screen, 0, token)).Jpeg.AsSpan().SequenceEqual(jpeg));

            shell.ToggleBoard();
            await Until(() => shell.MainBoardWindow is { AvailableForPageControl: true, BusyForPageControl: false });
            var labWindows = await WatchAsync(shell, lab, "ExperimentPresentationWindow");
            check("the native cloud chart displays the shared experiment", Field<TextBlock>(labWindows.Viewer, "_heading").Text == frame.Title);
            int count = shell.Services.Board.CurrentImages.Count;
            Invoke(Field<Button>(labWindows.Viewer, "_insert"));
            await Until(() => shell.Services.Board.CurrentImages.Count == count + 1);
            check("the cloud chart inserts directly on the current whiteboard", shell.Services.Board.CurrentImages.Last().ContentType == "image/png");
            Invoke(Field<Button>(labWindows.Viewer, "_viewData"));
            await Until(() => Field<ScrollViewer>(labWindows.Viewer, "_samples").Content is Grid);
            accessFixture.DeniedId = lab.Id;
            await Until(() => Field<TextBlock>(labWindows.Viewer, "_status").Text == Loc.T("app.presentation.accessLost"));
            check("the cloud chart drops its data and disables export on HTTP 403", Field<ExperimentFrame>(labWindows.Viewer, "_shown") is null
                && Field<ScrollViewer>(labWindows.Viewer, "_samples").Content is null && !Field<Button>(labWindows.Viewer, "_exportCsv").IsEnabled);
            labWindows.Station.Close();
            await Until(() => !shell.OpenWindows.Contains(labWindows.Viewer));
            accessFixture.DeniedId = null;

            var screenWindows = await WatchAsync(shell, screen, "InkCastPresentationWindow");
            await Until(() => Field<Image>(screenWindows.Viewer, "_image").Source is not null);
            check("the native cloud screen renders the received JPEG", Field<object>(screenWindows.Viewer, "_frame") is not null);
            await publisher.StopAsync(screen, token);
            screenStopped = true;
            await Until(() => Field<TextBlock>(screenWindows.Viewer, "_status").Text == Loc.T("app.presentation.ended"));
            check("the receiver clears its screen when the remote publisher stops", Field<Image>(screenWindows.Viewer, "_image").Source is null
                && !Field<Button>(screenWindows.Viewer, "_insert").IsEnabled);
            screenWindows.Station.Close();
        }
        finally
        {
            await publisher.StopAsync(lab, token);
            if (!screenStopped) await publisher.StopAsync(screen, token);
        }
        check("stopping publication removes both sessions and their frames", (await viewer.ListAsync(token)).All(room => room.Id != lab.Id && room.Id != screen.Id)
            && await viewer.ReceiveAsync(lab, 1, token) is null && await viewer.ReceiveAsync(screen, 1, token) is null);
    }

    private static async Task<Window> OpenInkCastAsync(ShellController shell)
    {
        await shell.ExecuteExtensionCommandAsync(shell.ExtensionCommands.Single(command =>
            command.PluginId == "inkcanvas.inkcast" && command.CommandId == "open"));
        await Until(() => shell.OpenWindows.Any(window => window.GetType().Name == "InkCastWindow" && window.Content is FrameworkElement { ActualWidth: > 0 }));
        return shell.OpenWindows.Single(window => window.GetType().Name == "InkCastWindow");
    }

    private static async Task<(Window Station, Window Viewer)> WatchAsync(ShellController shell, CloudPresentation session, string viewerType)
    {
        var station = await OpenInkCastAsync(shell);
        string watch = Loc.T("app.presentation.cloudWatch");
        Invoke(Field<List<Button>>(station, "_commands").Single(button => Equals(button.Content, watch)));
        ComboBox choices = null;
        Button confirm = null;
        await Until(() =>
        {
            var children = VisualTreeHelper.GetOpenPopupsForXamlRoot(((FrameworkElement)station.Content).XamlRoot)
                .SelectMany(popup => Descendants(popup.Child)).ToArray();
            choices = children.OfType<ComboBox>().FirstOrDefault();
            confirm = children.OfType<Button>().FirstOrDefault(button => Equals(button.Content, watch));
            return choices?.Items.Count > 0 && confirm is not null;
        });
        choices.SelectedItem = choices.Items.OfType<CloudPresentation>().Single(item => item.Id == session.Id);
        Invoke(confirm);
        await Until(() => shell.OpenWindows.Any(window => window.GetType().Name == viewerType && window.Content is FrameworkElement { ActualWidth: > 0 }));
        return (station, shell.OpenWindows.Single(window => window.GetType().Name == viewerType));
    }

    private static T Field<T>(Window window, string name) =>
        (T)window.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window);

    private sealed class LoopbackAccessFixture(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        public volatile string DeniedId;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (DeniedId is { } id && request.Method == HttpMethod.Get && request.RequestUri is { IsLoopback: true } uri
                && uri.AbsolutePath == $"/v1/presentations/{id}/frame")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden));
            return base.SendAsync(request, cancellationToken);
        }
    }
    private static async Task Until(Func<bool> condition)
    {
        for (int attempt = 0; attempt < 1500; attempt++) { if (condition()) return; await Task.Delay(40); }
        throw new TimeoutException();
    }
    private static void Invoke(Button button) => ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            foreach (var child in Descendants(VisualTreeHelper.GetChild(root, index))) yield return child;
    }
}
