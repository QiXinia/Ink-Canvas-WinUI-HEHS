using System.Buffers.Text;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using InkCanvas.App.Services;
using InkCanvas.App.Views;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Localization;
using InkCanvas.Host.Contracts;
using InkCanvas.Ink;
using InkCanvas.Platform.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace InkCanvas.App.Diagnostics;

/// <summary>Exercise the installed module, pairing window and main board on loopback.</summary>
internal static class InkCastRegression
{
    public static async Task Run(string directory)
    {
        directory = Path.GetFullPath(directory);
        Directory.CreateDirectory(directory);
        var checks = new List<string>();
        using var services = new AppServices(Path.Combine(directory, "settings-" + Guid.NewGuid().ToString("N")));
        services.Settings.Startup.IsAutoUpdate = false;
        services.Settings.PowerPoint.PowerPointSupport = false;
        services.Settings.Archive.SaveOnExit = false;
        services.Settings.Archive.DefaultDirectory = Path.Combine(directory, "archives");
        services.Settings.Archive.AutomaticDirectory = Path.Combine(directory, "automatic");
        services.Settings.Automation.MinimumAutomationStrokeNumber = int.MaxValue;
        using var shell = new ShellController(services);
        string error = null;
        string checkpoint = "show main board";
        shell.Start();
        try
        {
            var host = (IBoardPageControlHost)shell.CanvasToolsTestHost;
            Check(host.CaptureBoardNavigation() is null, "desktop is ineligible");
            shell.ToggleBoard();
            await Until(() => shell.MainBoardWindow is { AvailableForPageControl: true, BusyForPageControl: false });
            var board = services.Board;
            Check(board.PageCount == 1 && board.InsertPageAfterCurrent(), "create two local pages");
            checkpoint = "wait for page activation";
            await Until(() => shell.MainBoardWindow is { AvailableForPageControl: true, BusyForPageControl: false });
            var handle = host.CaptureBoardNavigation();
            Check(handle?.Invoke(0) is { Index: 2, Count: 2, Busy: false }, "read main board without movement");
            Check(handle(2) is null && board.CurrentIndex == 1, "no arbitrary jumps");
            var command = shell.ExtensionCommands.Single(c => c.PluginId == "inkcanvas.inkcast" && c.CommandId == "open");
            var boardWindow = shell.MainBoardWindow;
            var more = BoardWindowRegression.Descendants(boardWindow.Content).OfType<Button>()
                .First(button => AutomationProperties.GetName(button) == Loc.T("board.toolbar.more"));
            Invoke(more);
            checkpoint = "open board tools";
            await Until(() => boardWindow.ToolPanels.SingleOrDefault()?.Content is FrameworkElement { ActualWidth: > 0, ActualHeight: > 0 });
            var menu = (FrameworkElement)boardWindow.ToolPanels.Single().Content;
            var insert = BoardWindowRegression.Descendants(menu).OfType<Button>()
                .Single(button => AutomationProperties.GetName(button) == command.Title);
            Check(insert.IsEnabled && insert.ActualWidth > 0 && insert.ActualHeight > 0, "insert action visible in board menu");
            await BoardWindowRegression.SaveVisual(menu, Path.Combine(directory, "insert.png"));
            checkpoint = "open pairing window";
            Invoke(insert);
            await Until(() => shell.OpenWindows.Any(w => w.GetType().Name == "InkCastWindow"));
            Check(!boardWindow.ToolPanels.Any(), "insert action dismisses the board menu");
            var window = shell.OpenWindows.Single(w => w.GetType().Name == "InkCastWindow");
            await Until(() => window.Content is FrameworkElement { ActualWidth: > 0, ActualHeight: > 0 });
            checkpoint = "pair and navigate on loopback";
            var address = Field<ComboBox>("_addresses");
            address.SelectedItem = IPAddress.Loopback.ToString();
            Check(address.SelectedItem as string == IPAddress.Loopback.ToString(), "only use loopback");
            var start = Field<List<Button>>("_commands").Single(b => b.Content as string == Loc.T("app.inkCast.pages"));
            var code = Field<TextBlock>("_pairingText");
            Invoke(start);
            await Until(() => code.Text.Length > 0);
            var parts = code.Text.Split('|');
            Check(parts.Length == 7 && parts[1] == "pages" && parts[2] == IPAddress.Loopback.ToString(), "dedicated ticket");
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, int.Parse(parts[3]), limit.Token);
            await using var stream = new SslStream(client.GetStream());
            using var anchor = X509CertificateLoader.LoadCertificate(Base64Url.DecodeFromChars(parts[6]));
            await stream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = IPAddress.Loopback.ToString(),
                CertificateChainPolicy = new X509ChainPolicy
                {
                    TrustMode = X509ChainTrustMode.CustomRootTrust, CustomTrustStore = { anchor },
                    DisableCertificateDownloads = true, RevocationMode = X509RevocationMode.Offline
                }
            }, limit.Token);
            using var read = new StreamReader(stream, Encoding.ASCII, false, 128, leaveOpen: true);
            await Write("{\"Version\":2,\"Type\":\"pair\",\"Mode\":\"pages\",\"Token\":\"" + parts[5] + "\"}");
            Array.Clear(parts);
            using var check = JsonDocument.Parse(await read.ReadLineAsync(limit.Token));
            var allow = Field<Button>("_allow");
            await Until(() => allow.Visibility == Visibility.Visible);
            Check(code.Text == "" && Field<Image>("_qr").Source is null &&
                check.RootElement.GetProperty("Number").GetString() == Field<TextBlock>("_number").Text &&
                (string)allow.Content == Loc.T("app.inkCast.pageApprove"), "ticket removed and approval scoped to page turns");
            Invoke(allow);
            Check(await read.ReadLineAsync(limit.Token) == "{\"Version\":2,\"Type\":\"ready\"}", "approved connection");
            await Step(0, 2);
            await Step(1, 2);
            Check(board.PageCount == 2, "last page never adds a sheet");
            await Step(-1, 1);
            await Step(-1, 1);
            var controller = board.Current;
            controller.Tool = InkTool.Pen;
            var pointer = new OverlayPointer(9902, 80, 90, .5f, 0, 0, OverlayPointerKind.Mouse, 0);
            controller.OnPointerDown(pointer);
            try { await Step(1, 1, busy: true); }
            finally { controller.OnPointerUp(pointer with { X = 136, Y = 112 }); }
            await Step(1, 2);
            Check(controller.Document.Count == 1 && board.Current.Document.Count == 0, "gesture stays on its own page");
            await BoardWindowRegression.SaveVisual((FrameworkElement)window.Content, Path.Combine(directory, "remote.png"));
            Check(board.InsertPageAfterCurrent() && handle(0) is null, "page list change revokes old handle");
            await Until(() => start.IsEnabled);
            Check(Field<TextBlock>("_status").Text == Loc.T("app.inkCast.pageEnded"), "remote disconnected on board change");
            try { Check(await read.ReadLineAsync(limit.Token) is null, "transport closed"); }
            catch (IOException) { checks.Add("transport closed"); }
            window.Close();
            checkpoint = "revoke page-control handle";
            var late = host.CaptureBoardNavigation();
            Check(late?.Invoke(0) is not null, "new capture allowed on current board");
            shell.ToggleBoard();
            await Until(() => !services.BoardModeActive);
            Check(late(0) is null && host.CaptureBoardNavigation() is null, "annotation revokes active handle");
            shell.ToggleBoard();
            await Until(() => services.BoardModeActive);
            Check(late(0) is null && host.CaptureBoardNavigation() is not null, "cached window never revives old pairing");

            T Field<T>(string name) =>
                (T)window.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window);
            async Task Write(string frame) => await stream.WriteAsync(Encoding.ASCII.GetBytes(frame + "\n"), limit.Token);
            async Task Step(int step, int expected, bool busy = false)
            {
                await Task.Delay(265, limit.Token);
                await Write("{\"Version\":2,\"Type\":\"page\",\"Step\":" + step + "}");
                using var data = JsonDocument.Parse(await read.ReadLineAsync(limit.Token));
                var reply = data.RootElement;
                Check(reply.GetProperty("Index").GetInt32() == expected && reply.GetProperty("Count").GetInt32() == 2 &&
                    reply.GetProperty("Busy").GetBoolean() == busy && board.CurrentIndex == expected - 1,
                    $"step {step} to {expected} busy={busy}");
            }
        }
        catch (Exception failure)
        {
            // Avoid logging content from a pairing field, TLS reader or raw frame.
            error = failure.GetType().Name + " during " + checkpoint + " after " + checks.Count + " checks";
            Environment.ExitCode = 1;
        }
        finally
        {
            foreach (var board in shell.OpenWindows.OfType<BoardWindow>().ToArray()) await board.CloseWithArchiveAsync();
            await File.WriteAllTextAsync(Path.Combine(directory, "inkcast.json"),
                JsonSerializer.Serialize(new { passed = error is null, error, checks }, new JsonSerializerOptions { WriteIndented = true }));
            shell.Dispose();
            Application.Current.Exit();
        }

        void Check(bool condition, string title)
        {
            if (!condition)
            {
                checkpoint = title;
                throw new InvalidOperationException(title);
            }
            checks.Add(title);
        }
    }

    private static void Invoke(Button button) =>
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();

    private static async Task Until(Func<bool> condition)
    {
        for (int i = 0; i < 120; i++)
        {
            if (condition()) return;
            await Task.Delay(50);
        }
        throw new TimeoutException();
    }
}
