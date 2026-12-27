using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using InkCanvas.App.Services;
using InkCanvas.App.Views;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Localization;
using InkCanvas.Host.Contracts;
using InkCanvas.Platform.Interop;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace InkCanvas.App.Diagnostics;

internal static class GeometryRegression
{
    public static async Task Run(string directory)
    {
        directory = Path.GetFullPath(directory); Directory.CreateDirectory(directory);
        using var services = new AppServices(Path.Combine(directory, "settings"));
        services.Settings.Startup.IsAutoUpdate = false;
        services.Settings.PowerPoint.PowerPointSupport = false;
        using var shell = new ShellController(services); shell.Start(); shell.ToggleBoard();
        try
        {
            await Task.Delay(300);
            var service = services.Modules.GetExport<IAnalyticGeometryService>() ?? throw new InvalidOperationException("Geometry module not available " + JsonSerializer.Serialize(services.Modules.Status));
            CheckOpen(service, shell, directory);
            var labeler = services.Modules.GetExport<IMathInkLabelerService>()
                ?? throw new InvalidOperationException("Math ink labeler service is unavailable.");
            labeler.Open();
            var labelerWindow = shell.OpenWindows.Single(window => window.GetType().Name == "MathInkDataLabelerWindow");
            var handwritingPad = labelerWindow.GetType().GetField("_handwriting", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(labelerWindow);
            if (handwritingPad?.GetType().FullName != "InkCanvas.Modules.AnalyticGeometry.HandwritingInput")
                throw new InvalidOperationException("Math ink labeler did not reuse the analytic geometry handwriting input.");
            labelerWindow.Close();
            await CheckLabelerAsync(shell, services, directory);
            var host = shell.CanvasToolsTestHost;
            var type = service.GetType().Assembly.GetType("InkCanvas.Modules.AnalyticGeometry.GeometryDiagnostics", true)!;
            await (Task)type.GetMethod("RunAsync", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, new object[] { host, directory });
            var source = services.Board.Current.Document.Strokes.FirstOrDefault(stroke => stroke.ShapeSource is not null)?.ShapeSource;
            if (source is null) throw new InvalidOperationException("Geometry insert did not reach current board page.");
            services.Board.SaveBoard(Path.Combine(directory, "geometry-board.icink"));
            var target = host.CaptureTarget(); services.Board.InsertPageAfterCurrent();
            bool rejected = !host.CommitShape(target, target.Controller.Document.Strokes);
            var report = new
            {
                stalePageRejected = rejected,
                boardMenuHasGeometryCommand = shell.ExtensionCommands.Any(command => command.PluginId == "inkcanvas.analytic-geometry"),
                boardMenuHasMathInkLabeler = shell.ExtensionCommands.Any(command =>
                    command.PluginId == "inkcanvas.analytic-geometry" && command.CommandId == "label-data"),
                mathInkLabelerReusesHandwritingInput = true,
                version = typeof(App).Assembly.GetName().Version.ToString(),
            };
            await File.WriteAllTextAsync(Path.Combine(directory, "geometry-integration.json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            if (!report.stalePageRejected || !report.boardMenuHasGeometryCommand || !report.boardMenuHasMathInkLabeler)
                Environment.ExitCode = 1;
            await CheckDisplaySettingsAsync(shell, services, service, directory);
        }
        catch (Exception ex)
        {
            Environment.ExitCode = 1;
            await File.WriteAllTextAsync(Path.Combine(directory, "geometry-integration.json"),
                JsonSerializer.Serialize(new { pass = false, error = ex.ToString() }));
        }
        finally { foreach (var board in shell.OpenWindows.OfType<BoardWindow>().ToArray()) board.Close(); shell.Dispose(); Application.Current.Exit(); }
    }

    private static async Task CheckLabelerAsync(ShellController shell, AppServices services, string directory)
    {
        services.Modules.GetExport<IMathInkLabelerService>().Open();
        var window = shell.OpenWindows.Single(item => item.GetType().Name == "MathInkDataLabelerWindow");
        try
        {
            var handwriting = window.GetType().GetField("_handwriting", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(window);
            var pad = (FrameworkElement)handwriting;
            await WaitAsync(() => pad.IsLoaded);
            var controller = (InkCanvas.Ink.InkController)pad.GetType().GetProperty("Controller").GetValue(pad);
            controller.Document.AddRange(new[] { Stroke(110, 15, 110, 39), Stroke(96, 47, 125, 48), Stroke(110, 55, 110, 80) });
            var insert = Descendants(pad).OfType<Button>().Single(item => Equals(item.Content, "填入标注"));
            await WaitAsync(() => insert.IsEnabled);
            var annotation = window.GetType().GetField("_label", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(window);
            var annotationView = (Panel)annotation.GetType().GetProperty("View").GetValue(annotation);
            var elements = annotationView.Children;
            var source = elements.OfType<Expander>().Single(item => Equals(item.Header, "MathML"));
            source.IsExpanded = true;
            var label = (TextBox)source.Content;
            var keyboardPanel = elements.OfType<Expander>().Single(item => Equals(item.Header, "数学键盘"));
            var keyboard = keyboardPanel.Content;
            var sendKey = keyboard.GetType().GetMethod("SendKey");
            void Key(string key) => sendKey.Invoke(keyboard, new object[] { key });
            var getAnnotation = annotation.GetType().GetMethod("GetAnnotation");
            (string Latex, string MathMl) GetAnnotation() => ((string, string))getAnnotation.Invoke(annotation, null);
            var candidate = Descendants(pad).OfType<Button>().Single(item => Equals(item.Content, "(1)/(1)"));
            Invoke(candidate);
            if (GetAnnotation().Latex != @"\frac{1}{1}" || !label.Text.Contains("mfrac"))
                throw new InvalidOperationException("The recognition candidate did not fill the visual formula and MathML.");

            Invoke(Descendants(pad).OfType<Button>().Single(item => AutomationProperties.GetName(item) == "手写画板 套索更正"));
            var point = new InkCanvas.Platform.Windows.OverlayPointer(773, 100, 52, .5f, 0, 0,
                InkCanvas.Platform.Windows.OverlayPointerKind.Mouse, 100);
            controller.OnPointerDown(point);
            controller.OnPointerMove(point with { X = 121, TimeMs = 110 });
            controller.OnPointerMove(point with { X = 121, Y = 86, TimeMs = 120 });
            controller.OnPointerMove(point with { Y = 86, TimeMs = 130 });
            controller.OnPointerUp(point with { TimeMs = 140 });
            MenuFlyoutItem choice = null;
            await WaitAsync(() => (choice = VisualTreeHelper.GetOpenPopupsForXamlRoot(pad.XamlRoot)
                .Where(popup => popup.Child is not null).SelectMany(popup => Descendants(popup.Child))
                .OfType<MenuFlyoutItem>().FirstOrDefault(item => item.Text == "l")) is not null);
            ((IInvokeProvider)new MenuFlyoutItemAutomationPeer(choice).GetPattern(PatternInterface.Invoke)).Invoke();
            await WaitAsync(() => insert.IsEnabled);
            Invoke(insert);
            if (GetAnnotation().Latex != @"\frac{1}{l}" || controller.Document.Count != 3)
                throw new InvalidOperationException("The lasso correction changed the ink or did not fill the corrected label.");

            annotation.GetType().GetMethod("SetFormula").Invoke(annotation, new object[] { "", null, null });
            keyboardPanel.IsExpanded = true;
            Key("分数"); Key("x"); Key("x²"); Key("⇥"); Key("2");
            await WaitAsync(() => label.Text.Contains("mfrac") && label.Text.Contains("msup") && !label.Text.Contains('□'));
            var manual = GetAnnotation();
            if (manual.Latex != @"\frac{x^{2}}{2}" || manual.MathMl != label.Text)
                throw new InvalidOperationException("The math keyboard did not produce the edited annotation: " + JsonSerializer.Serialize(new { manual.Latex, manual.MathMl, displayed = label.Text }));
            Key("↵");
            if (keyboardPanel.IsExpanded || controller.Document.Count != 3)
                throw new InvalidOperationException("Confirm should collapse the keyboard without saving the sample.");
            Invoke(Descendants(window.Content).OfType<Button>().Single(item => Equals(item.Content, "填入识别建议")));
            var (latex, mathMl) = GetAnnotation();
            if (latex != @"\frac{1}{l}" || label.Text != mathMl)
                throw new InvalidOperationException("The label suggestion did not use the corrected result.");
            File.WriteAllText(Path.Combine(directory, "labeler-result.json"), JsonSerializer.Serialize(new { latex, mathMl, keyboard = manual.Latex, strokes = controller.Document.Count }));
        }
        finally { window.Close(); }

        static void Invoke(Button button) => ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();

        static InkCanvas.Core.Ink.InkStroke Stroke(float x0, float y0, float x1, float y1)
        {
            var stroke = new InkCanvas.Core.Ink.InkStroke(new InkCanvas.Core.Ink.StrokeAttributes { BaseWidth = 3 });
            stroke.AddPoint(x0, y0);
            stroke.AddPoint(x1, y1);
            stroke.Complete();
            return stroke;
        }

        static async Task WaitAsync(Func<bool> condition)
        {
            for (int attempt = 0; attempt < 60; attempt++)
            {
                if (condition()) return;
                await Task.Delay(50);
            }
            throw new TimeoutException("The handwriting labeler did not reach the expected state.");
        }
    }

    private static void CheckOpen(IAnalyticGeometryService service, ShellController shell, string directory)
    {
        service.Open();
        var window = shell.OpenWindows.Single(item => item.GetType().Name == "GeometryWorkbenchWindow");
        try
        {
            if (window.Content is not WindowFrame || window.SystemBackdrop is not MicaBackdrop)
                throw new InvalidOperationException("Geometry did not open with its native Mica frame.");
            File.WriteAllText(Path.Combine(directory, "geometry-open.json"), JsonSerializer.Serialize(new { opened = true }));
        }
        finally { window.Close(); }
    }

    private static async Task CheckDisplaySettingsAsync(ShellController shell, AppServices services, IAnalyticGeometryService service, string directory)
    {
        var checks = new List<object>();
        service.Open();
        var geometry = shell.OpenWindows.Single(window => window.GetType().Name == "GeometryWorkbenchWindow");
        var board = shell.OpenWindows.OfType<BoardWindow>().Single();
        var boardHandle = WindowChrome.GetHwnd(board);
        var geometryHandle = WindowChrome.GetHwnd(geometry);
        Window other = null;
        try
        {
            await Task.Delay(200);
            var presenter = (OverlappedPresenter)geometry.AppWindow.Presenter;
            presenter.Minimize();
            await Task.Delay(80);
            service.Open();
            await Task.Delay(100);
            Check("reopening geometry restores the same minimized workbench", presenter.State != OverlappedPresenterState.Minimized
                && ReferenceEquals(geometry, shell.OpenWindows.Single(window => window.GetType().Name == "GeometryWorkbenchWindow")));
            other = new Window { Title = "解析几何层级验收", Content = new TextBlock { Text = "普通窗口" } };
            WindowChrome.MakeStandard(other, 420, 260);
            other.Activate();
            await Task.Delay(120);
            await ActivateTestWindow(other);
            ((OverlappedPresenter)other.AppWindow.Presenter).IsAlwaysOnTop = false;
            geometry.Activate();
            NativeMethods.SetForegroundWindow(geometryHandle);
            await Task.Delay(100);
            bool foreground = NativeMethods.GetForegroundWindow() == geometryHandle;
            Check("normal geometry window remains accessible above the whiteboard when activated",
                foreground ? Above(geometryHandle, boardHandle) : null);
            Check("plugin geometry opens without the topmost style", geometry.AppWindow.Presenter is OverlappedPresenter { IsAlwaysOnTop: false }
                && !NativeMethods.HasExStyle(geometryHandle, NativeMethods.WS_EX_TOPMOST));

            other.Activate();
            NativeMethods.SetForegroundWindow(WindowChrome.GetHwnd(other));
            await Task.Delay(120);
            bool otherForeground = NativeMethods.GetForegroundWindow() == WindowChrome.GetHwnd(other);
            Check("switching to another window puts it above geometry", otherForeground ? Above(WindowChrome.GetHwnd(other), geometryHandle) : null);
            other.Close();
            other = null;

            geometry.Activate();
            await Task.Delay(100);
            var settingsButton = Descendants(geometry.Content).OfType<Button>().Single(button => AutomationProperties.GetName(button) == "视图与网格选项");
            var flyout = (MenuFlyout)settingsButton.Flyout;
            flyout.ShowAt(settingsButton);
            var settingsAction = flyout.Items.OfType<MenuFlyoutItem>().Single(item => item.Text == "解析几何插件设置");
            ((IInvokeProvider)new MenuFlyoutItemAutomationPeer(settingsAction).GetPattern(PatternInterface.Invoke)).Invoke();
            for (int i = 0; i < 30 && !shell.OpenWindows.OfType<SettingsWindow>().Any(); i++) await Task.Delay(30);
            var settings = shell.OpenWindows.OfType<SettingsWindow>().Single();
            await Task.Delay(200);
            var root = (FrameworkElement)settings.Content;
            Check("workbench settings link navigates to the geometry plugin page",
                Descendants(root).OfType<Controls.Controls.WindowWorkspace>().Single().SelectedPage == "解析几何"
                && services.ModuleSettings.Pages.Any(page => page.Id == "inkcanvas.analytic-geometry.settings"));
            var reset = Descendants(root).OfType<Button>().Single(button =>
                button.Content as string == Loc.T("modules.geometry.display.resetDefaults"));
            var boxes = Descendants((DependencyObject)reset.Parent).OfType<NumberBox>()
                .ToDictionary(box => AutomationProperties.GetName(box));
            var label = boxes[Loc.T("modules.geometry.display.objectLabelSize")];
            var text = boxes[Loc.T("modules.geometry.display.textObjectSize")];
            var axis = boxes[Loc.T("modules.geometry.display.axisTickSize")];
            // Exercise the reset action even on a fresh test profile, and don't depend on a previous run's settings.
            label.Value = 19;
            ((IInvokeProvider)new ButtonAutomationPeer(reset).GetPattern(PatternInterface.Invoke)).Invoke();
            for (int i = 0; i < 20 && label.Value != 20; i++) await Task.Delay(25);
            Check("reset restores default geometry typography", label.Value == 20 && text.Value == 22 && axis.Value == 16);
            label.Value = 26;
            text.Value = 28;
            axis.Value = 18;
            await Task.Delay(80);
            var view = Descendants(geometry.Content).Single(element => element.GetType().Name == "ConstructionView");
            var typography = view.GetType().GetProperty("Typography", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(view);
            Check("changing typography updates the open geometry view", (float)typography.GetType().GetProperty("LabelSize").GetValue(typography) == 26);
            string path = Path.Combine(services.Store.Directory, "PluginData", "inkcanvas.analytic-geometry", "display.json");
            using var stored = JsonDocument.Parse(File.ReadAllText(path));
            Check("geometry typography saves to module settings", stored.RootElement.GetProperty("LabelSize").GetInt32() == 26
                && stored.RootElement.GetProperty("TextSize").GetInt32() == 28 && stored.RootElement.GetProperty("AxisSize").GetInt32() == 18);
            settings.Close();
        }
        catch (Exception error) { Check("geometry display settings exception", false, error.ToString()); }
        finally
        {
            other?.Close();
            geometry.Close();
            await File.WriteAllTextAsync(Path.Combine(directory, "geometry-display.json"), JsonSerializer.Serialize(checks, new JsonSerializerOptions { WriteIndented = true }));
        }
        void Check(string check, bool? pass, string detail = null)
        {
            if (pass == false) Environment.ExitCode = 1;
            checks.Add(new { check, available = pass.HasValue, pass, detail });
        }

        static bool Above(IntPtr upper, IntPtr lower)
        {
            for (var next = NativeMethods.GetWindow(lower, 3); next != IntPtr.Zero; next = NativeMethods.GetWindow(next, 3))
                if (next == upper) return true;
            return false;
        }
    }

    private static async Task ActivateTestWindow(Window window)
    {
        var handle = WindowChrome.GetHwnd(window);
        if (NativeMethods.GetForegroundWindow() == handle || !NativeMethods.GetCursorPos(out var original)) return;
        var bounds = WindowChrome.GetScreenBounds(window, (FrameworkElement)window.Content);
        var point = new NativeMethods.POINT { X = bounds.X + bounds.Width / 2, Y = bounds.Y + bounds.Height / 2 };
        if (GetAncestor(WindowFromPoint(point), 2) != handle || !SetCursorPos(point.X, point.Y)) return;
        try
        {
            MouseEvent(2, 0, 0, 0, UIntPtr.Zero);
            MouseEvent(4, 0, 0, 0, UIntPtr.Zero);
            await Task.Delay(80);
        }
        finally { SetCursorPos(original.X, original.Y); }
    }

    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(NativeMethods.POINT point);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll", EntryPoint = "mouse_event")]
    private static extern void MouseEvent(uint flags, uint x, uint y, uint data, UIntPtr extra);

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            foreach (var child in Descendants(VisualTreeHelper.GetChild(root, index))) yield return child;
    }
}
