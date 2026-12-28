using System.Buffers.Text;
using System.Buffers.Binary;
using System.IO.Pipes;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using InkCanvas.App.Services;
using InkCanvas.App.Views;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Localization;
using InkCanvas.Core.Presentation;
using InkCanvas.Features.Board;
using InkCanvas.Host.Contracts;
using InkCanvas.Ink;
using InkCanvas.Platform.Input;
using InkCanvas.Platform.Interop;
using InkCanvas.Platform.Windows;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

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
            if (Environment.GetEnvironmentVariable("INKCANVAS_INKCAST_DEVICE_TEST") == "1")
            {
                await WaitForDeviceAsync();
                return;
            }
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

            checkpoint = "receive and annotate a transferred image";
            Invoke(insert = await ReopenInkCastMenuAsync(shell.MainBoardWindow, command.Title));
            await Until(() => shell.OpenWindows.Any(w => w.GetType().Name == "InkCastWindow"));
            var station = shell.OpenWindows.Single(w => w.GetType().Name == "InkCastWindow");
            await CheckPresentationAsync(station, shell, directory, Check, live: false);
            checkpoint = "freeze a live camera frame";
            var cameraAction = await ReopenInkCastMenuAsync(shell.MainBoardWindow, command.Title);
            Invoke(cameraAction);
            await Until(() => shell.OpenWindows.Any(w => w.GetType().Name == "InkCastWindow"));
            station = shell.OpenWindows.Single(w => w.GetType().Name == "InkCastWindow");
            await CheckPresentationAsync(station, shell, directory, Check, live: true);

            checkpoint = "receive a mobile screen";
            station = await OpenStationAsync();
            await CheckPresentationAsync(station, shell, directory, Check, live: true, screen: true);
            checkpoint = "receive and freeze experiment data";
            station = await OpenStationAsync();
            await CheckExperimentAsync(station, shell, directory, Check);
            checkpoint = "reopen portable board experiment chart";
            await CheckBoardExperimentChartAsync(shell, directory, Check, step => checkpoint = "offline chart " + step);
            checkpoint = "project the current whiteboard";
            station = await OpenStationAsync();
            await CheckProjectionAsync(station, shell, Check);

            async Task<Window> OpenStationAsync()
            {
                Invoke(await ReopenInkCastMenuAsync(shell.MainBoardWindow, command.Title));
                await Until(() => shell.OpenWindows.Any(w => w.GetType().Name == "InkCastWindow" && ((FrameworkElement)w.Content).ActualWidth > 0));
                var station = shell.OpenWindows.Single(w => w.GetType().Name == "InkCastWindow");
                FieldOf<ComboBox>(station, "_addresses").SelectedItem = IPAddress.Loopback.ToString();
                return station;
            }

            async Task WaitForDeviceAsync()
            {
                var station = await OpenStationAsync();
                using var lifetime = new CancellationTokenSource(TimeSpan.FromMinutes(30));
                station.Closed += (_, _) => lifetime.Cancel();
                string videoMode = Environment.GetEnvironmentVariable(InkCastVideoFixture.Variable);
                using var video = videoMode is "screen" or "project" ? new InkCastVideoFixture(shell, station, videoMode) : null;
                string lastTransfer = null;
                try
                {
                    while (true)
                    {
                        // Test device automation can pass the current user's one-time ticket in memory.
                        // Keep the real listener, session verification and approval controls unchanged.
                        await using var pipe = new NamedPipeServerStream("InkCanvas-device-test-" + Environment.ProcessId,
                            PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                        await pipe.WaitForConnectionAsync(lifetime.Token);
                        using var query = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
                        query.CancelAfter(TimeSpan.FromSeconds(3));
                        try
                        {
                            string request = await ReadLineAsync(pipe, query.Token);
                            string answer = "";
                            if (video is not null && (request is "video-status" or "video-advance"))
                                answer = video.Reply(request);
                            else if (request is "port" or "ticket" or "number")
                            {
                                string ticket = FieldOf<TextBlock>(station, "_pairingText").Text;
                                string[] parts = ticket.Split('|');
                                if (parts is ["INKCAST2", var mode, "127.0.0.1", var port, var expires, _, _] && (video is null || mode == video.Mode))
                                {
                                    if (request == "port") answer = port;
                                    if (request == "ticket" && lastTransfer != port + expires)
                                    {
                                        lastTransfer = port + expires;
                                        answer = ticket;
                                    }
                                }
                                else if (request == "number" && FieldOf<Button>(station, "_allow").Visibility == Visibility.Visible)
                                {
                                    string number = FieldOf<TextBlock>(station, "_number").Text;
                                    if (number.Length == 6 && number.All(char.IsAsciiDigit)) answer = number;
                                }
                                Array.Clear(parts);
                            }
                            var response = Encoding.ASCII.GetBytes(answer + '\n');
                            try { await pipe.WriteAsync(response, query.Token); }
                            finally { Array.Clear(response); }
                        }
                        catch (Exception failure) when (!lifetime.IsCancellationRequested && (failure is IOException or OperationCanceledException)) { }
                    }
                }
                catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            }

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

    private static async Task<Button> ReopenInkCastMenuAsync(BoardWindow window, string commandTitle)
    {
        var more = BoardWindowRegression.Descendants(window.Content).OfType<Button>()
            .First(button => AutomationProperties.GetName(button) == Loc.T("board.toolbar.more"));
        Invoke(more);
        await Until(() => window.ToolPanels.SingleOrDefault()?.Content is FrameworkElement { ActualWidth: > 0, ActualHeight: > 0 });
        return BoardWindowRegression.Descendants(window.ToolPanels.Single().Content).OfType<Button>()
            .Single(button => AutomationProperties.GetName(button) == commandTitle);
    }

    private static async Task CheckPresentationAsync(Window station, ShellController shell, string directory,
        Action<bool, string> check, bool live, bool screen = false)
    {
        using var fixture = screen ? new InkCastVideoFixture(shell, station, "screen") : null;
        static T Field<T>(Window window, string name) =>
            (T)window.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window);
        await Until(() => station.Content is FrameworkElement { ActualWidth: > 0 });
        Field<ComboBox>(station, "_addresses").SelectedItem = IPAddress.Loopback.ToString();
        var code = Field<TextBlock>(station, "_pairingText");
        var commands = Field<List<Button>>(station, "_commands");
        Invoke(commands.Single(button => Equals(button.Content, Loc.T(screen ? "app.presentation.screenReceive" : live ? "app.inkCast.live" : "app.inkCast.media"))));
        await Until(() => !string.IsNullOrEmpty(code.Text));
        string[] parts = code.Text.Split('|');
        string mode = screen ? "screen" : live ? "live" : "media";
        check(parts[1] == mode, $"{mode} uses a dedicated ticket");
        var board = shell.Services.Board;
        int countBefore = board.GetSelectionElements().Count();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, int.Parse(parts[3]), limit.Token);
        await using var stream = new SslStream(client.GetStream());
        using var certificate = X509CertificateLoader.LoadCertificate(Base64Url.DecodeFromChars(parts[6]));
        await stream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
        {
            TargetHost = IPAddress.Loopback.ToString(),
            CertificateChainPolicy = new X509ChainPolicy
            {
                TrustMode = X509ChainTrustMode.CustomRootTrust, CustomTrustStore = { certificate },
                DisableCertificateDownloads = true, RevocationMode = X509RevocationMode.Offline
            }
        }, limit.Token);
        var greeting = Encoding.ASCII.GetBytes("{\"Version\":2,\"Type\":\"pair\",\"Mode\":\"" + mode + "\",\"Token\":\"" + parts[5] + "\"}\n");
        await stream.WriteAsync(greeting, limit.Token);
        Array.Clear(parts); Array.Clear(greeting);
        using var read = new StreamReader(stream, Encoding.ASCII, false, 128, leaveOpen: true);
        check((await read.ReadLineAsync(limit.Token)).Contains("\"Type\":\"check\""), "media pairing shows verification number");
        check(!shell.OpenWindows.Any(w => w.GetType().Name == "InkCastPresentationWindow"), "no content window before approval");
        var approve = Field<Button>(station, "_allow");
        await Until(() => approve.Visibility == Visibility.Visible);
        Invoke(approve);
        check(await read.ReadLineAsync(limit.Token) == "{\"Version\":2,\"Type\":\"ready\"}", "media pairing approved");
        byte[] first = await MakeImageAsync(live, alternate: false, limit.Token);
        await SendFrameAsync(first);
        var viewer = shell.OpenWindows.Single(w => w.GetType().Name == "InkCastPresentationWindow");
        var insert = Field<Button>(viewer, "_insert");
        var surface = Field<InkCanvas.Controls.Controls.InkSurface>(viewer, "_ink");
        if (screen) await CheckFullScreenAsync(viewer, check);
        if (live)
        {
            check(!insert.IsEnabled && !surface.IsHitTestVisible, "live view disables annotation and insert before freezing");
            var firstFrame = Field<object>(viewer, "_frame");
            byte[] alternate = await MakeImageAsync(live, alternate: true, limit.Token);
            await SendFrameAsync(alternate);
            var frozenFrame = Field<object>(viewer, "_frame");
            check(!ReferenceEquals(firstFrame, frozenFrame), $"the next {mode} image replaces the live frame");
            Invoke(Field<Button>(viewer, "_freeze"));
            check(insert.IsEnabled && surface.IsHitTestVisible, "freezing enables ink and whiteboard insertion");
            await SendFrameAsync(first);
            check(ReferenceEquals(frozenFrame, Field<object>(viewer, "_frame")), "incoming frames do not move the frozen surface");
            if (fixture is not null)
            {
                using var status = JsonDocument.Parse(fixture.Reply("video-status"));
                check(status.RootElement.GetProperty("DisplayedFrames").GetInt32() == 2,
                    "screen diagnostics count only frames actually displayed by WinUI");
            }
        }
        var controller = Field<InkController>(viewer, "_controller");
        var pointer = new OverlayPointer(781, 150, 140, 0.5f, 0, 0, OverlayPointerKind.Mouse, 0);
        controller.OnPointerDown(pointer);
        controller.OnPointerMove(pointer with { X = 245, Y = 290 });
        controller.OnPointerMove(pointer with { X = 420, Y = 140 });
        controller.OnPointerUp(pointer with { X = 550, Y = 350 });
        check(controller.Document.Count == 1, "received picture accepts ink annotations");
        await BoardWindowRegression.SaveVisual((FrameworkElement)viewer.Content, Path.Combine(directory, $"{mode}-preview.png"));
        Invoke(insert);
        await Until(() => board.GetSelectionElements().Count() == countBefore + 1);
        check(board.GetSelectionElements().Count() == countBefore + 1, "annotated picture is inserted in the target board");
        check(board.CurrentImages.Last().ContentType == "image/png" &&
            !board.CurrentImages.Last().Data.AsSpan().SequenceEqual(first), "inserted image contains a rendered copy");
        if (screen) Invoke(Field<Button>(viewer, "_disconnect"));
        viewer.Close();
        if (fixture is not null)
        {
            await Until(() => VideoStatus(fixture, "PictureCleared") && !VideoStatus(fixture, "PairingOrActive"));
            check(VideoStatus(fixture, "ViewerWasClosed") && !VideoStatus(fixture, "HasPicture"),
                "screen diagnostics verify viewer and picture cleanup after stopping");
        }
        if (live)
        {
            try { check(await read.ReadLineAsync(limit.Token) is null, $"disconnect closes the {mode} transport"); }
            catch (IOException) { check(true, $"disconnect closes the {mode} transport"); }
        }
        station.Close();

        async Task SendFrameAsync(byte[] image)
        {
            byte[] name = live ? [] : "Photo.png"u8.ToArray();
            byte[] packet = new byte[7 + name.Length + image.Length];
            packet[0] = screen ? (byte)5 : live ? (byte)4 : (byte)2;
            BinaryPrimitives.WriteInt32BigEndian(packet.AsSpan(1), image.Length);
            BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(5), (ushort)name.Length);
            name.CopyTo(packet, 7);
            image.CopyTo(packet, name.Length + 7);
            await stream.WriteAsync(packet, limit.Token);
            check(await read.ReadLineAsync(limit.Token) == "{\"Version\":2,\"Type\":\"received\"}", "display acknowledged image");
        }
    }

    private static async Task CheckExperimentAsync(Window station, ShellController shell, string directory, Action<bool, string> check)
    {
        Start(station, "app.presentation.lab");
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        await using var stream = await ApproveAsync(station, "lab", check, limit.Token);
        var model = new ExperimentFrame(1, 1, "Pendulum", true, "Time", "s", [0, .13, .31, 7, 10],
        [
            new("Acceleration", "m/s²", [2, -5, 4, 3, 6]), new("Angle", "°", [45, 60, 62, 72, 90]),
            new("Rotation", "rad/s", [.2, .25, .3, .1, .15]), new("Magnetic field", "µT", [20, 21, 22, 24, 25]),
            new("Pressure", "hPa", [996, 997, 998, 999, 1000]), new("Light", "lx", [12, 24, 18, 34, 28]),
        ]);
        await SendAsync(model);
        var viewer = shell.OpenWindows.Single(window => window.GetType().Name == "ExperimentPresentationWindow");
        check(FieldOf<TextBlock>(viewer, "_heading").Text == "Pendulum", "the experiment label is shown in the native window");
        var insert = FieldOf<Button>(viewer, "_insert");
        check(insert.IsEnabled, "the displayed live chart can be inserted immediately");
        await CheckChartInputAsync(viewer, check);
        if (Environment.GetEnvironmentVariable("INKCANVAS_INKCAST_NATIVE_CHART_INPUT") == "1")
            await CheckNativeChartInputAsync(viewer, check);
        await CheckFullScreenAsync(viewer, check);
        await CheckNarrowChartAsync(viewer, check);
        var board = shell.Services.Board;
        var original = board.Current;
        int otherPage = board.CurrentIndex == 0 ? 1 : 0;
        shell.MainBoardWindow.NavigateExistingPage(otherPage);
        await Until(() => board.CurrentIndex == otherPage && !shell.MainBoardWindow.BusyForPageControl);
        check(!ReferenceEquals(original, board.Current), "the board page changed after pairing");
        int countBefore = board.CurrentImages.Count;
        Invoke(insert);
        await Until(() => board.CurrentImages.Count == countBefore + 1);
        var chart = board.CurrentImages.Last();
        check(chart.ContentType == "image/png" && chart.Data.Length > 1024, "live chart inserts as a rendered image on the current page");
        check(ExperimentChartMetadata.TryParse(chart.Metadata) is { Dataset: null, Frame.Seq: 1 } portable
            && portable.Frame.X.SequenceEqual(model.X), "received charts insert as portable metadata with only the authorized frame");
        await CheckChartColorsAsync(chart.Data, check);
        board.Current.Undo();
        check(board.CurrentImages.Count == countBefore, "one whiteboard undo removes the chart snapshot");
        board.Current.Redo();
        check(board.CurrentImages.Last().Id == chart.Id, "one whiteboard redo restores the same chart image");

        Invoke(FieldOf<Button>(viewer, "_zoomIn"));
        var range = FieldOf<TextBlock>(viewer, "_rangeReadout");
        await Until(() => range.Text != Loc.T("app.presentation.chartRange", 5, 5));
        check(FieldOf<Button>(viewer, "_resetRange").IsEnabled, "preview zoom selects a smaller horizontal range");
        Invoke(insert);
        await Until(() => board.CurrentImages.Count == countBefore + 2);
        check(board.CurrentImages.Last().Data.AsSpan().SequenceEqual(chart.Data), "zoomed preview inserts the same full-frame chart");
        board.Current.Undo();

        var data = FieldOf<Button>(viewer, "_viewData");
        Invoke(data);
        await Until(() => FieldOf<ScrollViewer>(viewer, "_samples").Content is Grid);
        var samples = (Grid)FieldOf<ScrollViewer>(viewer, "_samples").Content;
        string[] cells = ["Time (s)", "Acceleration (m/s²)", "Angle (°)", "Rotation (rad/s)", "Magnetic field (µT)", "Pressure (hPa)", "Light (lx)",
            .. Enumerable.Range(0, model.X.Length).SelectMany(index => new[] { model.X[index] }
                .Concat(model.Channels.Select(channel => channel.Values[index])).Select(value => value.ToString("R")))];
        check(samples.Children.OfType<TextBlock>().Select(cell => cell.Text).SequenceEqual(cells)
            && range.Text == Loc.T("app.presentation.chartRange", 5, 5), "the data view shows the complete frame with exact samples and units while the chart is zoomed");
        check(FieldOf<Button>(viewer, "_exportCsv").IsEnabled, "the selected data frame can be exported");
        await SendAsync(model with { Seq = 2, Running = false });
        check(FieldOf<ExperimentFrame>(viewer, "_shown").Seq == 1, "frozen experiment preserves the selected revision");
        check(FieldOf<ExperimentFrame>(viewer, "_latest").Seq == 2, "incoming experiment data updates in the background");
        Invoke(data);
        await Until(() => FieldOf<ScrollViewer>(viewer, "_samples").Content is null);
        Invoke(FieldOf<Button>(viewer, "_freeze"));
        var state = FieldOf<TextBlock>(viewer, "_status");
        await Until(() => FieldOf<ExperimentFrame>(viewer, "_shown").Seq == 2);
        check(state.Text == Loc.T("app.presentation.labPaused"), "the viewer resumes at the source's paused revision");
        for (int count = 1; count <= 6; count++)
        {
            double[] timestamps = count == 1 ? [0] : [0, 0, 0];
            var zeroDuration = model with
            {
                Seq = 2 + count, Running = true, X = timestamps,
                Channels = model.Channels.Take(count).Select(channel => channel with
                {
                    Values = timestamps.Length == 1 ? [1] : [1, 10.25, -3],
                }).ToArray(),
            };
            await SendAsync(zeroDuration);
            await Until(() => FieldOf<ExperimentFrame>(viewer, "_shown").Seq == zeroDuration.Seq);
            check(FieldOf<ExperimentFrame>(viewer, "_shown").Channels.Length == count &&
                !FieldOf<Button>(viewer, "_zoomIn").IsEnabled && state.Text == Loc.T("app.presentation.labRunning"),
                $"the resumed source renders {count} channel(s) with zero duration without a bogus zoom");
        }
        var key = viewer.GetType().GetMethod("HandlePlotKey", BindingFlags.Instance | BindingFlags.NonPublic)!;
        bool Key(Windows.System.VirtualKey value) => (bool)key.Invoke(viewer, [value])!;
        var summary = FieldOf<TextBlock>(viewer, "_summary");
        check(Key(Windows.System.VirtualKey.Home) && Key(Windows.System.VirtualKey.Right) &&
            summary.Text.Contains(Loc.T("app.presentation.chartSample", 2, 3)) &&
            summary.Text.Contains("Time 0 s") && summary.Text.Contains($"Angle {10.25:R} \u00b0"),
            "keyboard selection distinguishes samples that have the same real timestamp");
        Invoke(FieldOf<Button>(viewer, "_freeze"));
        var dense = model with
        {
            Seq = 9,
            Title = "Six sensor channels with extended labels on one mobile run",
            X = Enumerable.Range(0, 256).Select(i => i * i / 100_000d).ToArray(),
            Channels = model.Channels.Select((channel, index) => channel with
            {
                Name = $"Laboratory sample measurement {index + 1}",
                Unit = "sensor units",
                Values = Enumerable.Range(0, 256).Select(i => (index + 1) * Math.Sin(i + 1) * Math.Pow(10, index - 3)).ToArray(),
            }).ToArray(),
        };
        await SendAsync(dense);
        await Until(() => FieldOf<ExperimentFrame>(viewer, "_shown").Seq == dense.Seq);
        var viewport = FieldOf<ScrollViewer>(viewer, "_chartViewport");
        var root = (FrameworkElement)viewer.Content;
        var previousSize = viewer.AppWindow.Size;
        var scale = root.XamlRoot.RasterizationScale;
        viewer.AppWindow.Resize(new((int)(405 * scale), (int)(420 * scale)));
        check(Key(Windows.System.VirtualKey.End) && summary.Text.Contains(Loc.T("app.presentation.chartSample", 256, 256)) &&
            dense.Channels.All(channel => summary.Text.Contains($"{channel.Values[^1]:R} {channel.Unit}")),
            "high-density live selection reports the exact final sample with all six units");
        var readout = FieldOf<ScrollViewer>(viewer, "_headerViewport");
        await Until(() => root.ActualWidth < 406 && readout.ScrollableHeight > 0);
        check(viewport.ActualHeight >= 80,
            $"a long six-channel readout leaves the chart visible in a compact window ({viewport.ActualHeight:F1}, {readout.ActualHeight:F1}, {readout.ScrollableHeight:F1})");
        readout.ChangeView(null, readout.ScrollableHeight, null, disableAnimation: true);
        await Until(() => readout.VerticalOffset > 0);
        check(summary.Text.Contains(dense.Channels[^1].Name), "the compact readout scrolls to the last channel");
        viewer.AppWindow.Resize(previousSize);
        await BoardWindowRegression.SaveVisual((FrameworkElement)viewer.Content, Path.Combine(directory, "lab-preview.png"));
        Invoke(FieldOf<Button>(viewer, "_disconnect"));
        await Until(() => FieldOf<bool>(viewer, "_ended"));
        check(FieldOf<ExperimentFrame>(viewer, "_shown").Seq == 9 && FieldOf<ExperimentFrame>(viewer, "_latest") is null,
            "experiment disconnect retains only the displayed snapshot");
        try { check(await ReadLineAsync(stream, limit.Token) is null, "experiment disconnect closes the connection"); }
        catch (IOException) { check(true, "experiment disconnect closes the connection"); }
        viewer.GetType().GetMethod("StreamEnded", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(viewer, ["app.presentation.accessLost", true]);
        check(FieldOf<ExperimentFrame>(viewer, "_shown") is null && range.Text.Length == 0
            && FieldOf<TextBlock>(viewer, "_summary").Text.Length == 0 && !FieldOf<Button>(viewer, "_resetRange").IsEnabled
            && !FieldOf<Button>(viewer, "_exportCsv").IsEnabled && !insert.IsEnabled,
            "revoked access clears the chart range, sample values, and export actions");
        station.Close();
        await Until(() => !shell.OpenWindows.Contains(viewer));
        check(!shell.OpenWindows.Contains(viewer), "closing InkCast also closes its presentation viewer");

        async Task SendAsync(ExperimentFrame frame)
        {
            byte[] data = frame.Encode();
            byte[] packet = new byte[7 + data.Length];
            packet[0] = 6;
            BinaryPrimitives.WriteInt32BigEndian(packet.AsSpan(1), data.Length);
            data.CopyTo(packet, 7);
            await stream.WriteAsync(packet, limit.Token);
            check(await ReadLineAsync(stream, limit.Token) == "{\"Version\":2,\"Type\":\"received\"}", "native chart acknowledged the frame");
        }
    }

    private static async Task CheckBoardExperimentChartAsync(ShellController shell, string directory, Action<bool, string> check, Action<string> location)
    {
        var board = shell.Services.Board;
        var window = shell.MainBoardWindow;
        var originalPreview = board.CurrentImages.Last().Data;
        int pageIndex = board.CurrentIndex;
        const int pointCount = ExperimentChartMetadata.MaxDataPoints;
        var dataset = new ExperimentFrame(1, 9, "离线实验 · 六路采样", false, "时间", "s",
            Enumerable.Range(0, pointCount).Select(i => i / 256d).ToArray(),
            [
                new("角速度", "rad/s", Enumerable.Range(0, pointCount).Select(i => Math.Sin(i / 20d)).ToArray()),
                new("Temperature", "K", Enumerable.Range(0, pointCount).Select(i => 270d + i % 25).ToArray()),
                new("Pressure", "hPa", Enumerable.Range(0, pointCount).Select(i => 970d + i % 60).ToArray()),
                new("Light", "lx", Enumerable.Range(0, pointCount).Select(i => 2d * (i % 800)).ToArray()),
                new("Distance", "m", Enumerable.Range(0, pointCount).Select(i => (i % 15) / 4d).ToArray()),
                new("Magnetic field", "μT", Enumerable.Range(0, pointCount).Select(i => 19d + i % 31).ToArray()),
            ]);
        var frame = dataset with
        {
            X = dataset.X[..3],
            Channels = dataset.Channels.Select(channel => channel with { Values = channel.Values[..3] }).ToArray(),
        };
        string portable = new ExperimentChartMetadata(frame, dataset).Encode();
        var posted = new BoardImageAsset
        {
            Data = originalPreview, Metadata = portable, Name = "mobile-chart.png", Width = 290, Height = 180, Left = 7, Top = 11,
        };
        check(board.AddImage(posted), "the whiteboard accepts the shared mobile image and chart metadata");
        string archive = Path.Combine(directory, "portable-physics.icink");
        await board.SaveBoardAsync(archive);
        await board.LoadBoardAsync(archive);
        if (board.CurrentIndex != pageIndex) window.NavigateExistingPage(pageIndex);
        await Until(() => board.CurrentIndex == pageIndex && !window.BusyForPageControl);
        var image = board.CurrentImages.Single(item => item.Id == posted.Id);
        check(image.Metadata == portable && image.Data.AsSpan().SequenceEqual(originalPreview), "the native archive restores the mobile chart and its normal PNG");

        var menu = shell.ExtensionCommands.Single(command => command.PluginId == "inkcanvas.inkcast" && command.CommandId == "open-chart");
        board.Current.SelectElement(board.GetSelectionElements().Single(element => element.Id == image.Id));
        await shell.ExecuteExtensionCommandAsync(menu);
        var offline = shell.OpenWindows.Single(item => item.GetType().Name == "ExperimentPresentationWindow");
        check(FieldOf<Button>(offline, "_disconnect") is null && FieldOf<Button>(offline, "_freeze") is null && FieldOf<Button>(offline, "_share") is null,
            "the archive viewer offers only local actions and no live-session controls");
        check(FieldOf<ExperimentFrame>(offline, "_shown").X.SequenceEqual(dataset.X), "the board menu opens the complete authorized local dataset");

        var doubleTap = window.GetType().GetMethod("TryOpenExperimentChart", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var unrelated = new BoardImageAsset { Data = originalPreview, Name = "ordinary.png", Width = 50, Height = 50,
            Metadata = ExperimentChartMetadata.DatasetPrefix + "{\"unexpected\":true}" };
        board.AddImage(unrelated);
        check(Equals(doubleTap.Invoke(window, [unrelated]), false), "malformed metadata leaves an ordinary PNG with its original behavior");
        check(Equals(doubleTap.Invoke(window, [image]), true), "the image double-tap hook reopens the portable chart");
        await Until(() => !shell.OpenWindows.Contains(offline));
        offline = shell.OpenWindows.Single(item => item.GetType().Name == "ExperimentPresentationWindow");
        var keyboard = offline.GetType().GetMethod("HandlePlotKey", BindingFlags.Instance | BindingFlags.NonPublic)!;
        check(Equals(keyboard.Invoke(offline, [Windows.System.VirtualKey.End]), true) &&
            FieldOf<TextBlock>(offline, "_summary").Text.Contains(Loc.T("app.presentation.chartSample", pointCount, pointCount)) &&
            FieldOf<TextBlock>(offline, "_summary").Text.Contains($"时间 {dataset.X[^1]:R} s"),
            "the archived chart reaches the actual last sample beyond the rendering budget");

        Invoke(FieldOf<Button>(offline, "_viewData"));
        await Until(() => FieldOf<ScrollViewer>(offline, "_samples").Content is Grid);
        var cells = (Grid)FieldOf<ScrollViewer>(offline, "_samples").Content;
        check(cells.RowDefinitions.Count == 257, "offline tables page large datasets without truncating them");
        Invoke(FieldOf<Button>(offline, "_nextRows"));
        await Until(() => FieldOf<TextBlock>(offline, "_rowReadout").Text == Loc.T("app.presentation.chartDataRows", 257, 512, pointCount));
        check(true, "the next native data page remains available for the complete imported series");
        location("leave the sample table");
        Invoke(FieldOf<Button>(offline, "_viewData"));
        await Until(() => FieldOf<ScrollViewer>(offline, "_samples").Content is null);

        location("invoke statistics");
        var statistics = FieldOf<Button>(offline, "_statistics");
        await Until(() => statistics.IsEnabled);
        Invoke(statistics);
        location("inspect the statistics panel");
        var viewport = FieldOf<ScrollViewer>(offline, "_samples");
        await Until(() => viewport.Content is StackPanel);
        var summary = (StackPanel)viewport.Content;
        check(summary.Children.OfType<StackPanel>().SelectMany(channel => channel.Children.OfType<TextBlock>())
            .Any(label => label.Text == "角速度 (rad/s)"), "offline statistics display per-channel units in the experiment viewer");
        Invoke(statistics);

        location("update the original image");
        var update = FieldOf<Button>(offline, "_update");
        await Until(() => update.IsEnabled);
        Invoke(update);
        await Until(() => FieldOf<TextBlock>(offline, "_feedback").Text == Loc.T("app.presentation.boardChartUpdated"));
        byte[] rendered = image.Data;
        check(!rendered.AsSpan().SequenceEqual(originalPreview) && ExperimentChartMetadata.TryParse(image.Metadata)?.Dataset?.X.Length == pointCount
            && image.Left == 7 && image.Top == 11 && image.Width == 290 && image.Height == 180,
            "updating the embedded chart retains its complete dataset and board placement");
        board.Current.Undo();
        check(image.Data.AsSpan().SequenceEqual(originalPreview) && image.Metadata == portable, "undo restores both chart image and metadata");
        board.Current.Redo();
        check(image.Data.AsSpan().SequenceEqual(rendered), "redo restores the newly rendered image");

        int other = pageIndex == 0 ? 1 : 0;
        window.NavigateExistingPage(other);
        await Until(() => board.CurrentIndex == other && !window.BusyForPageControl);
        Invoke(update);
        await Until(() => FieldOf<TextBlock>(offline, "_feedback").Text == Loc.T("app.presentation.boardChartChanged"));
        check(true, "an open chart cannot update a different whiteboard page");
        var insert = FieldOf<Button>(offline, "_insert");
        location("reinsert on the new page");
        int prior = board.CurrentImages.Count;
        Invoke(insert);
        await Until(() => board.CurrentImages.Count == prior + 1);
        check(ExperimentChartMetadata.TryParse(board.CurrentImages.Last().Metadata)?.Dataset?.X.Length == pointCount,
            "an explicit offline reinsert retains the complete dataset on the current page");
        offline.Close();
    }

    private static async Task CheckProjectionAsync(Window station, ShellController shell, Action<bool, string> check)
    {
        check(shell.Services.Board.InsertPageAfterCurrent(), "projection diagnostics open a fresh synthetic page");
        await Until(() => shell.MainBoardWindow is { AvailableForPageControl: true, BusyForPageControl: false });
        using var fixture = new InkCastVideoFixture(shell, station, "project");
        using (var beforeApproval = JsonDocument.Parse(fixture.Reply("video-advance")))
            check(beforeApproval.RootElement.GetProperty("Phase").GetInt32() == 1,
                "the fixture cannot advance before a native projection is approved");
        Start(station, "app.presentation.project");
        Button boardChoice = null;
        await Until(() => (boardChoice = VisualTreeHelper.GetOpenPopupsForXamlRoot(((FrameworkElement)station.Content).XamlRoot)
            .SelectMany(popup => BoardWindowRegression.Descendants(popup.Child)).OfType<Button>()
            .FirstOrDefault(button => Equals(button.Content, Loc.T("app.presentation.shareBoard")))) is not null);
        Invoke(boardChoice);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        await using var stream = await ApproveAsync(station, "project", check, limit.Token);
        var first = await ReceiveAsync();
        using (var advanced = JsonDocument.Parse(fixture.Reply("video-advance")))
            check(advanced.RootElement.GetProperty("Phase").GetInt32() == 2,
                "the isolated fixture advances to its second board drawing after approval");
        byte[] changed = null;
        for (int attempt = 0; attempt < 6; attempt++)
        {
            changed = await ReceiveAsync();
            if (!first.AsSpan().SequenceEqual(changed)) break;
        }
        check(!first.AsSpan().SequenceEqual(changed), "projected whiteboard includes newly added ink");
        var pause = FieldOf<Button>(station, "_pauseProjection");
        Invoke(pause);
        var held = await ReceiveAsync();
        var heldAgain = await ReceiveAsync();
        check(held.AsSpan().SequenceEqual(heldAgain), "pausing retains the last projected frame");
        check(!changed.AsSpan().SequenceEqual(heldAgain), "the paused JPEG includes a sharing status for the receiving device");
        check(FieldOf<TextBlock>(station, "_peer").Text == Loc.T("app.presentation.paused"), "projection shows a paused sharing indicator");
        using (var paused = JsonDocument.Parse(fixture.Reply("video-advance")))
            check(paused.RootElement.GetProperty("Paused").GetBoolean() && paused.RootElement.GetProperty("Phase").GetInt32() == 2,
                "the fixture stays on the displayed frame while native projection is paused");
        fixture.Dispose();
        shell.ToggleBoard();
        await Until(() => FieldOf<TextBlock>(station, "_status").Text == Loc.T("app.presentation.captureUnavailable"));
        try { check(await ReadLineAsync(stream, limit.Token) is null, "closing the projected board revokes a paused projection"); }
        catch (IOException) { check(true, "closing the projected board revokes a paused projection"); }
        station.Close();

        async Task<byte[]> ReceiveAsync()
        {
            byte[] header = new byte[7];
            await stream.ReadExactlyAsync(header, limit.Token);
            check(header[0] == 5 && header[5] == 0 && header[6] == 0, "native projection sends a screen frame with no file name");
            byte[] jpeg = new byte[BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(1))];
            await stream.ReadExactlyAsync(jpeg, limit.Token);
            PresentationScreen.ValidateJpeg(jpeg);
            await stream.WriteAsync("{\"Version\":2,\"Type\":\"received\"}\n"u8.ToArray(), limit.Token);
            return jpeg;
        }
    }

    private static bool VideoStatus(InkCastVideoFixture fixture, string field)
    {
        using var state = JsonDocument.Parse(fixture.Reply("video-status"));
        return state.RootElement.GetProperty(field).GetBoolean();
    }

    private static async Task CheckChartInputAsync(Window viewer, Action<bool, string> check)
    {
        var plot = FieldOf<FrameworkElement>(viewer, "_plot");
        var readout = FieldOf<TextBlock>(viewer, "_summary");
        var range = FieldOf<TextBlock>(viewer, "_rangeReadout");
        await Until(() => plot.IsLoaded && plot.ActualHeight > 0);
        check(plot.ActualWidth > 450, "the chart fills the normal viewer width");
        var inspect = viewer.GetType().GetMethod("InspectAt", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var key = viewer.GetType().GetMethod("HandlePlotKey", BindingFlags.Instance | BindingFlags.NonPublic)!;
        check(Inspect(.35, pin: false) && readout.Text.Contains(Loc.T("app.presentation.chartSample", 3, 5))
            && readout.Text.Contains(.31.ToString("R") + " s") && !FieldOf<bool>(viewer, "_frozen"),
            "chart coordinate inspection finds the nearest real timestamp without freezing");
        check(Inspect(.73, pin: true) && readout.Text.Contains(Loc.T("app.presentation.chartSample", 4, 5))
            && FieldOf<bool>(viewer, "_frozen") && readout.Text.Contains("Time 7 s") && readout.Text.Contains("Angle 72 °"),
            "pinned chart inspection freezes and lists exact values in their own units");
        check(Key(Windows.System.VirtualKey.Home) && readout.Text.Contains(Loc.T("app.presentation.chartSample", 1, 5))
            && Key(Windows.System.VirtualKey.Right) && readout.Text.Contains(Loc.T("app.presentation.chartSample", 2, 5)),
            "chart keyboard commands inspect the first and next recorded samples");
        check(Key(Windows.System.VirtualKey.Add) && range.Text == Loc.T("app.presentation.chartRange", 3, 5)
            && Key(Windows.System.VirtualKey.Number0) && range.Text == Loc.T("app.presentation.chartRange", 5, 5),
            "chart keyboard commands zoom and reset the preview range");
        Invoke(FieldOf<Button>(viewer, "_freeze"));
        await Until(() => !FieldOf<bool>(viewer, "_frozen"));

        bool Inspect(double fraction, bool pin) => (bool)inspect.Invoke(viewer, [new Windows.Foundation.Point(plot.ActualWidth * fraction, 54), pin])!;
        bool Key(Windows.System.VirtualKey value) => (bool)key.Invoke(viewer, [value])!;
    }

    private static async Task CheckNativeChartInputAsync(Window viewer, Action<bool, string> check)
    {
        var plot = FieldOf<FrameworkElement>(viewer, "_plot");
        var chartInput = FieldOf<Control>(viewer, "_chartInput");
        var readout = FieldOf<TextBlock>(viewer, "_summary");
        var range = FieldOf<TextBlock>(viewer, "_rangeReadout");
        IntPtr hwnd = WindowChrome.GetHwnd(viewer);
        viewer.Activate();
        await Until(() => plot.IsLoaded && plot.ActualHeight > 0);
        check(NativeMethods.GetCursorPos(out var previous), "the native chart test can restore the pointer");
        var presenter = (OverlappedPresenter)viewer.AppWindow.Presenter;
        bool wasTopmost = presenter.IsAlwaysOnTop;
        try
        {
            // Only the test's own window is raised. The hit test below still guards each contact.
            presenter.IsAlwaysOnTop = true;
            var mouse = ChartPoint(.35);
            check(OwnsPoint(mouse) && SetCursorPos(mouse.X, mouse.Y - 8), "the mouse enters the isolated chart window");
            await Task.Delay(35);
            check(OwnsPoint(mouse), "the isolated chart still owns the mouse target");
            MouseEvent(0x0001, 0, 8, 0, UIntPtr.Zero);
            await Until(() => readout.Text.Contains(Loc.T("app.presentation.chartSample", 3, 5)));
            check(readout.Text.Contains(.31.ToString("R") + " s") && !FieldOf<bool>(viewer, "_frozen"),
                "mouse hover finds the nearest recorded X value without freezing the live chart");

            var point = ChartPoint(.73);
            var touch = new[] { new NativeMethods.POINTER_TOUCH_INFO
            {
                pointerInfo = new() { pointerType = 2, pointerFlags = 0x10006, ptPixelLocation = point },
                touchMask = 1, rcContact = new() { Left = point.X - 2, Top = point.Y - 2, Right = point.X + 2, Bottom = point.Y + 2 },
            } };
            check(NativeMethods.InitializeTouchInjection(1, 3) && OwnsPoint(point) && NativeMethods.InjectTouchInput(1, touch),
                "the native touch contact is sent only to the isolated chart viewer");
            try { await Task.Delay(65); }
            finally
            {
                touch[0].pointerInfo.pointerFlags = 0x40000;
                check(NativeMethods.InjectTouchInput(1, touch), "the synthetic touch contact is released");
            }
            await Until(() => readout.Text.Contains(Loc.T("app.presentation.chartSample", 4, 5)));
            check(FieldOf<bool>(viewer, "_frozen") && readout.Text.Contains("Time 7 s") && readout.Text.Contains("Angle 72 °"),
                "a touch tap pins the actual sample and reads values in their own units");

            NativeMethods.SetForegroundWindow(hwnd);
            check(chartInput.Focus(FocusState.Programmatic), "the chart accepts keyboard focus");
            Key(Windows.System.VirtualKey.Home);
            await Until(() => readout.Text.Contains(Loc.T("app.presentation.chartSample", 1, 5)));
            Key(Windows.System.VirtualKey.Right);
            await Until(() => readout.Text.Contains(Loc.T("app.presentation.chartSample", 2, 5)));
            Key(Windows.System.VirtualKey.Add);
            await Until(() => range.Text == Loc.T("app.presentation.chartRange", 3, 5));
            Key(Windows.System.VirtualKey.Number0);
            await Until(() => range.Text == Loc.T("app.presentation.chartRange", 5, 5));
            check(true, "native keyboard inspection, zoom, and range reset show the expected samples");
            Invoke(FieldOf<Button>(viewer, "_freeze"));
            await Until(() => !FieldOf<bool>(viewer, "_frozen"));
        }
        finally
        {
            presenter.IsAlwaysOnTop = wasTopmost;
            SetCursorPos(previous.X, previous.Y);
        }

        bool OwnsPoint(NativeMethods.POINT point) => GetAncestor(WindowFromPoint(point), 2) == hwnd;

        NativeMethods.POINT ChartPoint(double fraction)
        {
            var bounds = WindowChrome.GetScreenBounds(viewer, plot);
            return new() { X = bounds.X + (int)(bounds.Width * fraction), Y = bounds.Y + 54 };
        }

        void Key(Windows.System.VirtualKey key) => check(NativeMethods.GetForegroundWindow() == hwnd && KeyboardInjector.PressVirtualKey((ushort)key),
            "the focused diagnostic chart receives " + key);
    }

    private static async Task CheckNarrowChartAsync(Window viewer, Action<bool, string> check)
    {
        var originalSize = viewer.AppWindow.Size;
        var root = (FrameworkElement)viewer.Content;
        var plot = FieldOf<FrameworkElement>(viewer, "_plot");
        var viewport = FieldOf<ScrollViewer>(viewer, "_chartViewport");
        var previousTheme = root.RequestedTheme;
        double scale = root.XamlRoot.RasterizationScale;
        try
        {
            viewer.AppWindow.Resize(new((int)(435 * scale), (int)(560 * scale)));
            root.RequestedTheme = ElementTheme.Dark;
            await Until(() => plot.ActualTheme == ElementTheme.Dark && plot.ActualWidth is > 200 and < 440 && viewport.ScrollableHeight > 100);
            viewport.ChangeView(null, viewport.ScrollableHeight, null, disableAnimation: true);
            await Until(() => viewport.VerticalOffset > 100);
            check(plot.ActualHeight >= 630, "all six chart lanes keep space for their axes in a narrow dark window");
            root.RequestedTheme = ElementTheme.Light;
            await Until(() => plot.ActualTheme == ElementTheme.Light);
            check(FieldOf<TextBlock>(viewer, "_summary").Text.Contains("hPa"), "the same channel units remain visible after changing theme");
        }
        finally
        {
            viewport.ChangeView(null, 0, null, disableAnimation: true);
            root.RequestedTheme = previousTheme;
            viewer.AppWindow.Resize(originalSize);
        }
    }

    private static async Task CheckChartColorsAsync(byte[] png, Action<bool, string> check)
    {
        using var data = new Windows.Storage.Streams.InMemoryRandomAccessStream();
        using (var writer = new Windows.Storage.Streams.DataWriter(data))
        {
            writer.WriteBytes(png);
            await writer.StoreAsync();
            writer.DetachStream();
        }
        data.Seek(0);
        using var bitmap = await Microsoft.Graphics.Canvas.CanvasBitmap.LoadAsync(Microsoft.Graphics.Canvas.CanvasDevice.GetSharedDevice(), data);
        var pixels = bitmap.GetPixelColors().ToHashSet();
        (byte Red, byte Green, byte Blue)[] series = [(0, 94, 177), (171, 53, 41), (0, 116, 92), (115, 66, 142), (133, 89, 0), (100, 70, 43)];
        check(series.All(color => pixels.Contains(Windows.UI.Color.FromArgb(255, color.Red, color.Green, color.Blue))),
            "the rendered chart includes a distinct native color for each of the six channels");
    }

    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(NativeMethods.POINT point);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll", EntryPoint = "mouse_event")] private static extern void MouseEvent(uint flags, int x, int y, uint data, UIntPtr extraInfo);

    private static async Task CheckFullScreenAsync(Window viewer, Action<bool, string> check)
    {
        var command = FieldOf<Button>(viewer, "_fullScreen");
        Invoke(command);
        await Until(() => viewer.AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen);
        check(Equals(command.Content, Loc.T("modules.other.visualizer.toolbar.exitFullscreen")), "the full-screen viewer keeps a visible exit control");
        Invoke(command);
        await Until(() => viewer.AppWindow.Presenter.Kind == AppWindowPresenterKind.Overlapped);
        check(Equals(command.Content, Loc.T("modules.other.visualizer.toolbar.fullscreen")), "exiting full screen restores the normal viewer");
    }

    private static void Start(Window station, string key) =>
        Invoke(FieldOf<List<Button>>(station, "_commands").Single(button => Equals(button.Content, Loc.T(key))));

    private static T FieldOf<T>(Window window, string name) =>
        (T)window.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window);

    private static async Task<SslStream> ApproveAsync(Window station, string mode, Action<bool, string> check, CancellationToken token)
    {
        var code = FieldOf<TextBlock>(station, "_pairingText");
        await Until(() => code.Text.Length > 0);
        string[] fields = code.Text.Split('|');
        check(fields[1] == mode, $"{mode} pairing uses its own mode");
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        SslStream stream = null;
        try
        {
            await socket.ConnectAsync(IPAddress.Loopback, int.Parse(fields[3]), token);
            stream = new SslStream(new NetworkStream(socket, ownsSocket: true));
            using var certificate = X509CertificateLoader.LoadCertificate(Base64Url.DecodeFromChars(fields[6]));
            await stream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = IPAddress.Loopback.ToString(),
                CertificateChainPolicy = new X509ChainPolicy
                {
                    TrustMode = X509ChainTrustMode.CustomRootTrust, CustomTrustStore = { certificate },
                    DisableCertificateDownloads = true, RevocationMode = X509RevocationMode.Offline,
                },
            }, token);
            await stream.WriteAsync(Encoding.ASCII.GetBytes("{\"Version\":2,\"Type\":\"pair\",\"Mode\":\"" + mode + "\",\"Token\":\"" + fields[5] + "\"}\n"), token);
            check((await ReadLineAsync(stream, token)).Contains("\"Type\":\"check\""), $"{mode} waits for local verification");
            var approve = FieldOf<Button>(station, "_allow");
            await Until(() => approve.Visibility == Visibility.Visible);
            Invoke(approve);
            check(await ReadLineAsync(stream, token) == "{\"Version\":2,\"Type\":\"ready\"}", $"{mode} desktop approval completed");
            return stream;
        }
        catch { stream?.Dispose(); socket.Dispose(); throw; }
        finally { Array.Clear(fields); }
    }

    private static async Task<string> ReadLineAsync(Stream stream, CancellationToken token)
    {
        using var data = new MemoryStream();
        byte[] next = new byte[1];
        while (data.Length < 128)
        {
            if (await stream.ReadAsync(next, token) == 0) return null;
            if (next[0] == '\n') return Encoding.ASCII.GetString(data.ToArray());
            data.WriteByte(next[0]);
        }
        throw new InvalidDataException();
    }

    private static async Task<byte[]> MakeImageAsync(bool live, bool alternate, CancellationToken token)
    {
        var tool = Microsoft.Graphics.Canvas.CanvasDevice.GetSharedDevice();
        using var image = new Microsoft.Graphics.Canvas.CanvasRenderTarget(tool, 360, 240, 96);
        using (var draw = image.CreateDrawingSession())
        {
            draw.Clear(alternate ? Microsoft.UI.Colors.Azure : Microsoft.UI.Colors.AntiqueWhite);
            draw.FillRectangle(28, 80, 304, 5, Microsoft.UI.Colors.DarkBlue);
            draw.FillRectangle(28, 150, 304, 5, Microsoft.UI.Colors.DarkBlue);
        }
        using var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
        await image.SaveAsync(stream, live ? Microsoft.Graphics.Canvas.CanvasBitmapFileFormat.Jpeg :
            Microsoft.Graphics.Canvas.CanvasBitmapFileFormat.Png).AsTask(token);
        var reader = new Windows.Storage.Streams.DataReader(stream.GetInputStreamAt(0));
        using (reader)
        {
            var bytes = new byte[stream.Size];
            await reader.LoadAsync((uint)bytes.Length).AsTask(token);
            reader.ReadBytes(bytes);
            return bytes;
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
