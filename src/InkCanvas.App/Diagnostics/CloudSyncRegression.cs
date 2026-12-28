using System.Net;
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
                using var authority = InstallLoopbackDiagnosticClient(presentations, serviceUrl, caPath.GetString());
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
                await CheckPresentationsAsync(publisher, viewer, Check);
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

    private static X509Certificate2 InstallLoopbackDiagnosticClient(ICloudPresentationService module, string serviceUrl, string caFile)
    {
        // The loopback fixture supplies a CA that only lives for this test. Production
        // CloudSync continues to use the operating system's normal HTTPS trust policy.
        if (!Uri.TryCreate(serviceUrl, UriKind.Absolute, out var address) || address.Scheme != Uri.UriSchemeHttps
            || !IPAddress.TryParse(address.Host, out var ip) || !ip.Equals(IPAddress.Loopback))
            throw new InvalidOperationException("The cloud diagnostic CA is restricted to a loopback HTTPS fixture.");
        var authority = X509Certificate2.CreateFromPem(File.ReadAllText(caFile));
        try
        {
            var handler = new SocketsHttpHandler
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
            var field = module.GetType().GetField("_api", BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new InvalidOperationException("Cloud diagnostic could not locate the native client.");
            using var original = (HttpClient)field.GetValue(module);
            field.SetValue(module, new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) });
            return authority;
        }
        catch { authority.Dispose(); throw; }
    }

    private static async Task CheckPresentationsAsync(ICloudPresentationConnection publisher, ICloudPresentationConnection viewer,
        Action<string, bool> check)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = limit.Token;
        var lab = await publisher.StartAsync("lab", "Pendulum", token);
        var screen = await publisher.StartAsync("screen", "Screen", token);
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
            using var target = new Microsoft.Graphics.Canvas.CanvasRenderTarget(Microsoft.Graphics.Canvas.CanvasDevice.GetSharedDevice(), 360, 240, 96);
            using (var draw = target.CreateDrawingSession()) draw.Clear(Microsoft.UI.Colors.SteelBlue);
            using var memory = new Windows.Storage.Streams.InMemoryRandomAccessStream();
            await target.SaveAsync(memory, Microsoft.Graphics.Canvas.CanvasBitmapFileFormat.Jpeg).AsTask(token);
            using var reader = new Windows.Storage.Streams.DataReader(memory.GetInputStreamAt(0));
            var jpeg = new byte[checked((int)memory.Size)];
            await reader.LoadAsync((uint)jpeg.Length).AsTask(token);
            reader.ReadBytes(jpeg);
            await publisher.PublishAsync(screen, new(1, Jpeg: jpeg), token);
            check("native cloud screen preserves the published JPEG", (await viewer.ReceiveAsync(screen, 0, token)).Jpeg.AsSpan().SequenceEqual(jpeg));
        }
        finally
        {
            await publisher.StopAsync(lab, token);
            await publisher.StopAsync(screen, token);
        }
        check("stopping publication removes both sessions and their frames", (await viewer.ListAsync(token)).All(room => room.Id != lab.Id && room.Id != screen.Id)
            && await viewer.ReceiveAsync(lab, 1, token) is null && await viewer.ReceiveAsync(screen, 1, token) is null);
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
