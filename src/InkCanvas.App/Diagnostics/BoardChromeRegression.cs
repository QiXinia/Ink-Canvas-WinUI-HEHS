using System.Runtime.InteropServices;
using System.Text.Json;
using InkCanvas.App.Services;
using InkCanvas.App.Views;
using InkCanvas.Controls.Controls;
using InkCanvas.Features.Board;
using InkCanvas.Ink;
using InkCanvas.Platform.Interop;
using InkCanvas.Platform.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace InkCanvas.App.Diagnostics;

internal static class BoardChromeRegression
{
    public static async Task Run(string directory)
    {
        Directory.CreateDirectory(directory);
        var checks = new List<object>();
        using var services = new AppServices(Path.Combine(directory, "settings"));
        services.Settings.Startup.IsAutoUpdate = false;
        services.Settings.PowerPoint.PowerPointSupport = false;
        services.Settings.Automation.MinimumAutomationStrokeNumber = int.MaxValue;
        services.Settings.Archive.DefaultDirectory = Path.Combine(directory, "archives");
        services.Settings.Archive.AutomaticDirectory = Path.Combine(directory, "automatic");
        using var shell = new ShellController(services);
        shell.Start();
        shell.StartInClickThrough();
        try
        {
            CheckCursor();
            var toolbar = shell.OpenWindows.OfType<FloatingBarWindow>().Single().Bar;
            var desktopLaser = (TouchIconButton)toolbar.GetToolButton(InkTool.Laser);
            var highlighter = toolbar.GetToolButton(InkTool.Highlighter);
            Check("desktop mouse mode shows laser and hides highlighter", shell.Overlay.ClickThrough
                && desktopLaser.Visibility == Visibility.Visible && highlighter.Visibility == Visibility.Collapsed);
            Invoke(desktopLaser);
            await Task.Delay(100);
            Check("desktop laser enters drawing from mouse mode", !shell.Overlay.ClickThrough
                && desktopLaser.IsSelected && highlighter.Visibility == Visibility.Visible
                && services.OverlayInk.Tool == InkTool.Laser);
            shell.ToggleClickThrough();
            Invoke(desktopLaser);
            await Task.Delay(100);
            Check("desktop mouse mode reselects the last-used laser", !shell.Overlay.ClickThrough && desktopLaser.IsSelected);
            Invoke(desktopLaser);
            await Task.Delay(100);
            Check("desktop laser toggles back to pen", services.OverlayInk.Tool == InkTool.Pen && !desktopLaser.IsSelected);
            shell.ToggleClickThrough();

            shell.ToggleBoard();
            await Task.Delay(150);
            var window = shell.OpenWindows.OfType<BoardWindow>().Single();
            var root = (FrameworkElement)window.Content;
            var frame = (WindowFrame)root;
            var controller = window.CurrentController;
            window.SetFullscreen(false);
            await Task.Delay(100);
            Check("windowed board uses native title bar and Mica", window.ExtendsContentIntoTitleBar
                && frame.Header.Visibility == Visibility.Visible && window.SystemBackdrop is MicaBackdrop);
            shell.ToggleSideBoard();
            await Task.Delay(240);
            var sideBoard = shell.OpenWindows.OfType<BoardWindow>().Single(item => item != window);
            var sideRoot = (FrameworkElement)sideBoard.Content;
            Check("side board unfolds as a wide overlay with a compact paging bar", !sideBoard.ExtendsContentIntoTitleBar
                && sideBoard.Content is WindowFrame && sideBoard.SystemBackdrop is MicaBackdrop
                && sideBoard.AppWindow.Size.Width > 1000 && sideBoard.SideBoardBar.Visibility == Visibility.Visible
                && sideBoard.BoardDockVisibility == Visibility.Collapsed,
                new { sideBoard.ExtendsContentIntoTitleBar, sideBoard.AppWindow.Size.Width,
                    bar = sideBoard.SideBoardBar.Visibility.ToString(), dock = sideBoard.BoardDockVisibility.ToString(),
                    frame = sideBoard.Content is WindowFrame, backdrop = sideBoard.SystemBackdrop?.GetType().Name });
            Check("side-board mini bar exposes standalone save", Buttons(sideBoard.SideBoardBar, "保存整个画板…").Length == 1);
            await BoardWindowRegression.SaveVisual(sideRoot, Path.Combine(directory, "side-board-overlay.png"));
            int mainPageCount = services.Board.PageCount;
            Invoke(Buttons(sideBoard.SideBoardBar, "加页").Single());
            await Task.Delay(60);
            Check("compact side-board add creates an independent side-board page", services.Board.PageCount == mainPageCount
                && services.Board.SideBoard.PageCount == 2);
            Invoke(Buttons(root, "加页").First());
            await Task.Delay(60);
            Check("main page controls keep navigating the primary board while the side board stays open",
                services.Board.PageCount == mainPageCount + 1 && services.Board.SideBoard.PageCount == 2
                && shell.IsSideBoardVisible);
            controller = window.CurrentController;
            Invoke(Buttons(root, "激光笔").Single());
            await Task.Delay(60);
            Check("main board toolbar edits the active side board", sideBoard.CurrentController.Tool == InkTool.Laser
                && controller.Tool != InkTool.Laser);
            Invoke(Buttons(sideBoard.SideBoardBar, "收回").Single());
            await Task.Delay(80);
            Check("side board collapses without closing its saved pages", !shell.IsSideBoardVisible
                && services.Board.SideBoard.PageCount == 2);
            shell.HideSideBoard();
            sideBoard.CloseForShutdown();
            window.SetFullscreen(true);
            await Task.Delay(100);
            Check("full screen keeps window frame, canvas and ink state", ReferenceEquals(frame, window.Content)
                && ReferenceEquals(controller, window.CurrentController) && frame.Header.Visibility == Visibility.Collapsed
                && window.AppWindow.Presenter.Kind == Microsoft.UI.Windowing.AppWindowPresenterKind.FullScreen);
            await CheckLaser(root, controller);
            window.SetFullscreen(false);
            var work = WindowChrome.GetWorkArea(window);
            WindowChrome.Place(window, work.X + 24, work.Y + 24, Math.Min(700, work.Width - 48), Math.Min(540, work.Height - 48));
            var windowedPosition = window.AppWindow.Position;
            var windowedSize = window.AppWindow.Size;
            window.SetFullscreen(true);
            window.SetFullscreen(false);
            Check("windowed board restores its native window bounds", window.AppWindow.Position == windowedPosition && window.AppWindow.Size == windowedSize);
            window.SetFullscreen(true);
            foreach (bool regular in new[] { true, false })
            foreach (var background in new[] { BoardBackground.White, BoardBackground.Black })
            {
                services.Settings.Appearance.IsIconRegularStyle = regular;
                services.ApplySettings();
                services.Board.Background = background;
                await Task.Delay(70);
                var add = Buttons(root, "加页");
                Check("all last-page add buttons use document-add icon", add.Length == 3
                    && add.All(button => Icons(button).Single().Text == Glyphs.AddPage));
                var exit = Buttons(root, "退出");
                Check("board selection uses a single selection-frame icon", Buttons(root, "选择") is { Length: 1 } select
                    && Icons(select[0]).Single().Text == Glyphs.Select);
                Check("both exit buttons use sign-out icon", exit.Length == 2
                    && exit.All(button => Icons(button).Single().Text == Glyphs.ExitBoard));
                Check("both font preferences reach board buttons", add.Concat(exit).All(button =>
                    Icons(button).Single().FontFamily.Source == IconFontStyle.Family));
                Check("icons fit their board button cells", add.Concat(exit).All(button =>
                {
                    var host = Descendants(button).OfType<Viewbox>().Single();
                    var bounds = host.TransformToVisual(button).TransformBounds(new(0, 0, host.ActualWidth, host.ActualHeight));
                    return bounds.Left >= -1 && bounds.Top >= -1 && bounds.Right <= button.ActualWidth + 1 && bounds.Bottom <= button.ActualHeight + 1;
                }));
                await BoardWindowRegression.SaveVisual(root, Path.Combine(directory, $"board-{regular}-{background}.png"));
            }

            var allAdd = Buttons(root, "加页");
            foreach (var button in allAdd)
            {
                int before = services.Board.PageCount;
                Invoke(button);
                await Task.Delay(40);
                Check("each last-page add entry inserts one page", services.Board.PageCount == before + 1
                    && services.Board.CurrentIndex == before && ReferenceEquals(window.CurrentController, services.Board.Current));
            }
            services.Board.GoTo(0);
            await Task.Delay(60);
            var next = Buttons(root, "下一页");
            Check("earlier pages restore both next-page icons and labels", next.Length == 2
                && next.All(button => Icons(button).Single().Text == Glyphs.ChevronRight) && Buttons(root, "加页").Length == 1);
            int pages = services.Board.PageCount;
            Invoke(next[0]);
            await Task.Delay(40);
            Check("next-page entry navigates without adding", services.Board.CurrentIndex == 1 && services.Board.PageCount == pages);
            Invoke(Buttons(root, "加页").Single());
            await Task.Delay(40);
            Check("dedicated add inserts after a middle page", services.Board.PageCount == pages + 1 && services.Board.CurrentIndex == 2);

            foreach (bool saveOnExit in new[] { false, true })
            foreach (int entry in new[] { 0, 1 })
            {
                services.Settings.Archive.SaveOnExit = saveOnExit;
                services.ApplySettings();
                window = shell.OpenWindows.OfType<BoardWindow>().Single();
                root = (FrameworkElement)window.Content;
                Draw(window.CurrentController);
                int strokes = services.Board.Current.Document.Count;
                var exit = Buttons(root, "退出")[entry];
                Invoke(exit);
                for (int poll = 0; poll < 100 && shell.OpenWindows.OfType<BoardWindow>().Any(); poll++) await Task.Delay(25);
                Check("exit entry closes board and restores desktop", !shell.OpenWindows.OfType<BoardWindow>().Any()
                    && !services.BoardModeActive && shell.Overlay.Window.IsVisible);
                Check("exit keeps current page contents", services.Board.Current.Document.Count == strokes);
                if (saveOnExit)
                    Check("exit entry saves before closing", services.Archives.LastAutomaticSave is { Reason: "退出白板" } archive
                        && File.Exists(archive.Path) && !services.Archives.HasUnsavedChanges);
                CheckCursor();
                shell.ToggleBoard();
                await Task.Delay(80);
                Check("board reopens after toolbar exit", shell.OpenWindows.OfType<BoardWindow>().Count() == 1
                    && services.Board.Current.Document.Count == strokes);
            }
        }
        catch (Exception error) { Check("board chrome regression exception", false, error.ToString()); }
        finally
        {
            services.Settings.Archive.SaveOnExit = false;
            foreach (var board in shell.OpenWindows.OfType<BoardWindow>().ToArray()) await board.CloseWithArchiveAsync();
            await File.WriteAllTextAsync(Path.Combine(directory, "board-chrome.json"),
                JsonSerializer.Serialize(checks, new JsonSerializerOptions { WriteIndented = true }));
            shell.Dispose();
            Application.Current.Exit();
        }

        void Check(string check, bool passed, object detail = null) => checks.Add(new { check, passed, detail });

        async Task CheckLaser(FrameworkElement root, InkController controller)
        {
            var laser = Buttons(root, "激光笔").Single();
            Invoke(laser);
            await Task.Delay(60);
            Check("board toolbar directly selects the laser tool", controller.Tool == InkTool.Laser
                && Icons(laser).Single().Text == Glyphs.Laser && !string.IsNullOrEmpty(AutomationProperties.GetItemStatus(laser)));

            int documentCount = controller.Document.Count;
            var pointer = new OverlayPointer(27012, 110, 180, .5f, 0, 0, OverlayPointerKind.Mouse, 1000);
            controller.OnPointerDown(pointer);
            for (int i = 1; i <= 170; i++)
                controller.OnPointerMove(pointer with { X = pointer.X + 2 * i });
            controller.OnPointerUp(pointer with { X = 450 });
            int firstStrokeCount = controller.LaserTrail.Count;
            await Task.Delay(500);

            pointer = pointer with { Y = 240 };
            controller.OnPointerDown(pointer);
            await Task.Delay(1000);
            controller.OnPointerMove(pointer with { X = 450 });
            controller.OnPointerUp(pointer with { X = 450 });
            Check("long traces survive and only pen-down starts a new figure", firstStrokeCount == 171
                && controller.LaserTrail.Count == firstStrokeCount + 2
                && controller.LaserTrail.Count(point => point.StartsSegment) == 2);
            await Task.Delay(600);
            Check("all laser strokes are retained after the final release", controller.LaserTrail.Count == firstStrokeCount + 2);
            for (int i = 0; i < 40 && controller.LaserTrail.Count > 0; i++) await Task.Delay(50);
            Check("the entire trail clears without adding document ink", controller.LaserTrail.Count == 0
                && controller.Document.Count == documentCount);
            Invoke(laser);
            await Task.Delay(60);
        }

        void CheckCursor()
        {
            var overlay = shell.Overlay.Window;
            bool clickThrough = overlay.ClickThrough;
            IntPtr original = GetCursor();
            try
            {
                overlay.ClickThrough = false;
                IntPtr arrow = NativeMethods.LoadCursorW(IntPtr.Zero, new(NativeMethods.IDC_ARROW));
                foreach (int inherited in new[] { 32514, 32650 }) // IDC_WAIT / IDC_APPSTARTING
                {
                    NativeMethods.SetCursor(NativeMethods.LoadCursorW(IntPtr.Zero, new(inherited)));
                    var foreground = NativeMethods.GetForegroundWindow();
                    IntPtr handled = NativeMethods.SendMessageW(overlay.Handle, NativeMethods.WM_SETCURSOR, overlay.Handle,
                        new((NativeMethods.WM_MOUSEMOVE << 16) | NativeMethods.HTCLIENT));
                    Check("annotation replaces inherited busy cursor", arrow != IntPtr.Zero && handled == new IntPtr(1) && GetCursor() == arrow, inherited);
                    Check("cursor update keeps annotation no-activate", NativeMethods.GetForegroundWindow() == foreground
                        && NativeMethods.HasExStyle(overlay.Handle, NativeMethods.WS_EX_NOACTIVATE));
                }
                overlay.ClickThrough = true;
                Check("mouse mode retains input pass-through", overlay.ClickThrough);
            }
            finally
            {
                overlay.ClickThrough = clickThrough;
                NativeMethods.SetCursor(original);
            }
        }
    }

    private static void Draw(InkController controller)
    {
        controller.Tool = InkTool.Pen;
        var input = new OverlayPointer(27011, 200, 160, .5f, 0, 0, OverlayPointerKind.Mouse, 1000);
        controller.OnPointerDown(input);
        controller.OnPointerMove(input with { X = 300, Y = 200, TimeMs = 1050 });
        controller.OnPointerUp(input with { X = 330, Y = 200, TimeMs = 1070 });
    }

    private static Button[] Buttons(DependencyObject root, string label) => Descendants(root).OfType<Button>()
        .Where(button => button.Content is Border { Child: Grid }
            && AutomationProperties.GetName(button) == label).ToArray();
    private static IEnumerable<TextBlock> Icons(Button button) => Descendants(button).OfType<TextBlock>()
        .Where(text => text.FontFamily.Source.Contains("FluentSystemIcons", StringComparison.OrdinalIgnoreCase));
    private static void Invoke(Button button) => ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            foreach (var child in Descendants(VisualTreeHelper.GetChild(root, index))) yield return child;
    }
    [DllImport("user32.dll")] private static extern IntPtr GetCursor();
}
