using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Shapes;
using InkCanvas.Features.Board;
using InkCanvas.Features.Board.AiObjects;
using InkCanvas.Host.Contracts;
using InkCanvas.Ink;
using InkCanvas.Ink.Rendering;
using InkCanvas.Pdf;
using InkCanvas.Platform.Interop;
using InkCanvas.Platform.Windows;
using Microsoft.Graphics.Canvas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfDocumentOpenMode = PdfSharp.Pdf.IO.PdfDocumentOpenMode;
using PdfReader = PdfSharp.Pdf.IO.PdfReader;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace InkCanvas.Modules.Pdf;

/// <summary>Runs inside the real WinUI host, including native PDF rasterization and GPU ink.</summary>
public static class PdfDiagnostics
{
    public static async Task RunAsync(IDocumentWorkspaceHost host, string directory)
    {
        Directory.CreateDirectory(directory);
        var checks = new List<object>(); PdfWindow window = null;
        try
        {
            string source = Path.Combine(directory, "classroom.pdf"), saved = Path.Combine(directory, "annotations.pdf");
            CreateFixture(source, 6);
            CreateVectorFixture(Path.Combine(directory, "portable-vector-source.pdf"));
            var inks = CreateInk();
            Dictionary<int, IReadOnlyList<InkStroke>> fixtureInk = null;
            using (var file = await PdfAnnotationFile.OpenAsync(source))
            {
                Check("crop rotation and user unit metadata", file.Pages.Count == 6 && file.Pages[1].NormalizedRotation == 90 && file.Pages[4].UserUnit == 2);
                Check("document bookmarks", file.Bookmarks.Count == 1 && file.Bookmarks[0].PageIndex == 5);
                var pages = Enumerable.Range(0, 5).ToDictionary(index => index, index => (IReadOnlyList<InkStroke>)inks.Select(stroke =>
                {
                    var copy = stroke.Clone();
                    float scale = Math.Min(1, Math.Min(file.Pages[index].DipWidth / inks.Max(item => item.Bounds.Right),
                        file.Pages[index].DipHeight / inks.Max(item => item.Bounds.Bottom))) * .95f;
                    copy.Transform(Matrix3x2.CreateScale(scale)); return copy;
                }).ToArray());
                fixtureInk = pages;
                var saveTime = Stopwatch.StartNew();
                await file.SaveAsync(saved, pages);
                long initialSize = new FileInfo(saved).Length;
                for (int repeat = 0; repeat < 3; repeat++) await file.SaveAsync(saved, pages);
                Check("repeated saves do not accumulate appearances", new FileInfo(saved).Length <= initialSize + 1024, new { bytes = initialSize, saveMilliseconds = saveTime.ElapsedMilliseconds / 4 });
            }
            using (var file = await PdfAnnotationFile.OpenAsync(saved))
            {
                Check("all brush points restore exactly", Enumerable.Range(0, 5).All(index => file.GetInk(index).Count == fixtureInk[index].Count
                    && file.GetInk(index).All(stroke => stroke.Points.SequenceEqual(fixtureInk[index].Single(original => original.Id == stroke.Id).Points))));
                Check("original text remains searchable", (await file.SearchAsync("classroom")).Single().PageIndex == 5);
                await using var raw = await PdfRasterizer.OpenAsync(saved, null, CancellationToken.None);
                var device = CanvasDevice.GetSharedDevice();
                for (int index = 0; index < 5; index++)
                {
                    var geometry = file.Pages[index];
                    var png = await raw.RenderAsync(index, geometry, new(0, 0, geometry.DipWidth, geometry.DipHeight), 1, CancellationToken.None);
                    await File.WriteAllBytesAsync(Path.Combine(directory, "pdf-" + index + ".png"), png);
                    using var native = await BitmapAsync(png, device);
                    using var controller = new InkController(); controller.Document.AddRange(fixtureInk[index]);
                    using var reference = new CanvasRenderTarget(device, (float)native.Size.Width, (float)native.Size.Height, 96);
                    using var scene = new InkSceneRenderer();
                    using (var draw = reference.CreateDrawingSession())
                    {
                        draw.Clear(Microsoft.UI.Colors.White);
                        scene.DrawCommitted(draw, controller, Matrix3x2.CreateScale((float)native.Size.Width / geometry.DipWidth, (float)native.Size.Height / geometry.DipHeight));
                    }
                    await reference.SaveAsync(Path.Combine(directory, "ink-reference-" + index + ".png"), CanvasBitmapFileFormat.Png);
                    byte[] actual = native.GetPixelBytes(), expected = reference.GetPixelBytes();
                    long union = 0, intersection = 0, totalError = 0;
                    for (int p = 0; p < expected.Length; p += 4)
                    {
                        bool a = Math.Min(actual[p], Math.Min(actual[p + 1], actual[p + 2])) < 235;
                        bool b = Math.Min(expected[p], Math.Min(expected[p + 1], expected[p + 2])) < 235;
                        if (a || b) { union++; totalError += Math.Abs(actual[p] - expected[p]) + Math.Abs(actual[p + 1] - expected[p + 1]) + Math.Abs(actual[p + 2] - expected[p + 2]); }
                        if (a && b) intersection++;
                    }
                    double overlap = intersection / (double)Math.Max(1, union), error = totalError / (double)Math.Max(1, union * 3);
                    Check("vector appearance matches native ink page " + index, overlap > .995 && error < 1, new { overlap, meanChannelError = error, rotation = geometry.NormalizedRotation, geometry.UserUnit });
                }
            }
            await CheckMarginRenderingAsync();
            await CheckBoardExportAsync();
            var workspaceFile = await PdfAnnotationFile.OpenAsync(source);
            var rasterizer = await PdfRasterizer.OpenAsync(workspaceFile, CancellationToken.None);
            window = new PdfWindow(host, workspaceFile, rasterizer, () => Task.CompletedTask, () => Task.CompletedTask);
            host.Attach(window); window.Activate();
            // Both the native page cache and thumbnail worker finish asynchronously.
            // Wait for initial rendering before sending any navigation input.
            var startup = System.Diagnostics.Stopwatch.StartNew();
            while (startup.Elapsed < TimeSpan.FromSeconds(5) &&
                (!window.CachedPages.Contains(1) || window.BitmapRenderCount <= window.VisiblePageCount ||
                 window.RealizedThumbnailCount == 0))
                await Task.Delay(50);
            Check("adjacent PDF pages are prefetched before scrolling", window.CachedPages.Contains(1)
                && window.BitmapRenderCount > window.VisiblePageCount, new { window.BitmapRenderCount, pages = window.CachedPages.ToArray() });
            Check("native document workspace exposes its active controller and window", window.Controller is not null && ReferenceEquals(window.Window, window) && window.AppWindow.IsVisible);
            Check("PDF uses shared WinUI title bar and current file title", window.ExtendsContentIntoTitleBar
                && window.Content is Controls.Controls.WindowFrame && FindVisual<TextBlock>(window.Content, "PDF 文档名称").Text == Path.GetFileName(window.FilePath));
            Check("PDF is a normal non-topmost window", window.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter { IsAlwaysOnTop: false }
                && !Platform.Interop.NativeMethods.HasExStyle(WinRT.Interop.WindowNative.GetWindowHandle(window), Platform.Interop.NativeMethods.WS_EX_TOPMOST));
            Check("sidebar generates realized page thumbnails", window.SidebarOpen && window.RealizedThumbnailCount > 0,
                new { thumbnails = window.RealizedThumbnailCount });
            var pageList = FindVisual<ListView>(window.Content, "PDF 页面列表");
            var navigation = FindVisual<SelectorBar>(window.Content, "PDF 导航视图");
            var pageImage = FindVisual<Microsoft.UI.Xaml.Controls.Image>((DependencyObject)pageList.ContainerFromIndex(0), "");
            var landscapeImage = FindVisual<Microsoft.UI.Xaml.Controls.Image>((DependencyObject)pageList.ContainerFromIndex(1), "");
            Check("thumbnail paper follows portrait and landscape page aspect", Math.Abs(pageImage.ActualWidth / pageImage.ActualHeight
                - workspaceFile.Pages[0].DipWidth / workspaceFile.Pages[0].DipHeight) < .001
                && Math.Abs(landscapeImage.ActualWidth / landscapeImage.ActualHeight - workspaceFile.Pages[1].DipWidth / workspaceFile.Pages[1].DipHeight) < .001,
                new { portraitWidth = pageImage.ActualWidth, portraitHeight = pageImage.ActualHeight, landscapeWidth = landscapeImage.ActualWidth, landscapeHeight = landscapeImage.ActualHeight });
            Check("thumbnail pages use the same document scale", Math.Abs(pageImage.ActualWidth / workspaceFile.Pages[0].DipWidth
                - landscapeImage.ActualWidth / workspaceFile.Pages[1].DipWidth) < .001);
            var pageFrame = (Border)pageImage.Parent;
            Check("thumbnail paper frame has no fixed aspect padding", Math.Abs(pageFrame.ActualWidth - pageImage.ActualWidth - 4) < .01
                && Math.Abs(pageFrame.ActualHeight - pageImage.ActualHeight - 4) < .01);
            await Task.Delay(300);
            var pixelsBeforeMargin = await PixelsAsync(pageImage);
            double originalThumbnailWidth = pageImage.ActualWidth, originalThumbnailHeight = pageImage.ActualHeight;
            var outsideInk = new InkStroke(new() { TaperKind = TaperKind.None, BaseWidth = 24 });
            outsideInk.AddPoint(-300, 100); outsideInk.AddPoint(-100, 250); outsideInk.Complete();
            window.Controller.Document.Add(outsideInk);
            await Task.Delay(400);
            var pixelsAfterMargin = await PixelsAsync(pageImage);
            Check("page exterior annotations do not resize or enter document thumbnail", Math.Abs(pageImage.ActualWidth - originalThumbnailWidth) < .01
                && Math.Abs(pageImage.ActualHeight - originalThumbnailHeight) < .01 && pixelsBeforeMargin.SequenceEqual(pixelsAfterMargin),
                new { originalThumbnailWidth, originalThumbnailHeight, pageImage.ActualWidth, pageImage.ActualHeight,
                    before = pixelsBeforeMargin.Length, after = pixelsAfterMargin.Length });
            window.Controller.Document.Remove(outsideInk);
            pageList.ScrollIntoView(pageList.Items[4]); await Task.Delay(400);
            var largePageImage = FindVisual<Microsoft.UI.Xaml.Controls.Image>((DependencyObject)pageList.ContainerFromIndex(4), "");
            Check("thumbnail preserves relative physical page sizes and user units", Math.Abs(largePageImage.ActualWidth / originalThumbnailWidth - 2) < .01
                && Math.Abs(largePageImage.ActualHeight / originalThumbnailHeight - 2) < .01,
                new { width = largePageImage.ActualWidth, height = largePageImage.ActualHeight, originalThumbnailWidth, originalThumbnailHeight });
            pageList.ScrollIntoView(pageList.Items[0]); await Task.Delay(250);
            var searchPrevious = FindVisual<Controls.Controls.TouchIconButton>(window.Content, "上一个搜索结果");
            var searchNext = FindVisual<Controls.Controls.TouchIconButton>(window.Content, "下一个搜索结果");
            var floatingSearch = FindVisual<Border>(window.Content, "PDF 悬浮搜索条");
            Check("search controls remain in a closed non-modal surface", floatingSearch.Visibility == Visibility.Collapsed
                && !searchPrevious.IsEnabled && !searchNext.IsEnabled);
            navigation.SelectedItem = navigation.Items[1];
            Check("contents tab has its own navigation view", pageList.Visibility == Visibility.Collapsed);
            navigation.SelectedItem = navigation.Items[0];
            var saveState = FindVisual<TextBlock>(window.Content, "PDF 保存状态");
            var toolbar = FindVisual<Grid>(window.Content, "PDF 阅读工具栏");
            var readerRoot = (Grid)toolbar.Parent;
            var split = FindVisual<SplitView>(window.Content, "");
            var chrome = (Controls.Controls.WindowFrame)window.Content;
            Check("document reaches the bottom without a fixed status bar", readerRoot.RowDefinitions.Count == 2
                && Grid.GetRow(split) == 1 && Grid.GetRow(toolbar) == 0 && readerRoot.RowDefinitions[0].ActualHeight == 44
                && Math.Abs(split.ActualHeight + toolbar.ActualHeight - readerRoot.ActualHeight) <= 1);
            Check("save state belongs to native title bar", chrome.Header.Content is Grid titleContent
                && ReferenceEquals((saveState.Parent as FrameworkElement)?.Parent, titleContent.Children.OfType<Border>().Single()) && chrome.Header.ActualHeight <= 40);
            window.Controller.Tool = InkTool.Pan;
            var readMode = FindVisual<Controls.Controls.TouchIconButton>(window.Content, "阅读模式");
            Check("read toggle tracks the active PDF tool", readMode.IsSelected);
            window.Controller.Tool = InkTool.Pen;
            await ScreenshotAsync(window, Path.Combine(directory, "pdf-thumbnails.png"));
            float expandedWidth = window.ViewportSize.X;
            window.SetSidebarOpen(false); await Task.Delay(150);
            Check("collapsing sidebar gives its width back to the page", !window.SidebarOpen && window.ViewportSize.X > expandedWidth + 150);
            window.SetSidebarOpen(true); await Task.Delay(150);
            Check("sidebar expands without shifting the page outside viewport", window.SidebarOpen && Math.Abs(window.ViewportSize.X - expandedWidth) < 2);
            var windowSize = window.AppWindow.ClientSize;
            double windowDpi = ((FrameworkElement)window.Content).XamlRoot.RasterizationScale;
            window.AppWindow.ResizeClient(new Windows.Graphics.SizeInt32((int)Math.Ceiling(620 * windowDpi),
                (int)Math.Ceiling(720 * windowDpi))); await Task.Delay(150);
            Check("narrow window folds sidebar to preserve page width", !window.SidebarOpen && window.ViewportSize.X > 550);
            Check("narrow toolbar stays on one compact row", toolbar.ActualHeight == 44);
            window.SetSidebarOpen(true); await Task.Delay(150);
            Check("narrow overlay sidebar has an opaque readable surface", ((SolidColorBrush)split.PaneBackground).Color.A == 255);
            Check("narrow window uses overlay sidebar", window.SidebarOpen && window.ViewportSize.X > 550,
                new { window.SidebarOpen, window.SidebarMode, width = window.ViewportSize.X });
            await ScreenshotAsync(window, Path.Combine(directory, "pdf-narrow-sidebar.png"));
            window.SetSidebarOpen(false); await Task.Delay(80);
            Check("sidebar remains folded on narrow window resize", !window.SidebarOpen);
            window.AppWindow.ResizeClient(windowSize); await Task.Delay(150); window.SetSidebarOpen(true); await Task.Delay(150);

            var toggle = FindVisual<Controls.Controls.TouchIconButton>(window.Content, "显示或隐藏 PDF 侧栏");
            ((IInvokeProvider)new ButtonAutomationPeer(toggle).GetPattern(PatternInterface.Invoke)).Invoke();
            await Task.Delay(180);
            Check("single persistent navigation toggle folds the sidebar", !window.SidebarOpen);
            ((IInvokeProvider)new ButtonAutomationPeer(toggle).GetPattern(PatternInterface.Invoke)).Invoke();
            await Task.Delay(180);
            Check("persistent navigation toggle reopens sidebar", window.SidebarOpen && toggle.IsSelected);
            foreach (int width in new[] { 360, 440, 560, 620, 760, 920, 1120, 1440 })
            {
                window.AppWindow.ResizeClient(new Windows.Graphics.SizeInt32((int)Math.Ceiling(width * windowDpi), (int)Math.Ceiling(760 * windowDpi)));
                await Task.Delay(100);
                var groups = toolbar.Children.OfType<StackPanel>().ToArray();
                var bounds = groups.Select(group => group.TransformToVisual(toolbar).TransformBounds(new(0, 0, group.ActualWidth, group.ActualHeight))).ToArray();
                Check("responsive three-part toolbar has no overlaps " + width,
                    toolbar.ActualHeight == 44 && bounds.All(rect => rect.Left >= -1 && rect.Right <= toolbar.ActualWidth + 1 && rect.Height <= 40)
                    && bounds[0].Right <= bounds[1].Left + 1 && bounds[1].Right <= bounds[2].Left + 1, bounds);
            }
            window.AppWindow.ResizeClient(windowSize); await Task.Delay(150); window.SetSidebarOpen(true); await Task.Delay(150);
            var saveButton = FindVisual<SplitButton>(window.Content, "保存 PDF");
            Check("save split button uses the native save symbol", saveButton.Content is SymbolIcon { Symbol: Symbol.Save }
                && saveButton.Flyout is MenuFlyout saveMenu && saveMenu.Items.OfType<MenuFlyoutItem>().Any(item => item.Text.StartsWith("另存为")));
            Check("reader icon commands use native Fluent codepoints", toggle.IconFont == "Segoe Fluent Icons"
                && FindVisual<Controls.Controls.TouchIconButton>(window.Content, "搜索").Glyph == ((char)Symbol.Find).ToString());
            var pageNumber = FindVisual<TextBox>(window.Content, "PDF 页码");
            Check("page input is compact without spin buttons", pageNumber.ActualWidth <= 50);
            window.Activate();
            bool pageFocused = pageNumber.Focus(FocusState.Programmatic);
            await Task.Delay(60);
            pageNumber.Text = "3";
            bool saveFocused = FindVisual<SplitButton>(window.Content, "保存 PDF").Focus(FocusState.Programmatic);
            await Task.Delay(100);
            Check("page input commits through focus loss", window.PageIndex == 2 && pageNumber.Text == "3",
                new { pageFocused, saveFocused, window.PageIndex, pageNumber.Text });
            window.GoToPage(0);
            var readingButton = FindVisual<Controls.Controls.TouchIconButton>(window.Content, "阅读模式");
            window.Controller.Tool = InkTool.Highlighter;
            ((IInvokeProvider)new ButtonAutomationPeer(readingButton).GetPattern(PatternInterface.Invoke)).Invoke();
            bool enteredReadMode = window.Controller.Tool == InkTool.Pan && readingButton.IsSelected;
            ((IInvokeProvider)new ButtonAutomationPeer(readingButton).GetPattern(PatternInterface.Invoke)).Invoke();
            Check("reading toggle restores the last annotation tool", enteredReadMode && window.Controller.Tool == InkTool.Highlighter && !readingButton.IsSelected);
            window.Controller.Tool = InkTool.Pen;
            var fitButton = FindVisual<Controls.Controls.TouchIconButton>(window.Content, "切换整页或页宽");
            ((IInvokeProvider)new ButtonAutomationPeer(fitButton).GetPattern(PatternInterface.Invoke)).Invoke();
            var widthFitScale = window.Controller.ViewTransform.M11;
            ((IInvokeProvider)new ButtonAutomationPeer(fitButton).GetPattern(PatternInterface.Invoke)).Invoke();
            Check("fit toggle switches width and full page", widthFitScale > window.Controller.ViewTransform.M11);
            var vertical = FindVisual<InkCanvas.Controls.Controls.TouchScrollBar>(window.Content, "PDF 垂直滚动条");
            var horizontal = FindVisual<InkCanvas.Controls.Controls.TouchScrollBar>(window.Content, "PDF 水平滚动条");
            Check("document has 44 DIP scroll bar hit targets on both axes", vertical.ActualWidth >= 44 && horizontal.ActualHeight >= 44
                && vertical.Maximum > 0 && horizontal.IsEnabled == (horizontal.Maximum > .01),
                new { verticalWidth = vertical.ActualWidth, horizontalHeight = horizontal.ActualHeight, verticalRange = vertical.Maximum, horizontalRange = horizontal.Maximum });
            var body = ((Controls.Controls.WindowFrame)window.Content).Children.OfType<Grid>().Single();
            var viewport = (Grid)window.AnnotationSurface.Parent;
            var originalTheme = body.RequestedTheme;
            body.RequestedTheme = ElementTheme.Dark; await Task.Delay(180);
            var darkBackground = (SolidColorBrush)viewport.Background;
            Check("dark PDF page gaps retain a solid background while window uses Mica", window.SystemBackdrop is MicaBackdrop
                && darkBackground.Color == Windows.UI.Color.FromArgb(255, 32, 32, 32) && window.AnnotationSurface.ActualTheme == ElementTheme.Dark);
            Check("dark PDF commands retain readable foreground", ((SolidColorBrush)toggle.ContentForeground).Color == Microsoft.UI.Colors.White);
            await ScreenshotAsync(window, Path.Combine(directory, "pdf-dark-navigation.png"));
            var backdrop = window.SystemBackdrop;
            window.SystemBackdrop = null;
            body.RequestedTheme = ElementTheme.Light; await Task.Delay(180);
            var lightBackground = (SolidColorBrush)viewport.Background;
            Check("light PDF workspace has a solid themed fallback when the backdrop is unavailable", lightBackground.Color == Windows.UI.Color.FromArgb(255, 243, 243, 243));
            await ScreenshotAsync(window, Path.Combine(directory, "pdf-light-navigation.png"));
            window.SystemBackdrop = backdrop;
            body.RequestedTheme = originalTheme;
            window.ApplySettings(); await Task.Delay(150);

            var navigationLayout = new PdfContinuousLayout(workspaceFile.Pages);
            window.GoToPage(0);
            var scrollStart = DocumentPosition();
            window.SmoothScrollBy(new(0, -240));
            Check("wheel scrolling queues a transition without an immediate jump", DocumentPosition() == scrollStart);
            await Task.Delay(80);
            float intermediateScroll = scrollStart.Y - DocumentPosition().Y;
            Check("wheel scrolling renders intermediate positions", intermediateScroll > 1 && intermediateScroll < 240);
            Check("scroll uses cached composition paper and ink", window.UsesNavigationPicture && window.UsesCompositionScroll
                && window.NavigationPictureBytes <= 24_100_000, new { window.NavigationPictureBytes, window.NavigationPictureDraws });
            await Task.Delay(650);
            Check("wheel scrolling settles at target and synchronizes thumb", Math.Abs(scrollStart.Y - DocumentPosition().Y - 240) < 1
                && Math.Abs(vertical.Value - (16 - DocumentPosition().Y)) < 1);
            var scrolledView = DocumentPosition();
            int scrolledPage = window.PageIndex;
            var scrolledSize = window.ViewportSize;
            bool focusedPageNumber = pageNumber.Focus(FocusState.Programmatic);
            bool focusedDocument = window.AnnotationSurface.Focus(FocusState.Programmatic);
            await Task.Delay(120);
            Check("leaving the displayed page number preserves the scrolled position", focusedPageNumber && focusedDocument
                && window.PageIndex == scrolledPage && Vector2.Distance(DocumentPosition(), scrolledView) < 1,
                new { focusedPageNumber, focusedDocument, before = scrolledView.Y, after = DocumentPosition().Y });
            scrolledView = DocumentPosition();
            double scrollValue = vertical.Value;
            bool savedWithoutMoving = await window.SaveAsync();
            await Task.Delay(150);
            Check("refreshing PDF save status preserves the viewport and scroll thumb", savedWithoutMoving
                && window.ViewportSize == scrolledSize && window.PageIndex == scrolledPage
                && Vector2.Distance(DocumentPosition(), scrolledView) < 1 && Math.Abs(vertical.Value - scrollValue) < 1);
            vertical.Value = vertical.Maximum; await Task.Delay(150);
            Check("vertical scrollbar reaches the final page", window.PageIndex == workspaceFile.Pages.Count - 1
                && Math.Abs(vertical.Value - vertical.Maximum) < 1);
            window.GoToPage(0);
            window.Controller.ViewTransform *= Matrix3x2.CreateScale(3, window.ViewportSize / 2);
            window.Controller.NotifyElementsChanged(); await Task.Delay(100);
            horizontal.Value = horizontal.Maximum; await Task.Delay(100);
            Check("horizontal scrollbar pans a zoomed document without leaving page bounds", horizontal.Maximum > 0
                && Math.Abs(DocumentPosition().X - (window.ViewportSize.X - navigationLayout.Width * MathF.Sqrt(window.Controller.ViewTransform.GetDeterminant()) - 16)) < 1);

            window.Controller.Tool = InkTool.Pen;
            // Keep both rails above the shell's transparent ink window during native input.
            var railPresenter = (Microsoft.UI.Windowing.OverlappedPresenter)window.AppWindow.Presenter;
            bool wasTopmost = railPresenter.IsAlwaysOnTop;
            railPresenter.IsAlwaysOnTop = true;
            try
            {
                window.Activate();
                await CheckTouchScrollbar(vertical, verticalAxis: true);
                await CheckTouchScrollbar(horizontal, verticalAxis: false);
            }
            finally { railPresenter.IsAlwaysOnTop = wasTopmost; }

            async Task CheckTouchScrollbar(TouchScrollBar bar, bool verticalAxis)
            {
                string axis = verticalAxis ? "vertical" : "horizontal";
                bar.Value = 0;
                await Task.Delay(150);
                var before = DocumentPosition();
                double startValue = bar.Value;
                int page = window.PageIndex;
                int inkCount = window.Controller.Document.Count;
                bool held = false, cached = false;
                // Use the rail edge, outside the centered visual thumb.
                Vector2 start = verticalAxis ? new(6, 24) : new(24, 6);
                Vector2 end = start + (verticalAxis ? new Vector2(0, 65) : new Vector2(65, 0));
                var local = new Windows.Foundation.Point(start.X, start.Y);
                var hostPoint = bar.TransformToVisual(null).TransformPoint(local);
                Check(axis + " scrollbar rail is hit-testable outside the visual thumb",
                    VisualTreeHelper.FindElementsInHostCoordinates(hostPoint, bar).Any());
                bool injected = await TryViewportDrag(window, start, end, bar, touch: true, whileHeld: async () =>
                {
                    await Task.Delay(90);
                    held = bar.IsAdjusting && window.PageIndex == page;
                    cached = window.UsesNavigationPicture;
                });
                if (!injected)
                {
                    checks.Add(new { check = axis + " scrollbar touch injection unavailable", available = false,
                        detail = "Windows did not deliver the synthetic touch sequence to this input desktop." });
                    return;
                }
                var after = DocumentPosition();
                Check(axis + " scrollbar accepts touch beside thumb and moves along its axis",
                    held && cached && !bar.IsAdjusting && bar.Value > startValue + 10
                    && (verticalAxis ? after.Y < before.Y - 10 : after.X < before.X - 10)
                    && window.Controller.Document.Count == inkCount && !window.Controller.LiveStrokes.Any(),
                    new { held, cached, startValue, bar.Value, before.X, before.Y, afterX = after.X, afterY = after.Y });
            }

            await TouchNavigationAsync(InkTool.Pen, pinch: false);
            Check("two-finger page drag uses composition cache", window.UsesNavigationPicture);
            var release = DocumentPosition(); await Task.Delay(180);
            Check("single-finger ink mode permits two-finger inertial page scrolling without stray ink", DocumentPosition().Y < release.Y - 8
                && window.Controller.Document.Count == 0 && window.Controller.LiveStrokes.Count() == 0);
            var interrupted = new OverlayPointer(952, 160, 180, .5f, 4, 4, OverlayPointerKind.Touch, 3000);
            window.NavigationInputStarting(interrupted);
            var interruptedAt = DocumentPosition(); await Task.Delay(150);
            Check("new contact stops the previous scroll immediately", Vector2.Distance(DocumentPosition(), interruptedAt) < .01f);
            Check("interrupting inertia restores editable ink surface", !window.UsesNavigationPicture && !window.UsesCompositionScroll);
            await TouchNavigationAsync(InkTool.Pen, pinch: true);
            var pinchRelease = DocumentPosition(); await Task.Delay(180);
            Check("pinch zoom stops without accidental translation momentum", Vector2.Distance(DocumentPosition(), pinchRelease) < .01f);
            await TouchNavigationAsync(InkTool.Pan, pinch: false);
            var handRelease = DocumentPosition(); await Task.Delay(180);
            Check("controller fallback for hand mode retains direct drag", Vector2.Distance(DocumentPosition(), handRelease) < .01f);
            window.GoToPage(0); await Task.Delay(300);
            var burstController = window.Controller;
            var burstPointer = new OverlayPointer(960, 160, 300, .5f, 4, 4, OverlayPointerKind.Touch, 4000);
            window.NavigationInputStarting(burstPointer); burstController.OnPointerDown(burstPointer);
            int viewportBefore = window.ViewportUpdateCount, picturesBefore = window.NavigationPictureDraws;
            var burstTimer = Stopwatch.StartNew();
            for (int sample = 1; sample <= 200; sample++)
            {
                burstPointer = burstPointer with { Y = 300 - sample * .5f, TimeMs = (uint)(4000 + sample) };
                burstController.OnPointerMove(burstPointer);
            }
            long inputMilliseconds = burstTimer.ElapsedMilliseconds;
            Check("coalesced digitizer packets do not update XAML per packet", window.ViewportUpdateCount == viewportBefore);
            await Task.Delay(50);
            Check("burst touch samples share a frame and cached picture", window.UsesNavigationPicture
                && window.ViewportUpdateCount - viewportBefore < 10 && window.NavigationPictureDraws - picturesBefore < 10,
                new { samples = 200, inputMilliseconds, frames = window.ViewportUpdateCount - viewportBefore,
                    pictures = window.NavigationPictureDraws - picturesBefore });
            burstController.OnPointerUp(burstPointer); window.NavigationInputEnded(); await Task.Delay(80);
            Check("hand release restores the live ink surface after cached panning", !window.UsesNavigationPicture && !window.UsesCompositionScroll
                && !window.NavigationHandoverPending);
            // Keep the diagnostic viewer above the shell's screen annotation overlay during injection.
            var presenter = (Microsoft.UI.Windowing.OverlappedPresenter)window.AppWindow.Presenter;
            presenter.IsAlwaysOnTop = true;
            try
            {
                bool sampled = InputDesktopDenied;
                if (sampled)
                {
                    foreach (string test in new[] { "native reader touch drag", "native reader release inertia", "native reader settled rendering",
                        "native reader pinch zoom", "native stationary crop press", "native touch crop auto-scroll",
                        "native wheel during crop", "native mouse marquee auto-scroll" })
                        checks.Add(new { check = test, available = false, detail = "GetCursorPos returned ERROR_ACCESS_DENIED. Testing application gesture logic separately." });
                }
                else await CheckNativeReaderTouchAsync();
                int pageBeforeDragChecks = window.PageIndex;
                var viewBeforeDragChecks = window.Controller.ViewTransform;
                try { await CheckDragSelectionScrollAsync(sampled); }
                finally
                {
                    window.GoToPage(pageBeforeDragChecks);
                    window.Controller.ViewTransform = viewBeforeDragChecks;
                    window.Controller.NotifyElementsChanged();
                }
            }
            finally { presenter.IsAlwaysOnTop = false; }
            window.GoToPage(0); window.Controller.Tool = InkTool.Pen;

            var continuous = new PdfContinuousLayout(workspaceFile.Pages);
            window.GoToPage(0);
            var documentView = continuous.DocumentView(window.PageIndex, window.Controller.ViewTransform);
            float boundary = Vector2.Transform(new(0, continuous[0].Bottom), documentView).Y;
            window.ScrollBy(window.ViewportSize.Y / 2 - boundary);
            await Task.Delay(250);
            Check("continuous viewport shows both pages at a boundary", window.VisiblePageCount >= 2);
            await ScreenshotAsync(window, Path.Combine(directory, "pdf-continuous-boundary.png"));
            documentView = continuous.DocumentView(window.PageIndex, window.Controller.ViewTransform);
            var secondPagePoint = Vector2.Transform(new(workspaceFile.Pages[1].DipWidth / 2, 30), continuous.PageView(1, documentView));
            var secondInput = new OverlayPointer(432, secondPagePoint.X, secondPagePoint.Y, .5f, 0, 0, OverlayPointerKind.Pen, 500);
            window.ActivateTouchedPage(secondInput);
            Check("touching adjacent page rebinds ink without changing document view", window.PageIndex == 1
                && MatrixDistance(documentView, continuous.DocumentView(window.PageIndex, window.Controller.ViewTransform)) < .001f);
            window.Controller.RecognizeShapes = false;
            window.Controller.OnPointerDown(secondInput);
            window.Controller.OnPointerMove(secondInput with { X = secondInput.X + 30, Y = secondInput.Y + 6, TimeMs = 520 });
            window.Controller.OnPointerUp(secondInput with { X = secondInput.X + 50, Y = secondInput.Y + 12, TimeMs = 540 });
            window.Controller.FinishDotAnimations();
            Check("adjacent page annotation has independent history", window.Controller.Document.Count == 1 && window.Controller.History.CanUndo);
            window.Controller.Undo();
            Check("adjacent page undo retains other pages", window.Controller.Document.Count == 0);
            // Exercise the XAML pointer entry point, including InputStarting and page rebinding.
            window.GoToPage(0); await Task.Delay(150);
            window.Controller.Tool = InkTool.Pen;
            window.Controller.RecognizeShapes = false;
            var surface = window.AnnotationSurface;
            float marginScale = (window.ViewportSize.X - 80) / workspaceFile.Pages[0].DipWidth;
            window.Controller.ViewTransform = Matrix3x2.CreateScale(marginScale) * Matrix3x2.CreateTranslation(40, 16);
            window.Controller.NotifyElementsChanged();
            await Task.Delay(80);
            var pageRight = Vector2.Transform(new(workspaceFile.Pages[0].DipWidth, 180), window.Controller.ViewTransform);
            var local = new Vector2(Math.Min(window.ViewportSize.X - 12, pageRight.X + 18), pageRight.Y);
            var screen = surface.TransformToVisual(null).TransformPoint(new(local.X, local.Y));
            var origin = new Platform.Interop.NativeMethods.POINT();
            ClientToScreen(WinRT.Interop.WindowNative.GetWindowHandle(window), ref origin);
            float dpi = (float)surface.XamlRoot.RasterizationScale;
            bool nativeInput = GetCursorPos(out var oldCursor);
            bool inputBegan = false;
            surface.InputBegan += () => inputBegan = true;
            try
            {
                SetCursorPos(origin.X + (int)(screen.X * dpi), origin.Y + (int)(screen.Y * dpi));
                var hit = WindowFromPoint(new Platform.Interop.NativeMethods.POINT { X = origin.X + (int)(screen.X * dpi), Y = origin.Y + (int)(screen.Y * dpi) });
                nativeInput &= GetAncestor(hit, 2) == WinRT.Interop.WindowNative.GetWindowHandle(window);
                if (nativeInput)
                {
                    MouseEvent(2, 0, 0, 0, UIntPtr.Zero); await Task.Delay(40);
                    SetCursorPos(origin.X + (int)(screen.X * dpi), origin.Y + (int)((screen.Y + 30) * dpi)); await Task.Delay(40);
                    MouseEvent(4, 0, 0, 0, UIntPtr.Zero); await Task.Delay(180);
                    window.Controller.FinishDotAnimations();
                }
                if (nativeInput)
                {
                    Check("native pointer can annotate page margin", inputBegan && window.Controller.Document.Count == 1
                        && window.Controller.Document.Strokes[0].Bounds.Right > workspaceFile.Pages[0].DipWidth,
                        new { hit = hit.ToInt64(), window = WinRT.Interop.WindowNative.GetWindowHandle(window).ToInt64(), count = window.Controller.Document.Count,
                            bounds = window.Controller.Document.Bounds, screen, dpi });
                    window.Controller.Undo();
                }
                else
                {
                    checks.Add(new { check = "native pointer margin input unavailable", available = false, detail = "The PDF window is not reachable on the current input desktop. Margin ink is verified through programmatic pointer samples." });
                    var sample = new OverlayPointer(441, local.X, local.Y, .5f, 0, 0, OverlayPointerKind.Pen, 1000);
                    window.ActivateTouchedPage(sample);
                    window.Controller.OnPointerDown(sample);
                    window.Controller.OnPointerMove(sample with { Y = sample.Y + 30, TimeMs = 1030 });
                    window.Controller.OnPointerUp(sample with { Y = sample.Y + 35, TimeMs = 1040 });
                    window.Controller.FinishDotAnimations();
                    Check("page margin input commits to the nearest page without clipping", surface.ContentBounds is null && window.Controller.Document.Count == 1
                        && window.Controller.Document.Strokes[0].Bounds.Right > workspaceFile.Pages[0].DipWidth);
                    window.Controller.Undo();
                }
            }
            finally { if (nativeInput) MouseEvent(4, 0, 0, 0, UIntPtr.Zero); SetCursorPos(oldCursor.X, oldCursor.Y); }
            window.GoToPage(0); await Task.Delay(100);
            var pen = window.Controller; pen.RecognizeShapes = false;
            var first = Vector2.Transform(new(140, 200), pen.ViewTransform);
            var input = new OverlayPointer(431, first.X, first.Y, .5f, 4, 4, OverlayPointerKind.Touch, 1000);
            pen.OnPointerDown(input);
            for (int i = 1; i <= 45; i++)
            {
                var point = Vector2.Transform(new(140 + i * 4, 200 + MathF.Sin(i / 5f) * 24), pen.ViewTransform);
                input = input with { X = point.X, Y = point.Y, TimeMs = (uint)(1000 + i * 6) }; pen.OnPointerMove(input);
            }
            pen.OnPointerUp(input); pen.FinishDotAnimations();
            Check("original touch ink controller commits PDF annotation", pen.Document.Count == 1 && window.IsDirty);
            var expectedPoints = pen.Document.Strokes[0].Points.ToArray();
            window.GoToPage(1); var second = window.Controller;
            window.GoToPage(0);
            Check("page changes restore independent ink and history", !ReferenceEquals(pen, second) && ReferenceEquals(pen, window.Controller) && pen.Document.Count == 1 && second.Document.Count == 0);
            Check("native window save", await window.SaveAsync() && !window.IsDirty);
            Check("title bar reports successful save", saveState.Text == "已保存");
            var concurrentInk = new InkStroke(new() { TaperKind = TaperKind.None });
            concurrentInk.AddPoint(300, 300); concurrentInk.AddPoint(330, 330); concurrentInk.Complete();
            var concurrentSave = window.SaveAsync();
            window.Controller.Document.Add(concurrentInk);
            await concurrentSave;
            Check("editing during a save leaves a truthful unsaved status", window.IsDirty && saveState.Text == "未保存"
                && !window.StatusText.StartsWith("已保存 ·", StringComparison.Ordinal));
            window.Controller.Document.Remove(concurrentInk); await window.SaveAsync();
            using (var restored = await PdfAnnotationFile.OpenAsync(source)) Check("workspace edits persist inside PDF", restored.GetInk(0).Single().Points.SequenceEqual(expectedPoints));
            window.SetSidebarOpen(false); await Task.Delay(100);
            var searchCommand = FindVisual<Controls.Controls.TouchIconButton>(window.Content, "搜索");
            ((IInvokeProvider)new ButtonAutomationPeer(searchCommand).GetPattern(PatternInterface.Invoke)).Invoke();
            await Task.Delay(100);
            float searchViewportWidth = window.ViewportSize.X;
            Check("search opens a floating bar with sidebar unchanged", floatingSearch.Visibility == Visibility.Visible && !window.SidebarOpen);
            await window.SearchAsync("classroom");
            Check("search navigates to highlighted result without expanding sidebar", !window.SidebarOpen && window.SearchResultCount == 1 && window.PageIndex == 5
                && window.ViewportSize.X == searchViewportWidth);
            Check("floating search enables result navigation", searchPrevious.IsEnabled && searchNext.IsEnabled);
            window.SetSidebarOpen(true); navigation.SelectedItem = navigation.Items[2];
            Check("sidebar can show the same search results", FindVisual<ListView>(window.Content, "PDF 搜索结果").Visibility == Visibility.Visible);
            window.NextSearchResult(1); window.NextSearchResult(-1);
            Check("search previous next wraps around results", window.PageIndex == 5);
            await Task.Delay(250); await ScreenshotAsync(window, Path.Combine(directory, "pdf-search.png"));
            var replaced = window.SearchAsync("classroom");
            var replacement = window.SearchAsync("missing classroom phrase");
            await Task.WhenAll(replaced, replacement);
            Check("search clears stale highlights when no match", window.SearchResultCount == 0);
            Check("empty search result disables navigation buttons", !searchPrevious.IsEnabled && !searchNext.IsEnabled);
            var interruptedSearch = window.SearchAsync("classroom");
            await window.SearchAsync("");
            await interruptedSearch;
            Check("clearing search resets transient status and keeps input available", window.SearchResultCount == 0 && !window.StatusText.StartsWith("找到", StringComparison.Ordinal)
                && ReferenceEquals(navigation.SelectedItem, navigation.Items[2]));
            var closeSearch = FindVisual<Controls.Controls.TouchIconButton>(window.Content, "关闭 PDF 搜索");
            ((IInvokeProvider)new ButtonAutomationPeer(closeSearch).GetPattern(PatternInterface.Invoke)).Invoke();
            Check("closing floating search clears highlights and preserves document input", floatingSearch.Visibility == Visibility.Collapsed && window.SearchResultCount == 0);
            navigation.SelectedItem = navigation.Items[0];
            for (int i = 0; i < 16; i++) { window.GoToPage(i % 6); await Task.Delay(40); }
            window.GoToPage(0); await Task.Delay(800);
            Check("preview cache remains bounded", window.PreviewCacheBytes <= 16 * 1024 * 1024 && window.VisiblePreviewBytes <= 104 * 1024 * 1024,
                new { bytes = window.PreviewCacheBytes, visibleBytes = window.VisiblePreviewBytes, workingSet = Process.GetCurrentProcess().WorkingSet64 });
            await ScreenshotAsync(window, Path.Combine(directory, "pdf-window.png"));
            long warmPreviewBytes = window.VisiblePreviewBytes;
            var warmController = window.Controller;
            var warmView = warmController.ViewTransform;
            int warmUndo = warmController.History.UndoCount;
            window.AppWindow.Hide();
            Check("hidden PDF releases page rendering resources", window.ReleaseInactiveResources() && window.VisiblePreviewBytes == 0,
                new { warmPreviewBytes, releasedBytes = warmPreviewBytes });
            Check("hidden PDF releases composition cache", window.NavigationPictureBytes == 0);
            await Task.Delay(200);
            Check("hidden PDF does not recreate page previews", window.VisiblePreviewBytes == 0);
            var restoreTimer = Stopwatch.StartNew();
            window.Activate();
            for (int i = 0; i < 40 && window.VisiblePreviewBytes == 0; i++) await Task.Delay(50);
            Check("restoring PDF preserves page ink undo and view", window.VisiblePreviewBytes > 0
                && ReferenceEquals(window.Controller, warmController) && window.Controller.ViewTransform == warmView
                && window.Controller.History.UndoCount == warmUndo,
                new { milliseconds = restoreTimer.ElapsedMilliseconds, bytes = window.VisiblePreviewBytes });
            window.GoToPage(0);
            await CheckToolbarOverflowAsync(toolbar);
            Check("window closes cleanly", await window.CloseAsync()); window = null;
            CreateFixture(Path.Combine(directory, "many-pages.pdf"), 160);
            using (var large = await PdfAnnotationFile.OpenAsync(Path.Combine(directory, "many-pages.pdf")))
            {
                var watch = Stopwatch.StartNew(); await using var renderer = await PdfRasterizer.OpenAsync(large, CancellationToken.None);
                for (int index = 0; index < 30; index++) await renderer.PreviewAsync(index, large.Pages[index], CancellationToken.None);
                Check("large PDFs render on demand with bounded cache", renderer.CachedBytes <= 16 * 1024 * 1024, new { pages = large.Pages.Count, renderedPages = 30, milliseconds = watch.ElapsedMilliseconds, renderer.CachedBytes });
            }
            var longFile = await PdfAnnotationFile.OpenAsync(Path.Combine(directory, "many-pages.pdf"));
            var longRasterizer = await PdfRasterizer.OpenAsync(longFile, CancellationToken.None);
            window = new PdfWindow(host, longFile, longRasterizer, () => Task.CompletedTask, () => Task.CompletedTask);
            host.Attach(window); window.Activate(); await Task.Delay(100);
            window.Controller.ViewTransform = Matrix3x2.CreateScale(.02f) * Matrix3x2.CreateTranslation(16, 16);
            window.Controller.NotifyElementsChanged(); await Task.Delay(100);
            for (int sample = 0; sample < 80 && window.PreviewWorkerRunning; sample++) await Task.Delay(50);
            int loaded = window.BitmapRenderCount;
            Check("zoomed-out long PDF finishes bounded prefetch without eviction loop", !window.PreviewWorkerRunning
                && window.VisiblePreviewBytes <= 104 * 1024 * 1024 && window.VisiblePageCount > 6,
                new { window.VisiblePageCount, window.VisiblePreviewBytes, loaded });
            await Task.Delay(150);
            Check("settled PDF preview worker stops without further rasterization", !window.PreviewWorkerRunning && window.BitmapRenderCount == loaded);
            await window.CloseAsync(); window = null;
            string fixtures = Path.GetFullPath(Path.Combine(directory, "..", "pdf-fixtures"));
            if (Directory.Exists(fixtures))
            foreach (string path in Directory.GetFiles(fixtures, "*.pdf"))
            {
                using var original = await PdfAnnotationFile.OpenAsync(path);
                await using var before = await PdfRasterizer.OpenAsync(original, CancellationToken.None);
                var preview = await before.PreviewAsync(0, original.Pages[0], CancellationToken.None);
                string output = Path.Combine(directory, Path.GetFileNameWithoutExtension(path) + "-annotated.pdf");
                await original.SaveAsync(output, new Dictionary<int, IReadOnlyList<InkStroke>> { [0] = inks });
                using var reloaded = await PdfAnnotationFile.OpenAsync(output);
                await using var after = await PdfRasterizer.OpenAsync(reloaded, CancellationToken.None);
                var restored = await after.PreviewAsync(0, reloaded.Pages[0], CancellationToken.None);
                using var sourceBitmap = await BitmapAsync(preview, CanvasDevice.GetSharedDevice());
                using var restoredBitmap = await BitmapAsync(restored, CanvasDevice.GetSharedDevice());
                Check("external PDF original content preserved " + Path.GetFileName(path), reloaded.Pages.Count == original.Pages.Count && sourceBitmap.GetPixelBytes().SequenceEqual(restoredBitmap.GetPixelBytes()),
                    new { pages = original.Pages.Count, sourceBytes = new FileInfo(path).Length, savedBytes = new FileInfo(output).Length });
            }
        }
        catch (Exception ex) { checks.Add(new { check = "unhandled PDF regression error", pass = false, detail = ex.ToString() }); }
        finally
        {
            if (window is not null) { window.ForceClose(); await window.Cleanup; }
            await File.WriteAllTextAsync(Path.Combine(directory, "pdf.json"), JsonSerializer.Serialize(checks,
                new JsonSerializerOptions { WriteIndented = true, NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals }));
        }
        void Check(string check, bool pass, object detail = null) => checks.Add(new { check, pass, detail });

        Vector2 DocumentPosition() => window.PageLayout.DocumentView(window.PageLayout.PageAt(window.PageIndex), window.Controller.ViewTransform).Translation;

        async Task CheckDragSelectionScrollAsync(bool sampled)
        {
            string source = sampled ? "programmatic pointer samples: " : "native pointer: ";
            var surface = window.AnnotationSurface;
            var more = FindVisual<Button>(window.Content, "更多 PDF 操作");
            var menu = (MenuFlyout)more.Flyout;
            var start = window.ViewportSize * new Vector2(.4f, .38f);
            var center = window.ViewportSize * new Vector2(.55f, .64f);
            var edge = new Vector2(center.X, window.ViewportSize.Y - 9);
            await OpenRegionToolAsync();
            var confirm = FindVisual<Button>(window.Content, "插入白板");
            var cancel = FindVisual<Button>(window.Content, "取消框选");
            var cancelPeer = (IInvokeProvider)new ButtonAutomationPeer(cancel).GetPattern(PatternInterface.Invoke);
            float before = DocumentPosition().Y;
            bool tap = await DragAsync(edge, edge, touch: true, whileHeld: () => Task.Delay(430));
            Check(source + "holding a stationary touch at the edge does not start PDF auto-scroll", tap && Math.Abs(before - DocumentPosition().Y) < 1,
                new { tap, before, after = DocumentPosition().Y });
            bool touch = await DragAsync(start, edge, touch: true, whileHeld: () => Task.Delay(650));
            float release = DocumentPosition().Y;
            await Task.Delay(250);
            Check(source + "held touch extends a PDF crop while scrolling and stops on release", touch && confirm.IsEnabled && release < before - 60
                && Math.Abs(release - DocumentPosition().Y) < 1, new { touch, before, release, confirm.IsEnabled });
            cancelPeer.Invoke();

            await OpenRegionToolAsync();
            before = DocumentPosition().Y;
            bool wheelHandled = true;
            bool wheel = await DragAsync(start, center, touch: false, whileHeld: async () =>
            {
                if (sampled) wheelHandled = window.ScrollDragWithWheel(new(0, -70));
                else InjectMouseWheel(-120);
                await Task.Delay(160);
            });
            Check(source + "mouse wheel scrolls a captured PDF crop without dropping the selection", wheel && wheelHandled && confirm.IsEnabled
                && Math.Abs(DocumentPosition().Y - before + 70) < 2);
            cancelPeer.Invoke();

            await PositionAsync(InkTool.Select);
            before = DocumentPosition().Y;
            var controller = window.Controller;
            float top = float.NaN;
            float bottom = float.NaN;
            float heldTravel = float.NaN;
            bool mouse = await DragAsync(start, edge, touch: false, whileHeld: async () =>
            {
                await Task.Delay(520);
                if (controller.IsMarqueeSelecting)
                {
                    top = controller.MarqueeBounds.Top;
                    bottom = controller.MarqueeBounds.Bottom;
                    // The edge timer can advance again before the injected release arrives.
                    // Compare both values from the same held frame.
                    heldTravel = DocumentPosition().Y - before;
                }
            }, marquee: true);
            float releasePosition = DocumentPosition().Y;
            await Task.Delay(150);
            Check(source + "mouse edge auto-scrolls a PDF ink marquee with a document-anchored corner", mouse && heldTravel < -60
                && Math.Abs(top - start.Y - heldTravel) < 3 && !controller.IsRegionSelecting
                && Math.Abs(DocumentPosition().Y - releasePosition) < 1,
                new { mouse, heldTravel, top, bottom, edgeY = edge.Y, releasePosition, finalPosition = DocumentPosition().Y });

            async Task<bool> DragAsync(Vector2 from, Vector2 to, bool touch, Func<Task> whileHeld, bool marquee = false)
            {
                if (!sampled) return await TryViewportDrag(window, from, to, surface, touch: touch, whileHeld: whileHeld);

                // Run the window's normal selection, drag timer and composition frame callbacks.
                // Only the OS contacts and pointer capture are substituted on a locked input desktop.
                const uint pointer = 9721;
                if (!marquee)
                {
                    if (!window.BeginRegionDrag(pointer, new(from.X, from.Y), touch, () => true)) return false;
                    bool moved = false, released;
                    try
                    {
                        moved = window.MoveRegionDrag(pointer, new(to.X, to.Y));
                        await whileHeld();
                    }
                    finally { released = window.FinishRegionDrag(pointer, new(to.X, to.Y)); }
                    return moved && released;
                }

                var ink = window.Controller;
                var down = new OverlayPointer(pointer, from.X, from.Y, .5f, 0, 0, OverlayPointerKind.Mouse, 1000);
                window.NavigationInputStarting(down);
                ink.OnPointerDown(down);
                window.BeginInkSelectionScroll(down);
                var movedPointer = down with { X = to.X, Y = to.Y, TimeMs = 1080 };
                try
                {
                    ink.OnPointerMove(movedPointer);
                    window.MoveInkSelectionScroll(movedPointer);
                    await whileHeld();
                    return ink.IsMarqueeSelecting;
                }
                finally
                {
                    window.FinishInkSelectionScroll(pointer, canceled: false);
                    ink.OnPointerUp(movedPointer with { TimeMs = 1720 });
                    window.NavigationInputEnded();
                }
            }

            async Task OpenRegionToolAsync()
            {
                await PositionAsync(InkTool.Pan);
                menu.ShowAt(more);
                await Task.Delay(80);
                var item = menu.Items.OfType<MenuFlyoutItem>().Single(item => item.Text == "框选导入白板");
                ((IInvokeProvider)new MenuFlyoutItemAutomationPeer(item).GetPattern(PatternInterface.Invoke)).Invoke();
                menu.Hide();
                await Task.Delay(100);
            }

            async Task PositionAsync(InkTool tool)
            {
                window.GoToPage(0);
                window.Controller.Tool = tool;
                window.Controller.SelectionMode = Core.Selection.InkSelectionMode.Rectangle;
                float zoom = Math.Max(window.ViewportSize.X / window.PageLayout[0].Width, window.ViewportSize.Y / window.PageLayout[0].Height) * 1.5f;
                window.Controller.ViewTransform = Matrix3x2.CreateScale(zoom) * Matrix3x2.CreateTranslation(16, 16);
                window.Controller.NotifyElementsChanged();
                await Task.Delay(100);
            }
        }

        async Task CheckToolbarOverflowAsync(Grid toolbar)
        {
            var more = FindVisual<Button>(window.Content, "更多 PDF 操作");
            var flyout = (MenuFlyout)more.Flyout;
            var import = FindVisual<SplitButton>(toolbar, "导入画板");
            var zoomIn = FindVisual<Button>(toolbar, "放大");
            var layout = FindVisual<Button>(toolbar, "页面布局与旋转");
            var spacing = FindVisual<Button>(toolbar, "页面空白与分栏");
            var importItem = flyout.Items.OfType<MenuFlyoutItem>().Single(item => item.Text == "按页导入白板");
            var zoomItem = flyout.Items.OfType<MenuFlyoutItem>().Single(item => item.Text == "放大");
            var layoutItem = flyout.Items.OfType<MenuFlyoutSubItem>().Single(item => item.Text == "页面布局与旋转");
            var spacingItem = flyout.Items.OfType<MenuFlyoutSubItem>().Single(item => item.Text == "页面空白与分栏");
            var size = window.AppWindow.ClientSize;
            var dpi = toolbar.XamlRoot.RasterizationScale;
            bool sidebar = window.SidebarOpen;
            try
            {
                window.AppWindow.ResizeClient(new((int)Math.Ceiling(360 * dpi), size.Height));
                await Task.Delay(200);
                var viewport = window.ViewportSize;
                Check("narrow reader routes tools that do not fit into More", toolbar.Visibility == Visibility.Visible
                    && more.Visibility == Visibility.Visible && import.Visibility == Visibility.Collapsed
                    && importItem.Visibility == Visibility.Visible && zoomIn.Visibility == Visibility.Collapsed
                    && zoomItem.Visibility == Visibility.Visible && spacing.Visibility == Visibility.Collapsed
                    && spacingItem.Visibility == Visibility.Visible
                    && (layout.Visibility == Visibility.Visible) != (layoutItem.Visibility == Visibility.Visible));
                flyout.ShowAt(more);
                await Task.Delay(100);
                float scale = ViewScale();
                ((IInvokeProvider)new MenuFlyoutItemAutomationPeer(zoomItem).GetPattern(PatternInterface.Invoke)).Invoke();
                await Task.Delay(100);
                Check("zoom from More uses the reader zoom operation", Math.Abs(ViewScale() - Math.Min(8, scale * 1.25f)) < .01f);
                window.AnnotationSurface.Focus(FocusState.Programmatic);
                await Task.Delay(850);
                Check("the toolbar remains visible after returning to the document", toolbar.Visibility == Visibility.Visible
                    && window.ViewportSize == viewport
                    && FindVisual<Button>(window.Content, "折叠 PDF 工具栏") is null
                    && FindVisual<Button>(window.Content, "展开 PDF 工具栏") is null);
                window.AppWindow.ResizeClient(new((int)Math.Ceiling(1120 * dpi), size.Height));
                await Task.Delay(200);
                Check("widening restores overflow commands to their toolbar positions", import.Visibility == Visibility.Visible
                    && importItem.Visibility == Visibility.Collapsed && zoomIn.Visibility == Visibility.Visible
                    && zoomItem.Visibility == Visibility.Collapsed && spacing.Visibility == Visibility.Visible
                    && spacingItem.Visibility == Visibility.Collapsed && layout.Visibility == Visibility.Visible
                    && layoutItem.Visibility == Visibility.Collapsed);
            }
            finally
            {
                flyout.Hide();
                window.AppWindow.ResizeClient(size);
                await Task.Delay(160);
                window.SetSidebarOpen(sidebar);
                window.GoToPage(0);
                await Task.Delay(150);
            }

            float ViewScale() => MathF.Sqrt(MathF.Abs(window.Controller.ViewTransform.GetDeterminant()));
        }

        async Task CheckNativeReaderTouchAsync()
        {
            window.GoToPage(0);
            window.Activate();
            await Task.Delay(200);
            var surface = window.AnnotationSurface;
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
            var origin = new NativeMethods.POINT();
            bool ready = ClientToScreen(hwnd, ref origin) && NativeMethods.InitializeTouchInjection(2, 3);
            var center = surface.TransformToVisual(null).TransformPoint(new(surface.ActualWidth * .6, surface.ActualHeight * .65));
            double dpi = surface.XamlRoot.RasterizationScale;
            int x = origin.X + (int)Math.Round(center.X * dpi), y = origin.Y + (int)Math.Round(center.Y * dpi);
            var start = new NativeMethods.POINT { X = x, Y = y };
            var fingers = new NativeMethods.POINTER_TOUCH_INFO[1];
            SetContact(0, x, y, 0x10006);
            bool injected = ready && GetAncestor(WindowFromPoint(start), 2) == hwnd && NativeMethods.InjectTouchInput(1, fingers);
            var before = DocumentPosition();
            if (injected)
            {
                try
                {
                    await Task.Delay(80);
                    for (int step = 1; step <= 10; step++)
                    {
                        SetContact(0, x, y - (int)(step * 13 * dpi), 0x20006);
                        injected &= NativeMethods.InjectTouchInput(1, fingers);
                        await Task.Delay(20);
                    }
                    Check("native reader touch drives compositor and moves the document during drag", injected && window.UsesNativeReaderTouch
                        && window.UsesNavigationPicture && DocumentPosition().Y < before.Y - 50,
                        new { injected, native = window.UsesNativeReaderTouch, cached = window.UsesNavigationPicture, before = before.Y, after = DocumentPosition().Y });
                }
                finally
                {
                    fingers[0].pointerInfo.pointerFlags = 0x40000;
                    injected &= NativeMethods.InjectTouchInput(1, fingers);
                }
            }
            else Check("native reader touch injection reaches PDF viewport", false,
                new { ready, error = Marshal.GetLastWin32Error(), hit = GetAncestor(WindowFromPoint(start), 2).ToInt64(), hwnd = hwnd.ToInt64() });
            float release = DocumentPosition().Y;
            await Task.Delay(180);
            Check("native reader touch continues scrolling with release inertia", injected && DocumentPosition().Y < release - 8,
                new { release, after = DocumentPosition().Y });
            await Task.Delay(1400);
            Check("native reader scroll settles and returns to full-resolution rendering", !window.UsesNativeReaderTouch
                && !window.UsesNavigationPicture && !window.NavigationHandoverPending);

            window.GoToPage(0);
            await Task.Delay(100);
            float zoomBefore = window.Controller.ViewTransform.M11;
            fingers = new NativeMethods.POINTER_TOUCH_INFO[2];
            SetContact(0, x - 46, y, 0x10006);
            SetContact(1, x + 46, y, 0x10006);
            bool pinch = ready && fingers.All(finger => GetAncestor(WindowFromPoint(finger.pointerInfo.ptPixelLocation), 2) == hwnd)
                && NativeMethods.InjectTouchInput(2, fingers);
            bool pinchUsedNativeMotion = false;
            if (pinch)
            {
                try
                {
                    await Task.Delay(40);
                    for (int step = 1; step <= 10; step++)
                    {
                        SetContact(0, x - 46 - step * 4, y, 0x20006);
                        SetContact(1, x + 46 + step * 4, y, 0x20006);
                        pinch &= NativeMethods.InjectTouchInput(2, fingers);
                        await Task.Delay(20);
                        pinchUsedNativeMotion |= window.UsesNativeReaderTouch && window.UsesNavigationPicture;
                    }
                }
                finally
                {
                    fingers[0].pointerInfo.pointerFlags = fingers[1].pointerInfo.pointerFlags = 0x40000;
                    pinch &= NativeMethods.InjectTouchInput(2, fingers);
                }
            }
            await Task.Delay(300);
            Check("native reader touch preserves pinch zoom", pinch && pinchUsedNativeMotion && window.Controller.ViewTransform.M11 > zoomBefore * 1.2f,
                new { pinch, pinchUsedNativeMotion, before = zoomBefore, after = window.Controller.ViewTransform.M11 });

            void SetContact(int index, int px, int py, uint flags)
            {
                fingers[index] = new()
                {
                    pointerInfo = new() { pointerType = 2, pointerId = (uint)index, pointerFlags = flags, ptPixelLocation = new() { X = px, Y = py } },
                    touchMask = 1, rcContact = new() { Left = px - 2, Top = py - 2, Right = px + 2, Bottom = py + 2 },
                };
            }
        }

        async Task TouchNavigationAsync(InkTool tool, bool pinch)
        {
            window.GoToPage(0);
            var controller = window.Controller;
            controller.Tool = tool;
            controller.MultiTouchEnabled = false;
            controller.TouchGesturesEnabled = true;
            controller.ConfigureGestures(true, true, false);
            float initialScale = MathF.Sqrt(Math.Abs(controller.ViewTransform.GetDeterminant()));
            var first = new OverlayPointer(950, 160, 300, .5f, 4, 4, OverlayPointerKind.Touch, 2000);
            var second = first with { Id = 951, X = 310 };
            window.NavigationInputStarting(first); controller.OnPointerDown(first);
            window.NavigationInputStarting(second); controller.OnPointerDown(second);
            for (int sample = 1; sample <= 10; sample++)
            {
                await Task.Delay(12);
                first = first with { Y = pinch ? 300 : 300 - sample * 9, TimeMs = (uint)(2000 + sample * 12) };
                second = second with { X = pinch ? 310 + sample * 15 : 310, Y = first.Y, TimeMs = first.TimeMs };
                controller.OnPointerMove(first); controller.OnPointerMove(second);
            }
            controller.OnPointerUp(second); controller.OnPointerUp(first);
            window.NavigationInputEnded();
            if (pinch)
            {
                float finalScale = MathF.Sqrt(Math.Abs(controller.ViewTransform.GetDeterminant()));
                Check("programmatic touch samples expand the PDF at a pinch", finalScale > initialScale * 1.2f, new { initialScale, finalScale });
            }
        }

        async Task CheckBoardExportAsync()
        {
            var board = new BoardService { Background = BoardBackground.White };
            using var exporter = new PdfWorkspaceService(host);
            try
            {
                board.Current.ViewCenter = new(200, 120);
                var pen = new InkStroke(new StrokeAttributes { BaseWidth = 12, Color = InkColor.Red }) { InkLayerIndex = 2 };
                pen.AddPoint(-45, 30, .3f, 0, true, 10, -8);
                pen.AddPoint(160, 45, .8f, 20, true, 20, 15);
                pen.Complete();
                var shape = ShapeGenerator.Generate(ShapeKind.Rectangle, new(80, 70), new(200, 110), new() { BaseWidth = 3 }).Single();
                var filled = new InkStroke(new StrokeAttributes { BaseWidth = 3 })
                {
                    IsRecognizedShape = true,
                    ShapeSource = new ShapeSource(Guid.NewGuid(), "inkcanvas.geometry-construction", "{}") { FilledContourLengths = [4, 4] },
                };
                filled.RestorePoints(new Vector2[] { new(10, 85), new(60, 85), new(60, 125), new(10, 125),
                    new(25, 95), new(25, 115), new(45, 115), new(45, 95) }.Select(point => new InkPoint(point.X, point.Y, .5f, 3, 0)));
                filled.Complete();
                board.Current.Document.AddRange(new[] { pen, shape, filled });
                board.AddNativeBoardObjects(
                    new[] { new BoardTextObject { Content = "板书 AB", Left = 65, Top = 135, Width = 180, Height = 60, BackgroundColor = "#FFF0E0" } },
                    new[] { new BoardFormulaObject { Latex = @"\frac{x^2}{\sqrt{y}}", Left = 270, Top = 145, Width = 90, Height = 65 } }, "export fixture");

                board.InsertPageAfterCurrent();
                board.Current.ViewCenter = new(200, 120);
                using var bitmap = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), 64, 48, 96);
                using (var draw = bitmap.CreateDrawingSession()) draw.Clear(Microsoft.UI.Colors.Blue);
                using var png = new InMemoryRandomAccessStream();
                await bitmap.SaveAsync(png, CanvasBitmapFileFormat.Png);
                png.Seek(0);
                using var reader = new DataReader(png);
                var data = new byte[png.Size];
                await reader.LoadAsync((uint)data.Length);
                reader.ReadBytes(data);
                board.AddImage(new BoardImageAsset { Data = data, Left = 100, Top = 50, Width = 64, Height = 48,
                    Opacity = .5f, Transform = [0, 1, -1, 0, 300, 0] });
                string path = Path.Combine(directory, "board-vector.pdf");
                await exporter.ExportAsync(board, path, entireBoard: true);
                using (var pdf = PdfReader.Open(path, PdfDocumentOpenMode.Modify))
                {
                    var page = pdf.Pages[0];
                    var appearance = page.Annotations[0].Elements.GetDictionary("/AP").Elements.GetDictionary("/N");
                    string artwork = Encoding.ASCII.GetString(page.Contents.CreateSingleContent().Stream.UnfilteredValue);
                    string inkPaths = Encoding.ASCII.GetString(appearance.Stream.UnfilteredValue);
                    Check("board export writes vector text, formula and ink paths", artwork.Contains(" c\n", StringComparison.Ordinal)
                        && inkPaths.Contains(" m\n", StringComparison.Ordinal)
                        && inkPaths.Contains("\nf\n", StringComparison.Ordinal)
                        && page.Elements.GetDictionary("/Resources")?.Elements.GetDictionary("/XObject") is null);
                    var imageResources = pdf.Pages[1].Elements.GetDictionary("/Resources").Elements.GetDictionary("/XObject");
                    var image = imageResources.Elements.GetDictionary(imageResources.Elements.Keys.Single());
                    Check("mixed board PDF embeds individual images with alpha without rasterizing the page",
                        pdf.PageCount == 2 && image.Elements.GetName("/Subtype") == "/Image"
                        && image.Elements.GetInteger("/Width") == 128 && image.Elements.GetInteger("/Height") == 96
                        && image.Elements.GetDictionary("/SMask") is not null);
                }
                using var file = await PdfAnnotationFile.OpenAsync(path);
                var restored = file.GetInk(0).Single(stroke => stroke.Id == pen.Id);
                var delta = restored.Points[0].Position - pen.Points[0].Position;
                Check("board PDF retains pressure, pen width, tilt and its ink layer", restored.InkLayerIndex == pen.InkLayerIndex
                    && restored.Points.Zip(pen.Points).All(pair => Vector2.Distance(pair.First.Position, pair.Second.Position + delta) < .001f
                        && pair.First.Width == pair.Second.Width && pair.First.Pressure == pair.Second.Pressure
                        && Math.Abs(pair.First.TiltX - pair.Second.TiltX) < .001f && Math.Abs(pair.First.TiltY - pair.Second.TiltY) < .001f));
                Check("board PDF fits ink outside the original viewport and preserves editable shapes",
                    restored.Bounds.Left >= 0 && restored.Bounds.Right <= file.Pages[0].DipWidth
                    && pen.Points[0].X == -45
                    && file.GetInk(0).Single(stroke => stroke.Id == shape.Id).ShapeSource?.Geometry?.Kind == ShapeKind.Rectangle);
                var restoredFill = file.GetInk(0).Single(stroke => stroke.Id == filled.Id);
                Check("filled external shape retains both rings from the exported PDF",
                    restoredFill.ShapeSource is { IsFill: true, FilledContourLengths: [4, 4] });
            }
            finally { foreach (var page in board.Pages) page.Dispose(); }
        }

        async Task CheckMarginRenderingAsync()
        {
            string marginSource = Path.Combine(directory, "margin-source.pdf"), marginSaved = Path.Combine(directory, "margin-saved.pdf");
            CreateFixture(marginSource, 5);
            using (var pdf = PdfSharp.Pdf.IO.PdfReader.Open(marginSource, PdfSharp.Pdf.IO.PdfDocumentOpenMode.Modify))
            {
                foreach (PdfPage page in pdf.Pages)
                    page.Contents.AppendContent().CreateStream(Encoding.ASCII.GetBytes("q 0 1 0 rg 0 0 600 800 re f 1 1 1 rg 20 30 560 740 re f 0 0 0 rg 80 100 40 40 re f Q"));
                pdf.Save(marginSource);
            }
            using var file = await PdfAnnotationFile.OpenAsync(marginSource);
            var pages = new Dictionary<int, IReadOnlyList<InkStroke>>();
            for (int index = 0; index < file.Pages.Count; index++)
            {
                var page = file.Pages[index];
                var strokes = new List<InkStroke>();
                foreach (var point in new[] { new Vector2(-40, 200), new(200, -40), new(page.DipWidth + 40, 200), new(200, page.DipHeight + 40) })
                {
                    var stroke = new InkStroke(new StrokeAttributes { BaseWidth = 20, TaperKind = TaperKind.None, Color = InkColor.Red, Nib = PenNib.Ellipse45 });
                    stroke.AddPoint(point.X, point.Y); stroke.AddPoint(point.X + 12, point.Y + 15); stroke.Complete(); strokes.Add(stroke);
                }
                pages[index] = strokes;
            }
            pages = PdfInkSplitter.Distribute(pages, new PdfContinuousLayout(file.Pages));
            await file.SaveAsync(marginSaved, pages);
            using var restored = await PdfAnnotationFile.OpenAsync(marginSaved);
            await using var original = await PdfRasterizer.OpenAsync(file, CancellationToken.None);
            await using var output = await PdfRasterizer.OpenAsync(marginSaved, null, CancellationToken.None);
            var device = CanvasDevice.GetSharedDevice();
            for (int index = 0; index < file.Pages.Count; index++)
            {
                var page = file.Pages[index]; var expanded = restored.Pages[index];
                var offset = PdfPageBleed.InkOffset(page, expanded);
                using var background = await BitmapAsync(await original.RenderAsync(index, page, new(0, 0, page.DipWidth, page.DipHeight), 1, CancellationToken.None), device);
                using var actual = await BitmapAsync(await output.RenderAsync(index, expanded, new(0, 0, expanded.DipWidth, expanded.DipHeight), 1, CancellationToken.None), device);
                using var expected = new CanvasRenderTarget(device, (float)actual.Size.Width, (float)actual.Size.Height, 96);
                using var controller = new InkController(); controller.Document.AddRange(pages[index]);
                using var scene = new InkSceneRenderer();
                var scale = new Vector2((float)actual.Size.Width / expanded.DipWidth, (float)actual.Size.Height / expanded.DipHeight);
                using (var draw = expected.CreateDrawingSession())
                {
                    draw.Clear(Microsoft.UI.Colors.White);
                    draw.DrawImage(background, new Windows.Foundation.Rect(offset.X * scale.X, offset.Y * scale.Y, page.DipWidth * scale.X, page.DipHeight * scale.Y), background.Bounds);
                    scene.DrawCommitted(draw, controller, Matrix3x2.CreateTranslation(offset) * Matrix3x2.CreateScale(scale));
                }
                byte[] a = actual.GetPixelBytes(), b = expected.GetPixelBytes();
                long redUnion = 0, redIntersection = 0, exposedGreen = 0;
                var actualContent = Core.Ink.Rect.Empty;
                var expectedContent = Core.Ink.Rect.Empty;
                int width = (int)actual.SizeInPixels.Width;
                for (int pixel = 0; pixel < a.Length; pixel += 4)
                {
                    bool redA = a[pixel] < 100 && a[pixel + 1] < 100 && a[pixel + 2] > 150;
                    bool redB = b[pixel] < 100 && b[pixel + 1] < 100 && b[pixel + 2] > 150;
                    if (redA || redB) redUnion++;
                    if (redA && redB) redIntersection++;
                    if (a[pixel] < 100 && a[pixel + 1] > 180 && a[pixel + 2] < 100) exposedGreen++;
                    int x = pixel / 4 % width, y = pixel / 4 / width;
                    if (Math.Max(a[pixel], Math.Max(a[pixel + 1], a[pixel + 2])) < 100)
                        actualContent = actualContent.Union(new(x, y, x + 1, y + 1));
                    if (Math.Max(b[pixel], Math.Max(b[pixel + 1], b[pixel + 2])) < 100)
                        expectedContent = expectedContent.Union(new(x, y, x + 1, y + 1));
                }
                double overlap = redIntersection / (double)Math.Max(1, redUnion);
                float contentShift = new[] { Math.Abs(actualContent.Left - expectedContent.Left), Math.Abs(actualContent.Top - expectedContent.Top),
                    Math.Abs(actualContent.Right - expectedContent.Right), Math.Abs(actualContent.Bottom - expectedContent.Bottom) }.Max();
                // Re-rasterizing vector content at a different pixel origin can move an edge by one pixel.
                Check("margin ink and original crop render in place page " + index,
                    overlap > .995 && exposedGreen == 0 && !actualContent.IsEmpty && contentShift <= 2,
                    new { overlap, exposedGreen, contentShift, page.Rotation, page.UserUnit });
                await actual.SaveAsync(Path.Combine(directory, "margin-" + index + ".png"), CanvasBitmapFileFormat.Png);
                await expected.SaveAsync(Path.Combine(directory, "margin-reference-" + index + ".png"), CanvasBitmapFileFormat.Png);
            }
        }
    }

    // A disconnected Remote Desktop session can still render WinUI, but Windows denies desktop input.
    internal static bool InputDesktopDenied => !GetCursorPos(out _) && Marshal.GetLastWin32Error() == 5;

    internal static async Task<bool> TryViewportDrag(PdfWindow window, Vector2 start, Vector2 end, FrameworkElement surface = null,
        bool rightButton = false, bool touch = false, Func<Task> whileHeld = null)
    {
        surface ??= window.AnnotationSurface;
        var transform = surface.TransformToVisual(null);
        var origin = new Platform.Interop.NativeMethods.POINT();
        nint hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
        if (!ClientToScreen(hwnd, ref origin)) return false;
        double dpi = surface.XamlRoot.RasterizationScale;
        var a = ScreenPoint(start);
        var b = ScreenPoint(end);
        if (GetAncestor(WindowFromPoint(a), 2) != hwnd || !GetCursorPos(out var original)) return false;
        if (touch) return await TryTouchAsync();
        uint down = rightButton ? 8u : 2u, up = rightButton ? 16u : 4u;
        bool pressed = false;
        try
        {
            if (!SetCursorPos(a.X, a.Y)) return false;
            await Task.Delay(40);
            if (!GetCursorPos(out var current) || current.X != a.X || current.Y != a.Y || GetAncestor(WindowFromPoint(a), 2) != hwnd) return false;
            MouseEvent(down, 0, 0, 0, UIntPtr.Zero);
            pressed = true;
            await Task.Delay(45);
            for (int i = 1; i <= 4; i++)
            {
                if (!SetCursorPos(a.X + (b.X - a.X) * i / 4, a.Y + (b.Y - a.Y) * i / 4)) return false;
                if (whileHeld is not null) MouseEvent(0x2001, 1, 0, 0, UIntPtr.Zero);
                await Task.Delay(20);
            }
            if (whileHeld is not null) await whileHeld();
            MouseEvent(up, 0, 0, 0, UIntPtr.Zero);
            pressed = false;
            await Task.Delay(120);
            return true;
        }
        finally
        {
            if (pressed) MouseEvent(up, 0, 0, 0, UIntPtr.Zero);
            SetCursorPos(original.X, original.Y);
        }
        Platform.Interop.NativeMethods.POINT ScreenPoint(Vector2 point)
        {
            var view = transform.TransformPoint(new(point.X, point.Y));
            return new() { X = origin.X + (int)Math.Round(view.X * dpi), Y = origin.Y + (int)Math.Round(view.Y * dpi) };
        }

        async Task<bool> TryTouchAsync()
        {
            if (GetAncestor(WindowFromPoint(a), 2) != hwnd || !NativeMethods.InitializeTouchInjection(1, 3)) return false;
            var contact = new NativeMethods.POINTER_TOUCH_INFO[1];
            SetContact(a.X, a.Y, 0x10006);
            if (!NativeMethods.InjectTouchInput(1, contact)) return false;
            bool injected = true;
            try
            {
                await Task.Delay(80);
                if (a.X != b.X || a.Y != b.Y)
                {
                    for (int step = 1; step <= 4; step++)
                    {
                        SetContact(a.X + (b.X - a.X) * step / 4, a.Y + (b.Y - a.Y) * step / 4, 0x20006);
                        injected &= NativeMethods.InjectTouchInput(1, contact);
                        await Task.Delay(20);
                    }
                }
                if (whileHeld is not null)
                {
                    var held = whileHeld();
                    while (!held.IsCompleted)
                    {
                        SetContact(b.X, b.Y, 0x20006);
                        injected &= NativeMethods.InjectTouchInput(1, contact);
                        await Task.WhenAny(held, Task.Delay(40));
                    }
                    await held;
                    await Task.Delay(5);
                }
            }
            finally
            {
                contact[0].pointerInfo.pointerFlags = 0x40000;
                injected &= NativeMethods.InjectTouchInput(1, contact);
            }
            await Task.Delay(120);
            return injected;

            void SetContact(int x, int y, uint flags)
            {
                contact[0] = new()
                {
                    pointerInfo = new() { pointerType = 2, pointerFlags = flags, ptPixelLocation = new() { X = x, Y = y } },
                    touchMask = 1, rcContact = new() { Left = x - 2, Top = y - 2, Right = x + 2, Bottom = y + 2 },
                };
            }
        }
    }

    internal static void InjectMouseWheel(int delta) => MouseEvent(0x0800, 0, 0, unchecked((uint)delta), UIntPtr.Zero);

    [DllImport("user32.dll")] private static extern bool ClientToScreen(nint window, ref Platform.Interop.NativeMethods.POINT point);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(Platform.Interop.NativeMethods.POINT point);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint flags);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool GetCursorPos(out Platform.Interop.NativeMethods.POINT point);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll", EntryPoint = "mouse_event")] private static extern void MouseEvent(uint flags, uint x, uint y, uint data, UIntPtr extra);

    private static float MatrixDistance(Matrix3x2 a, Matrix3x2 b)
        => Vector2.Distance(a.Translation, b.Translation) + Math.Abs(a.M11 - b.M11) + Math.Abs(a.M22 - b.M22);
    private static List<InkStroke> CreateInk()
    {
        var result = new List<InkStroke>();
        foreach (var nib in Enum.GetValues<PenNib>())
        foreach (var taper in new[] { TaperKind.None, TaperKind.Tail, TaperKind.Calligraphy })
        {
            float y = 150 + result.Count * 64;
            var stroke = new InkStroke(new StrokeAttributes { Color = InkColor.Red, BaseWidth = 15, Nib = nib, TaperKind = taper });
            for (int p = 0; p < 140; p++) stroke.AddPoint(90 + p * 3, y + MathF.Sin(p / 12f) * 16, .5f, 1000 + p * 5);
            stroke.Complete(); result.Add(stroke);
        }
        var marker = new InkStroke(new StrokeAttributes { Color = new InkColor(255, 255, 210, 0), BaseWidth = 36, IsHighlighter = true, HighlighterAlpha = 96, Nib = PenNib.Ellipse45 }) { LayerOrder = 2 };
        for (int p = 0; p < 180; p++) marker.AddPoint(100 + MathF.Sin(p / 30f) * 95 + p * 1.8f, 600 + MathF.Cos(p / 18f) * 22, .5f, 1000 + p * 4);
        marker.Complete(); result.Add(marker);
        var dot = new InkStroke(new StrokeAttributes { Color = InkColor.Black, BaseWidth = 20, TaperKind = TaperKind.None }); dot.AddPoint(540, 300); dot.Complete(); result.Add(dot);
        var under = new InkStroke(new StrokeAttributes { Color = InkColor.Black, BaseWidth = 14, TaperKind = TaperKind.None }) { LayerOrder = 1 };
        under.AddPoint(90, 600); under.AddPoint(550, 600); under.Complete(); result.Add(under);
        var longStroke = new InkStroke(new StrokeAttributes { Color = InkColor.Red, BaseWidth = 7, TaperKind = TaperKind.Velocity });
        for (int p = 0; p < 1100; p++) longStroke.AddPoint(100 + p * .4f, 700 + MathF.Sin(p / 22f) * 12, .5f, p * 4);
        longStroke.Complete(); result.Add(longStroke);
        foreach (bool pressure in new[] { false, true })
        {
            var wash = new InkStroke(new StrokeAttributes { BaseWidth = 30, TaperKind = TaperKind.InkWash, InkWashSeed = 137,
                InkWash = pressure ? new(.85f, 62, .7f) : InkWashBrushOptions.Default });
            for (int p = 0; p < 180; p++)
                wash.AddPoint(80 + p * 2.8f, (pressure ? 830 : 62) + MathF.Sin(p * .06f) * 16,
                    .5f + .3f * MathF.Sin(p * .025f), p * 4, pressure, pressure ? 25 : 0, pressure ? -35 : 0);
            wash.Complete(); result.Add(wash);
        }
        return result;
    }
    private static void CreateFixture(string path, int count)
    {
        using var document = new PdfSharp.Pdf.PdfDocument();
        for (int p = 0; p < count; p++)
        {
            var page = document.AddPage(); page.Width = XUnit.FromPoint(600); page.Height = XUnit.FromPoint(800); page.Rotate = (p % 4) * 90;
            page.CropBox = new PdfRectangle(new XRect(20, 30, 560, 740));
            if (p == 4) page.Elements.SetReal("/UserUnit", 2);
            if (p == 5)
            {
                var font = new PdfDictionary(document); font.Elements.SetName("/Type", "/Font"); font.Elements.SetName("/Subtype", "/Type1"); font.Elements.SetName("/BaseFont", "/Helvetica"); document.Internals.AddObject(font);
                var fonts = new PdfDictionary(document); fonts.Elements["/F1"] = font.Reference;
                var resources = new PdfDictionary(document); resources.Elements["/Font"] = fonts; page.Elements["/Resources"] = resources;
                var content = new PdfDictionary(document); content.CreateStream(Encoding.ASCII.GetBytes("BT /F1 20 Tf 70 720 Td (InkCanvas classroom PDF) Tj ET")); document.Internals.AddObject(content); page.Elements["/Contents"] = content.Reference;
                document.Outlines.Add("Classroom", page, true);
            }
        }
        document.Save(path);
    }

    private static void CreateVectorFixture(string path)
    {
        using var document = new PdfSharp.Pdf.PdfDocument();
        for (int index = 1; index <= 2; index++)
        {
            var page = document.AddPage();
            page.Width = XUnit.FromPoint(540);
            page.Height = XUnit.FromPoint(660);
            var font = new PdfDictionary(document);
            font.Elements.SetName("/Type", "/Font");
            font.Elements.SetName("/Subtype", "/Type1");
            font.Elements.SetName("/BaseFont", "/Helvetica");
            document.Internals.AddObject(font);
            var fonts = new PdfDictionary(document);
            fonts.Elements["/F1"] = font.Reference;
            var resources = new PdfDictionary(document);
            resources.Elements["/Font"] = fonts;
            page.Elements["/Resources"] = resources;
            var content = new StringBuilder($"BT /F1 25 Tf 54 580 Td (Portable vector page {index}) Tj ET\n" +
                "0.08 0.32 0.62 rg 54 330 432 170 re f\n0.05 0.51 0.42 RG 0.35 w\n");
            for (int line = 0; line < 100; line++) content.Append($"{54 + line * 4} 120 m {54 + line * 4} 272 l S\n");
            page.Contents.AppendContent().CreateStream(Encoding.ASCII.GetBytes(content.ToString()));
        }
        document.Save(path);
    }

    public static bool VerifyVectorFixtureExport(string path)
    {
        using var pdf = PdfSharp.Pdf.IO.PdfReader.Open(path, PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import);
        var objects = pdf.Internals.GetAllObjects().OfType<PdfDictionary>().ToArray();
        return objects.Any(item => item.Elements.GetName("/Subtype") == "/Form" && item.Stream is not null &&
                Encoding.ASCII.GetString(item.Stream.UnfilteredValue).Contains("Portable vector page 2", StringComparison.Ordinal)) &&
            !objects.Any(item => item.Elements.GetName("/Subtype") == "/Image");
    }
    internal static async Task<CanvasBitmap> BitmapAsync(byte[] bytes, CanvasDevice device)
    {
        using var memory = new InMemoryRandomAccessStream(); using var writer = new DataWriter(memory); writer.WriteBytes(bytes); await writer.StoreAsync(); writer.DetachStream(); memory.Seek(0);
        return await CanvasBitmap.LoadAsync(device, memory, 96);
    }
    internal static async Task ScreenshotAsync(Window window, string path)
    {
        var frame = (Controls.Controls.WindowFrame)window.Content;
        var backdrop = frame.Background;
        frame.Background = new SolidColorBrush(frame.ActualTheme == ElementTheme.Dark ? Windows.UI.Color.FromArgb(255, 32, 32, 32) : Windows.UI.Color.FromArgb(255, 243, 243, 243));
        var bitmap = new RenderTargetBitmap();
        try { await bitmap.RenderAsync(frame); }
        finally { frame.Background = backdrop; }
        var buffer = await bitmap.GetPixelsAsync(); var bytes = new byte[buffer.Length]; DataReader.FromBuffer(buffer).ReadBytes(bytes);
        using var memory = new InMemoryRandomAccessStream(); var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, memory);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)bitmap.PixelWidth, (uint)bitmap.PixelHeight, 96, 96, bytes); await encoder.FlushAsync();
        memory.Seek(0); using var output = File.Create(path); await memory.AsStreamForRead().CopyToAsync(output);
    }

    private static async Task<byte[]> PixelsAsync(FrameworkElement element)
    {
        var bitmap = new RenderTargetBitmap(); await bitmap.RenderAsync(element);
        var buffer = await bitmap.GetPixelsAsync(); var bytes = new byte[buffer.Length]; DataReader.FromBuffer(buffer).ReadBytes(bytes);
        return bytes;
    }

    private static T FindVisual<T>(DependencyObject root, string name) where T : DependencyObject
    {
        if (root is T element && AutomationProperties.GetName(element) == name) return element;
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            if (FindVisual<T>(VisualTreeHelper.GetChild(root, index), name) is { } found) return found;
        return null;
    }
}
