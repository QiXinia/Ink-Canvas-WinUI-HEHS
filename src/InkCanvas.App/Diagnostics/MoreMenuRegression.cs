using System.Text.Json;
using InkCanvas.App.Services;
using InkCanvas.App.Views;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Settings;
using InkCanvas.Features.Ppt;
using InkCanvas.Host.Contracts;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace InkCanvas.App.Diagnostics;

internal static class MoreMenuRegression
{
    public static async Task Run(string directory)
    {
        directory = Path.GetFullPath(directory);
        Directory.CreateDirectory(directory);
        var checks = new List<object>();
        using var services = new AppServices(Path.Combine(directory, "settings"));
        services.Settings.Startup.IsAutoUpdate = false;
        services.Settings.PowerPoint.PowerPointSupport = false;
        services.Settings.Archive.DefaultDirectory = Path.Combine(directory, "documents");
        services.Settings.Archive.SaveOnExit = false;
        services.Settings.Automation.MinimumAutomationStrokeNumber = int.MaxValue;
        bool disabled = Environment.GetCommandLineArgs().Contains("--moremenu-disabled");
        if (disabled)
            foreach (string module in new[] { "inkcanvas.library", "inkcanvas.ai-assistant", "inkcanvas.pdf" })
                services.ExtensionPreferences.DisabledModules.Add(module);
        using var shell = new ShellController(services);
        try
        {
            shell.Start(); shell.StartInClickThrough();
            await Task.Delay(250);
            await CheckBoardMenu();
            var bar = shell.OpenWindows.OfType<FloatingBarWindow>().Single();
            foreach (int theme in new[] { 1, 2 })
            foreach (int scale in new[] { 50, 100, 150, 200 })
            {
                services.Settings.Appearance.Theme = theme;
                services.Settings.Appearance.FloatingBarScale = scale;
                services.ApplySettings();
                bar.Reposition(services.Settings.Appearance.FloatingBarBottomMargin, scale, recenter: false);
                Invoke(Buttons(bar.Bar).Single(button => button.Label == "工具"));
                await Task.Delay(150);
                var panel = bar.GetOpenPanel(BarPanelKind.More);
                var buttons = Buttons(panel.Content).ToArray();
                var labels = buttons.Select(button => button.Label).ToArray();
                Check($"tools precede files and application actions {theme}-{scale}", labels.TakeLast(4)
                    .SequenceEqual(new[] { "保存墨迹", "打开文件", "设置", "退出" }) && labels[0] == "倒计时");
                Check($"desktop menu consolidates insertion and duplicate plugins {theme}-{scale}", labels.Contains("插入")
                    && !labels.Any(label => label is "插入图片" or "插入视频" or "PDF 导入画板" or "AI 助手" or "文稿库" or "指南"));
                Check($"retired classroom tools are absent {theme}-{scale}", !labels.Any(label => label is "课堂工具" or "开始时光机录制" or "时光机录制"));
                Check($"presentation helpers are absent from the menu {theme}-{scale}",
                    !labels.Any(label => label is "课件页导航" or "翻页悬浮窗" or "黑屏 / 恢复"));
                var rows = buttons.GroupBy(button => (StackPanel)button.Parent).Select(group => group.ToArray()).ToArray();
                var footer = rows[^1];
                Check($"more tools use four aligned columns {theme}-{scale}", footer.Length == 4
                    && rows.Take(rows.Length - 2).All(row => row.Length == 4)
                    && rows.All(row => row.Length <= 4 && row.Select((button, column) =>
                        Math.Abs(button.TransformToVisual((UIElement)panel.Content).TransformPoint(default).X
                            - footer[column].TransformToVisual((UIElement)panel.Content).TransformPoint(default).X) < 1).All(aligned => aligned)));
                var menuBounds = WindowChrome.GetScreenBounds(panel, (FrameworkElement)panel.Content);
                var work = WindowChrome.GetWorkArea(panel);
                Check($"four column menu fits the work area {theme}-{scale}", menuBounds.X >= work.X - 1 && menuBounds.Y >= work.Y - 1
                    && menuBounds.X + menuBounds.Width <= work.X + work.Width + 1 && menuBounds.Y + menuBounds.Height <= work.Y + work.Height + 1);
                Check($"PDF viewer remains a tool {theme}-{scale}", disabled || Array.IndexOf(labels, "打开 PDF") is var pdf && pdf >= 0 && pdf < Array.IndexOf(labels, "保存墨迹"));
                await BoardWindowRegression.SaveVisual((FrameworkElement)panel.Content, Path.Combine(directory, $"more-{theme}-{scale}.png"));
                Invoke(buttons.Single(button => button.Label == "插入"));
                await Task.Delay(120);
                var popup = VisualTreeHelper.GetOpenPopupsForXamlRoot(((FrameworkElement)panel.Content).XamlRoot)
                    .Single(item => Buttons(item.Child).Any(button => button.Label == "插入图片"));
                var insert = Buttons(popup.Child).ToArray();
                Check($"insertion opens a secondary menu {theme}-{scale}", insert.Select(button => button.Label)
                    .SequenceEqual(new[] { "插入图片", "插入视频", "插入 PDF" }) && bar.Bar.IsExpanded
                    && insert.Single(button => button.Label == "插入 PDF").IsEnabled == !disabled);
                Invoke(Descendants(popup.Child).OfType<Button>().Single(button => AutomationProperties.GetName(button) == "关闭面板"));
                await Task.Delay(40);
                Check($"closing insertion returns to more tools {theme}-{scale}", bar.Bar.IsExpanded && !popup.IsOpen);
                bar.ClosePanels();
            }

            var updateNavigation = typeof(ShellController).GetMethod("UpdatePptNavigation", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            services.Settings.PowerPoint.IsShowBottomPPTNavigationPanel = true;
            services.Settings.PowerPoint.IsShowSidePPTNavigationPanel = true;
            updateNavigation.Invoke(shell, new object[] { new PptSnapshot { State = PptConnectionState.SlideShow } });
            Check("slideshow state automatically loads four navigation panels", shell.OpenWindows.OfType<PptNavigationWindow>().Count() == 4
                && shell.OpenWindows.OfType<PptNavigationWindow>().All(window => window.AppWindow.IsVisible));
            updateNavigation.Invoke(shell, new object[] { PptSnapshot.Detached });
            Check("ending the slideshow releases navigation panels", !shell.OpenWindows.OfType<PptNavigationWindow>().Any());

            if (!disabled)
            {
                shell.OpenStrokes();
                var library = await LibraryWindow();
                Check("open file enters the library browser", library.GetType().GetProperty("Mode")?.GetValue(library)?.ToString() == "Browse");
                library.Close();
                shell.SaveStrokes();
                library = await LibraryWindow();
                Check("save ink uses the library save window", library.GetType().GetProperty("Mode")?.GetValue(library)?.ToString() == "Save");
                library.Close();
                await Task.Delay(40);
            }

            shell.OpenGuide();
            await Task.Delay(180);
            var settings = shell.OpenWindows.OfType<SettingsWindow>().Single();
            var workspace = Descendants(settings.Content).OfType<WindowWorkspace>().Single();
            Check("guide opens within settings", workspace.SelectedPage == "操作指南" && !shell.OpenWindows.OfType<InfoWindow>().Any());
            Invoke(Descendants(settings.Content).OfType<Button>().Single(button => AutomationProperties.GetName(button) == "快捷键"));
            await Task.Delay(80);
            Check("shortcut settings expose all editable keyboard commands", Descendants(settings.Content).OfType<Button>()
                .Count(button => AutomationProperties.GetName(button)?.StartsWith("修改", StringComparison.Ordinal) == true) == ShortcutSettings.Commands.Count);
            Check("shortcut settings use a top-level navigation page", workspace.SelectedPage == "快捷键"
                && !Descendants(settings.Content).OfType<BreadcrumbBar>().Any());
            Check("back restores the parent guide", workspace.GoBack() && workspace.SelectedPage == "操作指南");
            settings.SelectCategory("书写与选择");
            Check("writing guide participates in settings search", settings.SearchSettings("克隆").Any(entry => entry.Category == "书写与选择"));
            services.Settings.Appearance.Theme = 1;
            services.ApplySettings();
            typeof(SettingsWindow).GetMethod("RebuildContent", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(settings, null);
            await Task.Delay(120);
            workspace = Descendants(settings.Content).OfType<WindowWorkspace>().Single();
            Check("theme changes preserve nested navigation history", workspace.SelectedPage == "书写与选择" && workspace.GoBack()
                && workspace.SelectedPage == "操作指南");
            settings.SelectCategory("快捷键");
            await Task.Delay(80);
            await BoardWindowRegression.SaveVisual((FrameworkElement)settings.Content, Path.Combine(directory, "settings-guide.png"));
            settings.Close();

        }
        catch (Exception ex) { checks.Add(new { check = "more menu exception", passed = false, error = ex.ToString() }); }
        finally
        {
            foreach (var window in shell.OpenWindows.Where(window => window.GetType().Name == "LibraryWindow").ToArray()) window.Close();
            await File.WriteAllTextAsync(Path.Combine(directory, "more-menu.json"), JsonSerializer.Serialize(checks, new JsonSerializerOptions { WriteIndented = true }));
            shell.Dispose(); Application.Current.Exit();
        }
        async Task CheckBoardMenu()
        {
            shell.ToggleBoard();
            await Task.Delay(180);
            var board = shell.OpenWindows.OfType<BoardWindow>().Single();
            var more = Descendants(board.Content).OfType<Button>().First(button => Descendants(button).OfType<TextBlock>().Any(text => text.Text == "更多"));
            var boardPanel = await OpenBoardMore();
            await BoardWindowRegression.SaveVisual((FrameworkElement)boardPanel.Content, Path.Combine(directory, "board-more.png"));
            var boardLabels = Descendants(boardPanel.Content).OfType<Button>().Select(button => ToolTipService.GetToolTip(button)?.ToString())
                .Where(text => text is not null).ToArray();
            Check("board PDF and AI availability follow module preferences", boardLabels.Contains("AI 助手") == !disabled
                && boardLabels.Contains("打开 PDF") == !disabled);
            Check("board exposes one visualizer and one lottery entry", boardLabels.Count(label => label == "视频展台") == 1
                && boardLabels.Count(label => label == "随机点名") == 1 && !boardLabels.Contains("单次抽选"));
            Check("board moves page deletion out of the more menu", boardLabels.Contains("页面管理") && !boardLabels.Contains("删除本页"));
            var tools = (Grid)BoardButton(boardPanel, "计时器").Parent;
            var canvas = (Grid)BoardButton(boardPanel, "全屏").Parent;
            var extensions = (Grid)BoardButton(boardPanel, "视频展台").Parent;
            Check("board tools and canvas align to four touch-sized columns", tools.ColumnDefinitions.Count == 4
                && canvas.ColumnDefinitions.Count == 4 && tools.Children.Concat(canvas.Children).OfType<TouchIconButton>()
                    .All(button => button.ActualWidth >= 76 && button.ActualHeight >= 64)
                && Math.Abs(BoardButton(boardPanel, "计时器").ActualWidth - BoardButton(boardPanel, "全屏").ActualWidth) < 1
                && extensions.ColumnDefinitions.Count == 2);
            Check("board files and settings follow plugin tools", boardLabels.TakeLast(5)
                .SequenceEqual(new[] { "保存墨迹", "打开文件", "文件选项", "设置", "退出" }));
            var pan = (TouchIconButton)BoardButton(boardPanel, "单指拖动");
            var originalTool = board.CurrentController.Tool;
            Invoke(pan);
            await Task.Delay(50);
            Check("board pan shows its active state", pan.IsSelected && board.CurrentController.Tool == InkCanvas.Ink.InkTool.Pan);
            Invoke(pan);
            await Task.Delay(50);
            Check("board pan restores the previous tool", !pan.IsSelected && board.CurrentController.Tool == originalTool);
            if (!disabled)
            {
                Invoke(BoardButton(boardPanel, "打开文件"));
                var library = await LibraryWindow();
                Check("board open file enters the library browser", library.GetType().GetProperty("Mode")?.GetValue(library)?.ToString() == "Browse");
                library.Close();
                boardPanel = await OpenBoardMore();
            }
            Invoke(BoardButton(boardPanel, "文件选项"));
            await Task.Delay(120);
            var fileItems = VisualTreeHelper.GetOpenPopupsForXamlRoot(((FrameworkElement)board.Content).XamlRoot)
                .SelectMany(popup => Descendants(popup.Child).OfType<MenuFlyoutItem>()).Select(item => item.Text).ToArray();
            Check("board file options preserve video and PDF insertion", fileItems.Contains("插入视频") && fileItems.Contains("插入 PDF") == !disabled);
            shell.ToggleBoard();
            await Task.Delay(180);

            async Task<ToolOptionsWindow> OpenBoardMore()
            {
                Invoke(more);
                await Task.Delay(120);
                return board.ToolPanels.Single();
            }
        }
        void Check(string name, bool passed) => checks.Add(new { check = name, passed });
        async Task<Window> LibraryWindow()
        {
            for (int attempt = 0; attempt < 100; attempt++)
            {
                var window = shell.OpenWindows.FirstOrDefault(window => window.GetType().Name == "LibraryWindow");
                if (window is not null && (window.Content as FrameworkElement)?.XamlRoot is not null) return window;
                await Task.Delay(40);
            }
            throw new TimeoutException("Library window did not open.");
        }
    }

    internal static async Task<DependencyObject> OpenInsertionMenu(DependencyObject content)
    {
        Invoke(Buttons(content).Single(button => button.Label == "插入"));
        for (int attempt = 0; attempt < 30; attempt++)
        {
            await Task.Delay(30);
            var popup = VisualTreeHelper.GetOpenPopupsForXamlRoot(((FrameworkElement)content).XamlRoot)
                .FirstOrDefault(item => Buttons(item.Child).Any(button => button.Label == "插入图片"));
            if (popup is not null) return popup.Child;
        }
        throw new TimeoutException("Insertion menu did not open.");
    }

    private static IEnumerable<TouchIconButton> Buttons(DependencyObject root) => Descendants(root).OfType<TouchIconButton>();
    private static Button BoardButton(ToolOptionsWindow panel, string name) =>
        Descendants(panel.Content).OfType<Button>().Single(button => AutomationProperties.GetName(button) == name);
    private static void Invoke(Button button) => ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            foreach (var child in Descendants(VisualTreeHelper.GetChild(root, index))) yield return child;
    }
}
