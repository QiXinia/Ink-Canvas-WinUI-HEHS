using System.Reflection;
using System.Numerics;
using System.IO.Compression;
using System.Text.Json;
using InkCanvas.App.Services;
using InkCanvas.App.Views;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Update;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Localization;
using InkCanvas.Core.Selection;
using InkCanvas.Core.Shapes;
using InkCanvas.Extensions;
using InkCanvas.Host.Contracts;
using InkCanvas.Ink;
using InkCanvas.Platform.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace InkCanvas.App.Diagnostics;

internal static class PluginManagementRegression
{
    public static async Task Run(string directory)
    {
        Directory.CreateDirectory(directory);
        var checks = new List<object>();
        using var services = new AppServices(Path.Combine(directory, "settings-" + Guid.NewGuid().ToString("N")));
        services.Settings.Startup.IsAutoUpdate = false;
        services.Settings.PowerPoint.PowerPointSupport = false;
        services.Settings.Archive.DefaultDirectory = Path.Combine(directory, "documents");
        services.Settings.Archive.SaveOnExit = false;
        services.Settings.Automation.MinimumAutomationStrokeNumber = int.MaxValue;
        using var shell = new ShellController(services);
        SettingsWindow settings = null;
        try
        {
            shell.Start(); shell.StartInClickThrough();
            foreach (string id in new[] { "inkcanvas.floating-window-interceptor", "inkcanvas.interaction-hints", "inkcanvas.visualizer",
                "inkcanvas.render-hud", "inkcanvas.format-compatibility", "inkcanvas.tool-profiles" })
                Check("classroom module is running " + id, services.Modules.Status.Any(status => status.Id == id && status.State == ExtensionState.Running));
            var format = services.Modules.GetExport<IBoardFormatExtension>();
            Check("UInk is available from the shared open picker", format?.Extension == ".uink" && services.InkOpenExtensions().Contains(".uink"));
            var visualizerCommand = shell.ExtensionCommands.Single(command => command.PluginId == "inkcanvas.visualizer");
            var toolbar = shell.OpenWindows.OfType<FloatingBarWindow>().Single().Bar;
            int normalCount = toolbar.PrimaryChildCount;
            await shell.ExecuteExtensionCommandAsync(visualizerCommand);
            var visualizer = shell.OpenWindows.SingleOrDefault(window => window.GetType().Name == "VisualizerWindow");
            var options = await OpenVisualizerOptions(visualizer);
            Check("visualizer tools occupy one main toolbar position", toolbar.PrimaryChildCount == normalCount + 1
                && options.OfType<MenuFlyoutSubItem>().Count() == 4);
            Check("annotation launch omits Return to Board", options.OfType<MenuFlyoutItem>().All(item => item.Text != "返回白板"));
            Check("visualizer window has no local toolbar", Buttons(visualizer.Content).All(button =>
                AutomationProperties.GetName(button) is not ("拍照" or "全屏" or "返回白板")));
            visualizer?.Close();
            Check("closing visualizer removes its toolbar entry", toolbar.PrimaryChildCount == normalCount);

            shell.ToggleBoard();
            await shell.ExecuteExtensionCommandAsync(visualizerCommand);
            visualizer = shell.OpenWindows.Single(window => window.GetType().Name == "VisualizerWindow");
            options = await OpenVisualizerOptions(visualizer);
            var back = options.OfType<MenuFlyoutItem>().Single(item => item.Text == "返回白板");
            ((IInvokeProvider)new MenuFlyoutItemAutomationPeer(back).GetPattern(PatternInterface.Invoke)).Invoke();
            await Task.Delay(100);
            var returnedBoard = shell.OpenWindows.OfType<BoardWindow>().SingleOrDefault();
            Check("board launch can return to the board and releases visualizer tools", returnedBoard is not null
                && !shell.OpenWindows.Contains(visualizer) && toolbar.PrimaryChildCount == normalCount);
            if (returnedBoard is not null) await returnedBoard.CloseWithArchiveAsync();

            async Task<IReadOnlyList<MenuFlyoutItemBase>> OpenVisualizerOptions(Window window)
            {
                var initialization = (Task)window.GetType().GetProperty("Initialization", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(window);
                await initialization.WaitAsync(TimeSpan.FromSeconds(10));
                await Task.Delay(180);
                var hwnd = WindowChrome.GetHwnd(window);
                InkCanvas.Platform.Interop.NativeMethods.SetForegroundWindow(hwnd);
                await Task.Delay(80);
                shell.RefreshDocumentTarget(hwnd);
                var button = Buttons(toolbar).Single(item => AutomationProperties.GetName(item) == "视频展台选项");
                typeof(FloatingBar).GetMethod("ShowDocumentOptions", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(toolbar, null);
                var flyout = (MenuFlyout)typeof(FloatingBar).GetField("_documentOptions", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(toolbar);
                Check("visualizer main toolbar entry hosts an options popup", flyout is not null && button.XamlRoot is not null);
                return flyout.Items.ToArray();
            }
            await CheckCanvasIntegrationAsync();
            var updates = services.ExtensionUpdates;
            var releases = services.Modules.Status.Concat(services.Plugins.Status)
                .Where(status => ExtensionFeed.Known.ContainsKey(status.Id))
                .Select(status => Release(status.Id, status.Id == "inkcanvas.pdf" ? status.Version : "99.0.0")).ToList();
            releases.Add(Release("sample.guide-lines", "1.0.0"));
            typeof(ExtensionUpdateCoordinator).GetField("_catalog", BindingFlags.NonPublic | BindingFlags.Instance)
                .SetValue(updates, releases.ToArray());
            SetUpdate("HasChecked", true);
            settings = new SettingsWindow(services, shell: shell);
            settings.Activate(); settings.SelectCategory("模块与插件");
            await Task.Delay(180);
            foreach (int theme in new[] { 1, 2 })
            {
                services.Settings.Appearance.Theme = theme;
                typeof(SettingsWindow).GetMethod("RebuildContent", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(settings, null);
                settings.SelectCategory("模块与插件");
                WindowChrome.ApplyTheme(settings, theme);
                foreach (int width in new[] { 640, 1000, 1400 })
                {
                    settings.AppWindow.Resize(new(width, 820));
                    await Task.Delay(100);
                    var cards = Cards().ToArray();
                    Check($"each installed or available plugin has one card {theme}-{width}", cards.Select(AutomationProperties.GetAutomationId).Distinct().Count() == cards.Length
                        && cards.Length == services.Modules.Status.Count + services.Plugins.Status.Count + 1);
                    Check($"AI update toggle window and settings share a card {theme}-{width}", Descendants(Card("inkcanvas.ai-assistant")).OfType<ToggleSwitch>().Count() == 1
                        && Buttons(Card("inkcanvas.ai-assistant")).Count() == 3);
                    Check($"all plugin actions fit their cards {theme}-{width}", cards.All(card => Descendants(card).OfType<Button>().All(button => Fits(button, card))));
                    Check($"global update actions remain available {theme}-{width}", Buttons(settings.Content).Count(button => AutomationProperties.GetName(button)
                        is "检查插件更新" or "一键更新全部插件") == 2);
                    var frame = (WindowFrame)settings.Content;
                    var background = frame.Background;
                    frame.Background = new SolidColorBrush(theme == 1 ? Microsoft.UI.Colors.WhiteSmoke : Windows.UI.Color.FromArgb(255, 32, 32, 32));
                    try { await BoardWindowRegression.SaveVisual(frame, Path.Combine(directory, $"plugin-management-{theme}-{width}.png")); }
                    finally { frame.Background = background; }
                }
            }
            Check("current and available versions retain distinct actions", Label(Update("inkcanvas.pdf")) == "已是最新" && !Update("inkcanvas.pdf").IsEnabled
                && Label(Update("inkcanvas.library")) == "更新" && Update("inkcanvas.library").IsEnabled);
            Check("uninstalled plugin combines installation with an unavailable toggle", Label(Update("sample.guide-lines")) == "安装"
                && !Descendants(Card("sample.guide-lines")).OfType<ToggleSwitch>().Single().IsEnabled);

            if (services.Modules.Status.Any(status => status.Id == "inkcanvas.easytier"))
            {
                var dependency = Descendants(Card("inkcanvas.easytier")).OfType<SettingsRow>()
                    .Single(row => row.Description.Contains(Loc.T("settings.extensions.dependency.required"), StringComparison.Ordinal));
                Check("EasyTier settings show the required InkCast version range and capability",
                    dependency.Description.Contains("1.1.0", StringComparison.Ordinal) && dependency.Description.Contains("2.0.0", StringComparison.Ordinal)
                    && dependency.Description.Contains("inkcast.transport.v1", StringComparison.Ordinal)
                    && dependency.Description.Contains(Loc.T("settings.extensions.dependency.ready"), StringComparison.Ordinal));
                var inkCastToggle = Descendants(Card("inkcanvas.inkcast")).OfType<ToggleSwitch>().Single();
                bool previous = inkCastToggle.IsOn;
                Invoke((Button)dependency.Editor);
                Check("locating a required module never changes its enabled preference", inkCastToggle.IsOn == previous);
            }

            var ai = services.Modules.Status.Single(status => status.Id == "inkcanvas.ai-assistant");
            var toggle = Descendants(Card(ai.Id)).OfType<ToggleSwitch>().Single();
            toggle.IsOn = false;
            Check("native toggle keeps restart persistence", services.ExtensionPreferences.DisabledModules.Contains(ai.Id)
                && services.ExtensionStore.Load().DisabledModules.Contains(ai.Id));
            toggle.IsOn = true;
            var settingsAction = Buttons(Card(ai.Id)).Single(button => AutomationProperties.GetName(button) == ai.Name + "设置 · AI 助手");
            Invoke(settingsAction); await Task.Delay(80);
            var workspace = Descendants(settings.Content).OfType<WindowWorkspace>().Single();
            Check("card settings opens its plugin page and supports back", workspace.SelectedPage == "AI 助手"
                && workspace.GoBack() && workspace.SelectedPage == "模块与插件");
            Invoke(Buttons(Card("inkcanvas.library")).Single(button => AutomationProperties.GetName(button) == "文稿库"));
            for (int attempt = 0; attempt < 100 && !shell.OpenWindows.Any(window => window.GetType().Name == "LibraryWindow"); attempt++) await Task.Delay(30);
            var library = shell.OpenWindows.FirstOrDefault(window => window.GetType().Name == "LibraryWindow");
            Check("card window action opens the matching plugin", library is not null);
            library?.Close();
            var originalCard = Card(ai.Id);
            SetUpdate("IsBusy", true); SetUpdate("ActiveId", ai.Id); Refresh();
            await WaitForAsync(() => !Update(ai.Id).IsEnabled);
            await Task.Delay(120);
            Check("progress without catalog changes preserves the active card", ReferenceEquals(Card(ai.Id), originalCard));
            Check("download state updates the matching card and disables installation", Label(Update(ai.Id)) == "正在准备" && !Update(ai.Id).IsEnabled
                && Cards().SelectMany(Buttons).Where(button => AutomationProperties.GetName(button).EndsWith("下载与更新", StringComparison.Ordinal)).All(button => !button.IsEnabled));
            SetUpdate("IsBusy", false); SetUpdate("ActiveId", null);
            services.ExtensionInstalls.Results.Add(new("inkcanvas.library", false, "diagnostic download failure"));
            Refresh(); await Task.Delay(80);
            Check("retry stays on the failed plugin card", Label(Update("inkcanvas.library")) == "重新下载" && Update("inkcanvas.library").IsEnabled);
            services.ExtensionInstalls.Results.Clear();
            typeof(ExtensionInstallStore).GetField("_pending", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(services.ExtensionInstalls,
                new[] { new PendingExtension("inkcanvas.library", "文稿库", "99.0.0", RepositoryExtensionKind.Module, "diagnostic", Array.Empty<UpdateFile>()) });
            Refresh();
            await WaitForAsync(() => Cards().Any(card => AutomationProperties.GetAutomationId(card) == "extension-card-inkcanvas.library"
                && Descendants(card).OfType<TextBlock>().Any(text => text.Text.Contains("99.0.0 待重启生效"))));
            Check("pending restart state appears on the same card", Label(Update("inkcanvas.library")) == "待重启" && !Update("inkcanvas.library").IsEnabled
                && Descendants(Card("inkcanvas.library")).OfType<TextBlock>().Any(text => text.Text.Contains("99.0.0 待重启生效")));
            Check("plugin commands remain searchable after regrouping", settings.SearchSettings("文稿库").Any(entry => entry.Category == "模块与插件"));
        }
        catch (Exception ex) { Environment.ExitCode = 1; checks.Add(new { check = "plugin management regression exception", passed = false, error = ex.ToString() }); }
        finally
        {
            settings?.Close();
            foreach (var window in shell.OpenWindows.Where(window => window.GetType().Name == "LibraryWindow").ToArray()) window.Close();
            await File.WriteAllTextAsync(Path.Combine(directory, "plugin-management.json"), JsonSerializer.Serialize(checks, new JsonSerializerOptions { WriteIndented = true }));
            shell.Dispose(); Application.Current.Exit();
        }

        void Check(string name, bool passed)
        {
            if (!passed) Environment.ExitCode = 1;
            checks.Add(new { check = name, passed });
        }
        async Task CheckCanvasIntegrationAsync()
        {
            shell.ToggleBoard();
            await Task.Delay(300);
            var board = shell.OpenWindows.OfType<BoardWindow>().Single();
            const BindingFlags privateFields = BindingFlags.Instance | BindingFlags.NonPublic;
            var touchpad = typeof(BoardWindow).GetField("_touchpad", privateFields).GetValue(board);
            Check("WinUI board initialized the native DirectManipulation viewport",
                typeof(PrecisionTouchpad).GetField("_viewport", privateFields).GetValue(touchpad) is not null);
            var controller = board.CurrentController;
            controller.Tool = InkTool.Select;
            var state = new
            {
                Axes = false, Grid = false,
                Objects = new[] { new { Label = "A", Definition = "(0,0)", ShowSlider = false },
                    new { Label = "u", Definition = "0", ShowSlider = true } }
            };
            using var stateBytes = new MemoryStream();
            using (var gzip = new GZipStream(stateBytes, CompressionLevel.Fastest, leaveOpen: true))
                JsonSerializer.Serialize(gzip, state);
            string definition = "construction-v2:" + Convert.ToBase64String(stateBytes.ToArray());
            var construction = ShapeGenerator.Stroke(new StrokeAttributes(), new(12, 12), new(87, 44));
            construction.ShapeSource = new(Guid.NewGuid(), "inkcanvas.geometry-construction", definition);
            construction.ObjectFrame = new SelectionFrame(new Rect(0, 0, 1000, 750), Matrix3x2.CreateScale(.5f));
            controller.Document.Add(construction);
            controller.Selection.Add(construction);
            controller.ToggleShapeEditing();
            var handles = controller.InlineShapeHandles;
            Check($"inserted geometry exposes a free point and a slider (found {handles.Count})",
                handles.Count == 2 && handles[1].TrackStart is not null);
            if (handles.Count == 2)
            {
                var originalHandle = handles[0].Position;
                var initial = Vector2.Transform(originalHandle, controller.ViewTransform);
                var start = new OverlayPointer(391, initial.X, initial.Y, .5f, 0, 0, OverlayPointerKind.Mouse, 100);
                controller.OnPointerDown(start);
                controller.OnPointerMove(start with { X = initial.X + 32, TimeMs = 132 });
                Check("handle follows the first sample before the geometry kernel returns",
                    Math.Abs(Vector2.Transform(controller.InlineShapeHandles[0].Position, controller.ViewTransform).X - initial.X - 32) < .01f);
                for (uint sample = 1; sample <= 12; sample++)
                    controller.OnPointerMove(start with { X = initial.X + 32 + sample, TimeMs = 132 + sample });
                await Task.Delay(130);
                Check("pending previews cannot move a held handle back to an older sample",
                    Math.Abs(Vector2.Transform(controller.InlineShapeHandles[0].Position, controller.ViewTransform).X - initial.X - 44) < .01f);
                controller.OnPointerCanceled(start with { X = initial.X + 44, TimeMs = 145 });
                await Task.Delay(120);
                Check("cancel drops pending previews without modifying the document or undo history",
                    !controller.HasActiveInteraction && controller.InlineShapeHandles[0].Position == originalHandle
                    && controller.History.UndoCount == 0 && ReferenceEquals(controller.Document.Strokes.Single(), construction));
                start = start with { Id = 392, TimeMs = 150 };
                controller.OnPointerDown(start);
                controller.OnPointerMove(start with { X = initial.X + 32, TimeMs = 152 });
                Check("drag preview updates the handle and stays out of the persisted geometry",
                    controller.InlineShapeHandles[0].Position != originalHandle && ReferenceEquals(controller.Document.Strokes.Single(), construction));
                controller.OnPointerUp(start with { X = initial.X + 40, TimeMs = 155 });
                await WaitForAsync(() => !controller.HasActiveInteraction);
                var committed = controller.Document.Strokes.First();
                Check("geometry drag commits an updated construction in one step",
                    !ReferenceEquals(committed, construction) && controller.History.UndoCount == 1 &&
                    committed.ShapeSource.Definition != definition);
                controller.Undo();
                Check("undo restores the original geometry", ReferenceEquals(controller.Document.Strokes.Single(), construction));
            }
            controller.ClearSelection();
            controller.Document.ReplaceAll([]);
            shell.ToggleBoard();
        }
        ExtensionRelease Release(string id, string version)
        {
            var metadata = ExtensionFeed.Known[id];
            return new(id, metadata.Name, metadata.Description, version, metadata.Kind, services.ExtensionUpdates.HostVersion, "diagnostic",
                new(id + "-" + version + ".zip", "https://github.com/QiXinia/Ink-Canvas-WinUI-HEHS/releases/download/diagnostic/" + id + ".zip", 100, new string('0', 64), null));
        }
        void SetUpdate(string property, object value) => typeof(ExtensionUpdateCoordinator).GetProperty(property).SetValue(services.ExtensionUpdates, value);
        void Refresh() => typeof(SettingsWindow).GetMethod("RefreshRepositoryUpdates", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(settings, null);
        IEnumerable<Border> Cards() => Descendants(settings.Content).OfType<Border>().Where(card => AutomationProperties.GetAutomationId(card).StartsWith("extension-card-", StringComparison.Ordinal));
        Border Card(string id) => Cards().Single(card => AutomationProperties.GetAutomationId(card) == "extension-card-" + id);
        Button Update(string id) => Buttons(Card(id)).Single(button => AutomationProperties.GetName(button).EndsWith("下载与更新", StringComparison.Ordinal));
    }

    private static async Task WaitForAsync(Func<bool> ready)
    {
        for (int attempt = 0; attempt < 150 && !ready(); attempt++) await Task.Delay(20);
    }

    private static string Label(Button button) => button.Content is TextBlock text ? text.Text : button.Content?.ToString();
    private static IEnumerable<Button> Buttons(DependencyObject root) => Descendants(root).OfType<Button>();
    private static bool Fits(FrameworkElement element, FrameworkElement parent)
    {
        var bounds = element.TransformToVisual(parent).TransformBounds(new(0, 0, element.ActualWidth, element.ActualHeight));
        return element.ActualWidth > 0 && bounds.Left >= -1 && bounds.Top >= -1 && bounds.Right <= parent.ActualWidth + 1 && bounds.Bottom <= parent.ActualHeight + 1;
    }
    private static void Invoke(Button button) => ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            foreach (var child in Descendants(VisualTreeHelper.GetChild(root, index))) yield return child;
    }
}
