using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using InkCanvas.App.Services;
using InkCanvas.App.Views;
using InkCanvas.Controls.Controls;
using InkCanvas.Host.Contracts;
using InkCanvas.Platform.Interop;
using Microsoft.Graphics.Canvas;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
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
            await CheckVisualizerAsync(visualizer);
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

        async Task CheckVisualizerAsync(Window window)
        {
            string path = Path.Combine(directory, "visualizer-source.png");
            using (var image = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), 640, 400, 96))
            {
                using (var draw = image.CreateDrawingSession())
                {
                    draw.Clear(Microsoft.UI.Colors.DarkSlateGray);
                    draw.FillRectangle(58, 38, 520, 322, Microsoft.UI.Colors.White);
                }
                await image.SaveAsync(path, CanvasBitmapFileFormat.Png);
            }
            await services.AssistantTools.ExecuteAsync("visualizer_open_image", JsonSerializer.SerializeToElement(new { path }), default);
            await Task.Delay(180);
            var surface = Descendants(window.Content).OfType<InkSurface>().Single();
            var ink = surface.Controller;
            var frame = surface.Parent as Grid;
            var media = frame.Children.OfType<Canvas>().First();
            var transform = (MatrixTransform)media.RenderTransform;
            var hwnd = WindowChrome.GetHwnd(window);
            NativeMethods.SetWindowPos(hwnd, NativeMethods.HWND_TOPMOST, 0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
            var bounds = WindowChrome.GetScreenBounds(window, surface);
            int x = bounds.X + bounds.Width / 2, y = bounds.Y + bounds.Height / 2;
            var floatingBar = shell.OpenWindows.Single(item => item.GetType().Name == "FloatingBarWindow");
            bool touchReady = NativeMethods.InitializeTouchInjection(2, 3);
            shell.RefreshDocumentTarget(hwnd);
            var target = shell.CanvasToolsTestHost.CaptureTarget();
            Check("visualizer routes the main toolbar to the selected pane", ReferenceEquals(target.Controller, ink));
            WindowChrome.EnsureAbove(floatingBar);
            var options = Descendants(floatingBar.Content).OfType<TouchIconButton>().Single(button => button.Label == "视频展台");
            var optionsBounds = WindowChrome.GetScreenBounds(floatingBar, options);
            var start = Point(optionsBounds.X + optionsBounds.Width / 2, optionsBounds.Y + optionsBounds.Height / 2);
            var previousBarPosition = floatingBar.AppWindow.Position;
            var toolbarHwnd = WindowChrome.GetHwnd(floatingBar);
            var toolbarHit = GetAncestor(WindowFromPoint(start), 2);
            bool dragged = await TouchAsync([start], [Point(start.X, start.Y - 60)], toolbarHwnd);
            checks.Add(new { check = "visualizer options button can drag the shared toolbar",
                passed = dragged && floatingBar.AppWindow.Position.Y < previousBarPosition.Y - 25,
                dragged, toolbarHit = toolbarHit.ToInt64(), toolbarHwnd = toolbarHwnd.ToInt64(),
                initialY = previousBarPosition.Y, finalY = floatingBar.AppWindow.Position.Y });
            shell.RefreshDocumentTarget(hwnd);
            var pen = Descendants(floatingBar.Content).OfType<TouchIconButton>().Single(button => button.Label == "批注");
            ((IInvokeProvider)new ButtonAutomationPeer(pen).GetPattern(PatternInterface.Invoke)).Invoke();
            await Task.Delay(80);

            int inputCount = 0;
            surface.InputStarted += _ => inputCount++;
            bool wrote = await TouchAsync([Point(x - 32, y)], [Point(x + 32, y + 22)]);
            checks.Add(new { check = "visualizer one-finger touch writes ink on the image", passed = wrote && ink.Document.Count == 1,
                wrote, touchReady, inputCount, strokes = ink.Document.Count, tool = ink.Tool.ToString(), bounds,
                hit = GetAncestor(WindowFromPoint(Point(x - 32, y)), 2).ToInt64(), hwnd = hwnd.ToInt64() });
            var position = ink.ViewTransform;
            var count = ink.Document.Count;
            bool pinched = await TouchAsync([Point(x - 52, y), Point(x + 52, y)],
                [Point(x - 84, y + 15), Point(x + 110, y + 15)]);
            var moved = ink.ViewTransform;
            Check("visualizer pinch zooms and pans in pen mode without leaving ink", pinched && ink.Document.Count == count
                && moved.M11 > position.M11 * 1.25f && moved.M32 != position.M32);
            Check("visualizer media uses the committed ink viewport", Math.Abs(transform.Matrix.M11 - moved.M11) < .0001
                && Math.Abs(transform.Matrix.OffsetX - moved.M31) < .0001 && Math.Abs(transform.Matrix.OffsetY - moved.M32) < .0001);
            if (count != 1) return;
            var stroke = ink.Document.Strokes.Single();
            Guid id = stroke.Id;
            var state = await services.AssistantTools.ExecuteAsync("visualizer_scan_read", JsonSerializer.SerializeToElement(new { }), default);
            using var json = JsonDocument.Parse(state.Text);
            var scanId = json.RootElement.GetProperty("scanId").GetGuid();
            await services.AssistantTools.ExecuteAsync("visualizer_scan_edit",
                JsonSerializer.SerializeToElement(new { action = "correct", scanId, style = "original" }), default);
            var mapped = ink.Document.Strokes.Single();
            Check("visualizer perspective correction keeps ink with the scanned content", mapped.Id == id
                && mapped.Count == stroke.Count && mapped.Points[0].Position != stroke.Points[0].Position);
            var preview = await services.AssistantTools.ExecuteAsync("visualizer_scan_read", JsonSerializer.SerializeToElement(new { preview = true }), default);
            using var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
            using (var writer = new Windows.Storage.Streams.DataWriter(stream))
            {
                writer.WriteBytes(preview.Image);
                await writer.StoreAsync();
                writer.DetachStream();
            }
            stream.Seek(0);
            using var imageWithInk = await CanvasBitmap.LoadAsync(CanvasDevice.GetSharedDevice(), stream);
            var pixel = imageWithInk.GetPixelColors((int)mapped.Points[mapped.Count / 2].X, (int)mapped.Points[mapped.Count / 2].Y, 1, 1).Single();
            Check("visualizer includes the rendered annotation in its PNG", pixel.R > pixel.G + 70 && pixel.R > pixel.B + 70);
            var outside = new Core.Ink.InkStroke(mapped.Attributes.Clone());
            outside.AddPoint(-42, 24);
            outside.AddPoint(-26, 24);
            outside.Complete();
            ink.Document.Add(outside);
            try
            {
                var expanded = await services.AssistantTools.ExecuteAsync("visualizer_scan_read",
                    JsonSerializer.SerializeToElement(new { preview = true }), default);
                using var expandedStream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
                using (var writer = new Windows.Storage.Streams.DataWriter(expandedStream))
                {
                    writer.WriteBytes(expanded.Image);
                    await writer.StoreAsync();
                    writer.DetachStream();
                }
                expandedStream.Seek(0);
                using var expandedImage = await CanvasBitmap.LoadAsync(CanvasDevice.GetSharedDevice(), expandedStream);
                int outsideX = -34 - (int)MathF.Floor(outside.Bounds.Left);
                var outsidePixel = expandedImage.GetPixelColors(outsideX, 24, 1, 1).Single();
                Check("visualizer permits margin ink and expands PNG to preserve it", surface.ContentBounds is null
                    && expandedImage.SizeInPixels.Width > imageWithInk.SizeInPixels.Width
                    && outsidePixel.R > outsidePixel.G + 70 && outsidePixel.R > outsidePixel.B + 70);
            }
            finally { ink.Document.Remove(outside); }
            var correctedState = await services.AssistantTools.ExecuteAsync("visualizer_scan_read", JsonSerializer.SerializeToElement(new { }), default);
            using var correctedJson = JsonDocument.Parse(correctedState.Text);
            Guid correctedScanId = correctedJson.RootElement.GetProperty("scanId").GetGuid();
            int imagesBeforeInsert = services.Board.CurrentImages.Count;
            await services.AssistantTools.ExecuteAsync("visualizer_scan_edit",
                JsonSerializer.SerializeToElement(new { action = "insert", scanId = correctedScanId }), default);
            bool inserted = services.Board.CurrentImages.Count == imagesBeforeInsert + 1;
            Check("visualizer inserts its corrected, annotated image into the whiteboard", inserted);
            if (inserted) services.Board.Current.Undo();

            static NativeMethods.POINT Point(int x, int y) => new() { X = x, Y = y };

            async Task<bool> TouchAsync(NativeMethods.POINT[] start, NativeMethods.POINT[] finish, nint targetWindow = 0)
            {
                if (targetWindow == 0) targetWindow = hwnd;
                if (!touchReady || start.Any(point => GetAncestor(WindowFromPoint(point), 2) != targetWindow)) return false;
                var contacts = new NativeMethods.POINTER_TOUCH_INFO[start.Length];
                SetContacts(0, 0x10006);
                uint length = (uint)contacts.Length;
                bool injected = NativeMethods.InjectTouchInput(length, contacts);
                if (!injected) return false;
                try
                {
                    await Task.Delay(60);
                    for (int step = 1; step <= 6; step++)
                    {
                        SetContacts(step, 0x20006);
                        injected &= NativeMethods.InjectTouchInput(length, contacts);
                        await Task.Delay(24);
                    }
                }
                finally
                {
                    SetContacts(6, 0x40000);
                    injected &= NativeMethods.InjectTouchInput(length, contacts);
                    await Task.Delay(160);
                }
                return injected;

                void SetContacts(int step, uint flags)
                {
                    for (int i = 0; i < start.Length; i++)
                    {
                        int px = start[i].X + (finish[i].X - start[i].X) * step / 6;
                        int py = start[i].Y + (finish[i].Y - start[i].Y) * step / 6;
                        contacts[i] = new()
                        {
                            pointerInfo = new() { pointerType = 2, pointerId = (uint)i, pointerFlags = flags, ptPixelLocation = new() { X = px, Y = py } },
                            touchMask = 1, rcContact = new() { Left = px - 2, Top = py - 2, Right = px + 2, Bottom = py + 2 },
                        };
                    }
                }
            }
        }
        void Check(string name, bool passed) => checks.Add(new { check = name, passed });
    }

    [DllImport("user32.dll")] private static extern nint WindowFromPoint(NativeMethods.POINT point);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint flags);

    private static bool IsTransparent(Brush brush) => brush is null or SolidColorBrush { Color.A: 0 };
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            foreach (var element in Descendants(VisualTreeHelper.GetChild(root, index))) yield return element;
    }
}
