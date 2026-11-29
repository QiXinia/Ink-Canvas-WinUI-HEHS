using System.Reflection;
using System.Text.Json;
using InkCanvas.App.Services;
using InkCanvas.App.Views;
using InkCanvas.Controls.Controls;
using InkCanvas.Host.Contracts;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace InkCanvas.App.Diagnostics;

internal static class MicaWindowRegression
{
    public static async Task Run(string directory)
    {
        Directory.CreateDirectory(directory);
        var checks = new List<object>();
        using var services = new AppServices(Path.Combine(directory, "settings"));
        services.Settings.Startup.IsAutoUpdate = false;
        services.Settings.PowerPoint.PowerPointSupport = false;
        services.Settings.Automation.MinimumAutomationStrokeNumber = int.MaxValue;
        services.Settings.Appearance.Theme = 1;
        using var shell = new ShellController(services);
        shell.Start(); shell.StartInClickThrough();
        var windows = new List<Window>();
        try
        {
            var settings = new SettingsWindow(services, shell: shell); windows.Add(settings);
            settings.Activate(); settings.SelectCategory("外观选项"); await Task.Delay(200);
            var material = settings.SystemBackdrop;
            for (int index = 0; index < 3; index++)
            {
                var combo = Descendants(settings.Content).OfType<ComboBox>().Single(item => AutomationProperties.GetName(item) == "颜色主题");
                combo.SelectedIndex = index;
                await Task.Delay(180);
                await CheckWindow(settings, "settings-" + index);
                Check("settings rebuild reuses its window material " + index, ReferenceEquals(material, settings.SystemBackdrop));
                var workspaceView = Descendants(settings.Content).OfType<WindowWorkspace>().Single();
                Check("settings card layout exposes Mica between cards " + index,
                    IsTransparent((Brush)workspaceView.Resources["NavigationViewContentBackground"]));
            }
            settings.Close(); windows.Remove(settings);

            services.Settings.Appearance.Theme = 1;
            foreach (var window in new Window[]
            {
                new YesOrNoWindow("确认样式", theme: 1),
                new NoticeWindow("通知样式", "通知正文", 2),
                new NamesInputWindow(1, directory),
                new InfoWindow("更新日志", "# 更新日志", 2),
                UpdateWindow.Notice("软件更新", "当前已是最新版本", default, 1),
            })
            {
                windows.Add(window);
                window.Activate();
                await Task.Delay(80);
                await CheckWindow(window, window.GetType().Name);
                window.Close(); windows.Remove(window);
            }
            services.Modules.GetExport<IVisualizerService>()?.Open();
            var visualizer = shell.OpenWindows.Single(window => window.GetType().Name == "VisualizerWindow");
            windows.Add(visualizer);
            await CheckWindow(visualizer, "visualizer");
            visualizer.Close(); windows.Remove(visualizer);

            var pdf = services.Modules.GetExport<IPdfWorkspaceService>() ?? throw new InvalidOperationException("PDF module missing");
            string fixture = Path.Combine(directory, "material.pdf");
            pdf.GetType().Assembly.GetType("InkCanvas.Modules.Pdf.PdfDiagnostics", true)!
                .GetMethod("CreateFixture", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, new object[] { fixture, 2 });
            var open = pdf.OpenAsync(fixture);
            var opening = shell.OpenWindows.OfType<IDocumentWorkspace>().Single();
            var openingFrame = (WindowFrame)opening.Window.Content;
            Check("first PDF opens in a lightweight native workspace", opening.Controller is null
                && !Descendants(openingFrame).OfType<InkSurface>().Any());
            await open; await Task.Delay(250);
            var workspace = shell.OpenWindows.OfType<IDocumentWorkspace>().Single(); windows.Add(workspace.Window);
            Check("first PDF loads into the same window and frame", ReferenceEquals(opening, workspace)
                && ReferenceEquals(openingFrame, workspace.Window.Content) && workspace.Controller is not null);
            await CheckWindow(workspace.Window, "pdf-light");
            services.Settings.Appearance.Theme = 2; workspace.ApplySettings(); await Task.Delay(100);
            await CheckWindow(workspace.Window, "pdf-dark");
            Check("PDF page gaps keep a solid surface alongside Mica chrome", Descendants(workspace.Window.Content).OfType<InkSurface>().Single().Parent
                is Grid { Background: SolidColorBrush { Color.A: 255 } });
            string replacement = Path.Combine(directory, "replacement.pdf");
            File.Copy(fixture, replacement);
            var controller = workspace.Controller;
            var canceledReplacement = pdf.OpenAsync(replacement);
            Check("replacing PDF shows progress in the current workspace", shell.OpenWindows.OfType<IDocumentWorkspace>().Single() == workspace);
            await workspace.CloseAsync();
            await canceledReplacement.WaitAsync(TimeSpan.FromSeconds(5));
            Check("canceling replacement restores the same PDF and ink controller", workspace.Controller == controller
                && ReferenceEquals(workspace, shell.OpenWindows.OfType<IDocumentWorkspace>().Single())
                && !Descendants(workspace.Window.Content).OfType<ProgressBar>().Any(progress => AutomationProperties.GetName(progress) == "PDF 操作进度"));
            await pdf.OpenAsync(replacement).WaitAsync(TimeSpan.FromSeconds(5));
            windows.Remove(workspace.Window);
            var next = shell.OpenWindows.OfType<IDocumentWorkspace>().Single();
            windows.Add(next.Window);
            Check("successful replacement leaves one initialized PDF window", next.Window.Title.StartsWith("replacement.pdf", StringComparison.Ordinal)
                && next.Controller is not null && !ReferenceEquals(workspace, next));
            await next.CloseAsync(); windows.Remove(next.Window);
            var canceledOpen = pdf.OpenAsync(fixture);
            var canceledWindow = shell.OpenWindows.OfType<IDocumentWorkspace>().Single();
            await canceledWindow.CloseAsync();
            await canceledOpen.WaitAsync(TimeSpan.FromSeconds(5));
            Check("canceling first PDF open releases its loading window", !shell.OpenWindows.OfType<IDocumentWorkspace>().Any());

            var geometry = services.Modules.GetExport<IAnalyticGeometryService>() ?? throw new InvalidOperationException("Geometry module missing");
            geometry.Open(); await Task.Delay(350);
            var workbench = shell.OpenWindows.Single(item => item.GetType().Name == "GeometryWorkbenchWindow"); windows.Add(workbench);
            await CheckWindow(workbench, "geometry-dark");
            WindowChrome.ApplyTheme(workbench, 1); await Task.Delay(100);
            await CheckWindow(workbench, "geometry-light");
            workbench.Close(); windows.Remove(workbench);
            var legacyType = geometry.GetType().Assembly.GetType("InkCanvas.Modules.AnalyticGeometry.GeometryWindow", true)!;
            var editor = (Window)Activator.CreateInstance(legacyType, shell.CanvasToolsTestHost)!; windows.Add(editor);
            editor.Activate(); await Task.Delay(180);
            await CheckWindow(editor, "geometry-editor-dark");
            editor.Close(); windows.Remove(editor);
        }
        catch (Exception ex) { checks.Add(new { check = "Mica window regression exception", passed = false, error = ex.ToString() }); }
        finally
        {
            foreach (var window in windows.ToArray()) window.Close();
            await File.WriteAllTextAsync(Path.Combine(directory, "mica.json"), JsonSerializer.Serialize(checks, new JsonSerializerOptions { WriteIndented = true }));
            shell.Dispose(); Application.Current.Exit();
        }

        async Task CheckWindow(Window window, string name)
        {
            var frame = (WindowFrame)window.Content;
            Check("native base Mica is installed " + name, window.SystemBackdrop is MicaBackdrop { Kind: MicaKind.Base });
            Check("title and frame reveal the material " + name, IsTransparent(frame.Background) && IsTransparent(frame.Header.Background));
            var body = frame.Children.OfType<FrameworkElement>().Single(element => element != frame.Header);
            var bodyBackground = body is Panel panel ? panel.Background : null;
            Check("window body does not cover the material " + name, IsTransparent(bodyBackground));
            Check("material and title follow the content theme " + name, frame.ActualTheme == body.ActualTheme && frame.Header.ActualTheme == body.ActualTheme);
            // RenderTargetBitmap omits the native backdrop. Paint its neutral fallback for a layout-only image.
            var original = frame.Background;
            frame.Background = new SolidColorBrush(frame.ActualTheme == ElementTheme.Dark ? Color.FromArgb(255, 32, 32, 32) : Color.FromArgb(255, 243, 243, 243));
            try { await BoardWindowRegression.SaveVisual(frame, Path.Combine(directory, name + "-fallback.png")); }
            finally { frame.Background = original; }
            Check("fallback layout capture restores the material surface " + name, IsTransparent(frame.Background));
        }
        void Check(string name, bool passed) => checks.Add(new { check = name, passed });
    }

    private static bool IsTransparent(Brush brush) => brush is null or SolidColorBrush { Color.A: 0 };
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            foreach (var element in Descendants(VisualTreeHelper.GetChild(root, index))) yield return element;
    }
}
