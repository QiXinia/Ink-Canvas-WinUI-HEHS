using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json;
using InkCanvas.App.Services;
using InkCanvas.App.Views;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Ink;
using InkCanvas.Extensions;
using InkCanvas.Host.Contracts;
using InkCanvas.Platform.Interop;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Media;
using Windows.Security.Cryptography.DataProtection;

namespace InkCanvas.App.Diagnostics;

internal static class ShutdownRegression
{
    public static async Task Run(string directory)
    {
        Directory.CreateDirectory(directory);
        Core.Diagnostics.FileLog.RootPath = directory;
        var services = new AppServices(Path.Combine(directory, "settings"));
        var settings = services.Settings;
        settings.Startup.IsAutoUpdate = false;
        settings.PowerPoint.PowerPointSupport = false;
        settings.Archive.SaveOnExit = false;
        settings.Archive.ScreenCapture.SaveOnExit = false;
        settings.Advanced.IsSecondConfimeWhenShutdownApp = true;
        settings.Advanced.IsLogEnabled = true;
        settings.Automation.IsAutoSaveStrokesAtClear = true;
        settings.Automation.MinimumAutomationStrokeNumber = 1;
        settings.Automation.AutoSavedStrokesLocation = Path.Combine(directory, "snapshots");
        settings.Automation.AutoDelSavedFiles = false;
        bool pluginInstalled = services.Plugins.Status.Any(plugin => plugin.Id == "sample.guide-lines");
        if (pluginInstalled) services.ExtensionPreferences.EnabledPlugins.Add("sample.guide-lines");
        ShellController shell = null;
        try
        {
            bool withMcp = Environment.GetCommandLineArgs().Contains("--shutdown-with-mcp");
            if (withMcp)
            {
                string mcpDirectory = Path.Combine(services.Store.Directory, "PluginData", "inkcanvas.mcp");
                Directory.CreateDirectory(mcpDirectory);
                var encoded = await new DataProtectionProvider("LOCAL=user")
                    .ProtectAsync(JsonSerializer.SerializeToUtf8Bytes(new { exposeProjectTools = true, mcpServers = new Dictionary<string, object>() }).AsBuffer());
                await File.WriteAllBytesAsync(Path.Combine(mcpDirectory, "connections.dat"), encoded.ToArray());
            }

            shell = new ShellController(services);
            shell.Start();
            shell.StartInClickThrough();
            if (pluginInstalled) await WaitAsync(() => services.Plugins.Status.Any(plugin => plugin.Id == "sample.guide-lines" && plugin.State == ExtensionState.Running));
            var bar = shell.OpenWindows.OfType<FloatingBarWindow>().Single();
            shell.OpenSettings();
            shell.OpenTimer();
            await WaitAsync(() => shell.OpenWindows.OfType<SettingsWindow>().Any());
            var windows = shell.OpenWindows.ToArray();
            int closed = 0;
            foreach (var window in windows) window.Closed += (_, _) =>
            {
                if (++closed == windows.Length) File.WriteAllText(Path.Combine(directory, "windows-closed.txt"), closed.ToString());
            };
            var stroke = new InkStroke(new StrokeAttributes());
            stroke.AddPoint(40, 50); stroke.AddPoint(80, 70); stroke.Complete();
            services.OverlayInk.Document.Add(stroke);

            await ExitFromMenuAsync();
            nint confirmation = 0;
            await WaitAsync(() =>
            {
                confirmation = FindWindowW(null, "退出 Ink Canvas");
                NativeMethods.GetWindowThreadProcessId(confirmation, out uint process);
                return process == Environment.ProcessId;
            });
            SendMessageW(confirmation, 0x0010 /* WM_CLOSE */, 0, 0);
            await Task.Delay(100);
            if (closed != 0 || !shell.Overlay.Window.IsVisible) throw new InvalidOperationException("Canceling exit shut down the workspace.");

            if (withMcp)
            {
                var mcp = services.Modules.GetExport<IMcpService>() ?? throw new InvalidOperationException("MCP did not start.");
                File.WriteAllText(Path.Combine(directory, "mcp-pipe.txt"), mcp.PipeName);
                // The test runner keeps stdin open independently of this process.
                await WaitAsync(() => File.Exists(Path.Combine(directory, "mcp-connected.txt")));
            }
            settings.Advanced.IsSecondConfimeWhenShutdownApp = false;
            File.WriteAllText(Path.Combine(directory, "shutdown.json"), JsonSerializer.Serialize(new { pluginInstalled, windows = windows.Length, canceledExitKeptWindows = true }));
            if (Environment.GetCommandLineArgs().Contains("--shutdown-native-close"))
                SendMessageW(WindowChrome.GetHwnd(bar), 0x0010 /* WM_CLOSE */, 0, 0);
            else await ExitFromMenuAsync();

            async Task ExitFromMenuAsync()
            {
                Invoke(Buttons(bar.Bar).Single(button => button.Label == "工具"));
                await Task.Yield();
                Invoke(Buttons(bar.GetOpenPanel(BarPanelKind.More).Content).Single(button => button.Label == "退出"));
            }
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(directory, "error.txt"), ex.ToString());
            if (shell is null) services.Dispose();
            else shell.Dispose();
            Application.Current.Exit();
        }
    }

    private static async Task WaitAsync(Func<bool> predicate)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        while (!predicate()) await Task.Delay(40, timeout.Token);
    }

    private static void Invoke(TouchIconButton button) =>
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();

    private static IEnumerable<TouchIconButton> Buttons(DependencyObject node)
    {
        if (node is TouchIconButton button) yield return button;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            foreach (var child in Buttons(VisualTreeHelper.GetChild(node, i))) yield return child;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindowW(string className, string title);
    [DllImport("user32.dll")]
    private static extern nint SendMessageW(nint window, uint message, nint wParam, nint lParam);
}
