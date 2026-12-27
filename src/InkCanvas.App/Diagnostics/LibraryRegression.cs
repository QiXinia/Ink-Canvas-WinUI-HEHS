using System.Diagnostics;
using System.Text.Json;
using InkCanvas.App.Services;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Ink;
using InkCanvas.Features.Board;
using InkCanvas.Host.Contracts;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace InkCanvas.App.Diagnostics;

internal static class LibraryRegression
{
    public static async Task Run(string directory)
    {
        directory = Path.GetFullPath(directory);
        Directory.CreateDirectory(directory);
        var checks = new List<object>();
        using var data = new DiagnosticWorkspace();
        using var services = new AppServices(data.Settings);
        services.Settings.Startup.IsAutoUpdate = false; services.Settings.PowerPoint.PowerPointSupport = false;
        services.Settings.Archive.DefaultDirectory = data.Documents;
        services.Settings.Automation.MinimumAutomationStrokeNumber = int.MaxValue;
        Directory.CreateDirectory(services.Settings.Archive.DefaultDirectory);
        bool disabled = Environment.GetCommandLineArgs().Contains("--library-disabled");
        if (disabled) services.ExtensionPreferences.DisabledModules.Add("inkcanvas.library");
        bool formatDisabled = Environment.GetCommandLineArgs().Contains("--library-format-disabled");
        if (formatDisabled) services.ExtensionPreferences.DisabledModules.Add("inkcanvas.format-compatibility");
        bool pdfDisabled = Environment.GetCommandLineArgs().Contains("--library-pdf-disabled");
        if (pdfDisabled) services.ExtensionPreferences.DisabledModules.Add("inkcanvas.pdf");
        const string importer = "inkcanvas.legacy-import";
        bool legacy = Environment.GetCommandLineArgs().Contains("--library-legacy");
        if (legacy) services.ExtensionPreferences.EnabledPlugins.Add(importer);
        using var shell = new ShellController(services); shell.Start(); shell.StartInClickThrough();
        try
        {
            var library = services.Modules.GetExport<IBoardLibraryService>();
            if (disabled)
            {
                Check("disabled library has no export or toolbar command", library is null && !shell.ExtensionCommands.Any(command => command.PluginId == "inkcanvas.library"));
                string standalone = Path.Combine(directory, "without-library.icink");
                await services.Board.SaveBoardAsync(standalone);
                Check("base board storage works without the library plugin", File.Exists(standalone));
                if (Environment.GetCommandLineArgs().Contains("--library-verify-native-picker"))
                {
                    string picked = await services.PickInkSavePathAsync(shell.OpenWindows.First(), "uink-native-picker.icink")
                        .WaitAsync(TimeSpan.FromSeconds(45));
                    if (picked is not null) await services.SaveInkAsync(services.Board, picked, entireBoard: false);
                    Check("system save picker writes the chosen UInk format without the library", picked is not null
                        && Path.GetExtension(picked) == ".uink" && (await services.Modules.GetExport<IBoardFormatExtension>().ReadAsync(picked)).Count == 1, picked);
                }
                if (Environment.GetCommandLineArgs().Contains("--library-verify-native-pdf-picker"))
                {
                    string picked = await services.PickInkSavePathAsync(shell.OpenWindows.First(), "pdf-native-picker.icink")
                        .WaitAsync(TimeSpan.FromSeconds(45));
                    if (picked is not null) await services.SaveInkAsync(services.Board, picked, entireBoard: false);
                    Check("system save picker exports the chosen PDF without the library", BoardFileType.Pdf.Matches(picked)
                        && (await services.PreviewInkAsync(picked, 0, default)).PageCount == 1, picked);
                    shell.OpenStrokes();
                    await Until(() => shell.OpenWindows.Any(win => win.GetType().Name == "PdfWindow"));
                    Check("system open picker opens the PDF editor without the library", true);
                }
                return;
            }
            Check("native library module loaded", library is not null);
            if (library is null) throw new InvalidOperationException(string.Join("\n", services.Modules.Status));
            if (legacy) { await CheckLegacyAsync(); return; }
            shell.ToggleBoard();
            services.Board.Background = BoardBackground.White;
            for (int n = 0; n < 1000; n++)
            {
                var stroke = new InkStroke(new StrokeAttributes { BaseWidth = 4, Color = InkColor.FromPackedArgb(0xFFE24D40) });
                stroke.AddPoint(20 + n % 50 * 20, 20 + n / 50 * 20); stroke.AddPoint(35 + n % 50 * 20, 34 + n / 50 * 20); stroke.Complete();
                services.Board.Current.Document.Add(stroke);
            }
            services.Board.InsertPageAfterCurrent(); services.Board.Background = BoardBackground.Grid;
            var line = new InkStroke(new StrokeAttributes { BaseWidth = 8 }); line.AddPoint(20, 30); line.AddPoint(500, 340); line.Complete(); services.Board.Current.Document.Add(line);
            services.Board.AddMedia(new() { Data = new byte[32 * 1024 * 1024], Name = "large.mp4" });
            string fixture = Path.Combine(services.Settings.Archive.DefaultDirectory, "函数课堂.icink");
            var watch = Stopwatch.StartNew(); await services.Board.SaveBoardAsync(fixture);
            var cover = await BoardPreview.ReadAsync(fixture);
            Check("new package embeds a bounded real cover", cover.Info?.PageCount == 2 && cover.Cover is { Length: > 100 and < 2 * 1024 * 1024 }, new { milliseconds = watch.ElapsedMilliseconds, bytes = cover.Cover?.Length });
            await File.WriteAllBytesAsync(Path.Combine(directory, "embedded-cover.png"), cover.Cover ?? Array.Empty<byte>());
            var secondPage = await BoardService.ReadPagePreviewAsync(fixture, 1);
            Check("on-demand page preview skips a 32 MB video", secondPage.PageCount == 2 && secondPage.Png is { Length: > 100 });
            string sub = Directory.CreateDirectory(Path.Combine(services.Settings.Archive.DefaultDirectory, "数学")).FullName;
            File.Copy(fixture, Path.Combine(sub, "二次函数.icink"), true);
            Check("normal toolbar exposes library command", shell.ExtensionCommands.Any(command => command.PluginId == "inkcanvas.library"));
            library.Open();
            Window window = await LibraryWindowAsync();
            var files = Descendants(window.Content).OfType<GridView>().Single();
            await Until(() => files.Items.Count == 2);
            Check("WinUI library lists folders and whiteboards", files.Items.Count == 2 && Descendants(window.Content).OfType<WindowFrame>().Any()
                && window.SystemBackdrop is MicaBackdrop);
            files.SelectedItem = files.Items.Cast<object>().Single(item => Value(item, "Path") == fixture);
            await Task.Delay(200);
            await BoardWindowRegression.SaveVisual((FrameworkElement)window.Content, Path.Combine(directory, "library-initial.png"));
            var preview = (Image)window.GetType().GetField("_preview", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(window);
            await Until(() => preview.Source is not null);
            Check("selecting a real document displays its preview", preview.Source is not null);
            var selectedEntry = files.SelectedItem;
            Check("default document grid virtualizes thumbnail cards", files.ItemsPanelRoot is ItemsWrapGrid);
            Check("folder breadcrumb exposes clickable ancestry", Descendants(window.Content).OfType<BreadcrumbBar>().Single().ItemsSource is System.Collections.IEnumerable crumbs
                && crumbs.Cast<object>().Count() >= 2);
            Invoke(FindButton(window, "列表视图")); await Task.Delay(150);
            Check("list view retains selection and preview", files.ItemsPanelRoot is ItemsStackPanel && ReferenceEquals(files.SelectedItem, selectedEntry) && preview.Source is not null);
            Invoke(FindButton(window, "紧凑列表")); await Task.Delay(150);
            Check("compact view retains selection without thumbnail loads", files.ItemsPanelRoot is ItemsStackPanel
                && ReferenceEquals(files.SelectedItem, selectedEntry) && preview.Source is not null
                && Field<System.Collections.IDictionary>(window, "_thumbnailLoads").Count == 0
                && files.Items.Cast<object>().All(item => item.GetType().GetProperty("Preview").GetValue(item) is null));
            Invoke(FindButton(window, "缩略图视图")); await Task.Delay(150);
            foreach (int theme in new[] { 1, 2 })
            {
                WindowChrome.ApplyTheme(window, theme); await Task.Delay(150);
                foreach (int width in new[] { 400, 620, 840, 1000, 1420 })
                {
                    double dpi = WindowChrome.GetDpiScale(window);
                    window.AppWindow.Resize(new((int)(width * dpi), (int)(680 * dpi))); await Task.Delay(100);
                    var root = (FrameworkElement)window.Content;
                    var inspector = Field<Border>(window, "_inspectorCard");
                    var content = Field<Grid>(window, "_root");
                    Check($"inspector adapts at {width} theme {theme}", inspector.Visibility == (content.ActualWidth >= 880 ? Visibility.Visible : Visibility.Collapsed));
                    if (width >= 880)
                    {
                        var color = ((SolidColorBrush)inspector.Background).Color;
                        Check($"inspector surface follows theme {theme} at {width}", theme == 1 ? color.R > 200 : color.R < 100);
                    }
                    Check($"search and view controls fit at {width} theme {theme}", new FrameworkElement[]
                        { Field<AutoSuggestBox>(window, "_search"), Field<ComboBox>(window, "_sort"), FindButton(window, "列表视图") }.All(control => Fits(control, root)));
                    Check($"library renders at {width} theme {theme}", await BoardWindowRegression.SaveVisual(root, Path.Combine(directory, $"library-{theme}-{width}.png")));
                    if (width == 620)
                    {
                        Invoke(FindButton(window, "文稿详情"));
                        await Until(() => Field<bool>(window, "_inspectorInFlyout") && Field<Grid>(window, "_inspector").IsLoaded);
                        var floatingInspector = Field<Grid>(window, "_inspector");
                        Check($"compact inspector keeps the selected document theme {theme}", VisualTreeHelper.GetParent(floatingInspector) is not null && preview.Source is not null);
                        await BoardWindowRegression.SaveVisual(floatingInspector, Path.Combine(directory, $"library-inspector-{theme}.png"));
                        window.AppWindow.Resize(new((int)(1000 * dpi), (int)(680 * dpi)));
                        await Until(() => !Field<bool>(window, "_inspectorInFlyout"));
                        Check($"resizing restores the inspector from its flyout theme {theme}", Field<Border>(window, "_inspectorCard").Child == Field<Grid>(window, "_inspector"));
                    }
                }
            }
            for (int iteration = 0; iteration < 3; iteration++)
            {
                window.AppWindow.Resize(new(400, 360)); await Task.Delay(60);
                window.AppWindow.Resize(new(1240, 850)); await Task.Delay(60);
            }
            Check("repeated small-to-large resize keeps preview interactive", preview.Source is not null && FindButton(window, "预览下一页").IsEnabled);
            Invoke(FindButton(window, "预览下一页"));
            await Until(() => Descendants(window.Content).OfType<TextBlock>().Any(text => text.Text == "2 / 2"));
            Check("preview page navigation works", true);
            Invoke(FindButton(window, "收藏"));
            await Task.Delay(150);
            var locations = Descendants(window.Content).OfType<ListView>().Single(list => AutomationProperties.GetName(list) == "常用文稿位置"); locations.SelectedItem = locations.Items.Cast<object>().Single(item => Value(item, "Title") == "收藏");
            await Until(() => files.Items.Count == 1);
            Check("favorites filter uses persisted file paths", Value(files.Items[0], "Path") == fixture);
            var favoriteEntry = files.Items[0];
            var openLocation = window.GetType().GetMethod("OpenContainingFolderAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            await (Task)openLocation.Invoke(window, new[] { favoriteEntry });
            Check("favorite location opens its folder and selects the document", files.Items.Count == 2
                && files.SelectedItem is not null && Value(files.SelectedItem, "Path") == fixture && locations.SelectedItem is null);
            var folders = Descendants(window.Content).OfType<ListView>().Single(list => AutomationProperties.GetName(list) == "文稿文件夹");
            folders.SelectedItem = folders.Items.Cast<object>().Single(item => Value(item, "Path") == services.Settings.Archive.DefaultDirectory);
            await Until(() => files.Items.Count == 2);
            var search = Descendants(window.Content).OfType<AutoSuggestBox>().Single(); search.Text = "二次";
            // Programmatic text changes are refreshed via the same user-facing refresh command.
            Invoke(FindButton(window, "刷新文稿"));
            await Until(() => files.Items.Count == 1);
            Check("recursive folder search finds matching whiteboards", Value(files.Items[0], "Path") == Path.Combine(sub, "二次函数.icink"));
            search.Text = "没有此文稿"; Invoke(FindButton(window, "刷新文稿")); await Until(() => files.Items.Count == 0);
            var empty = Field<StackPanel>(window, "_empty");
            Check("empty state is centered inside document canvas", empty.Visibility == Visibility.Visible && empty.ActualWidth > 0
                && Math.Abs(empty.TransformToVisual((UIElement)empty.Parent).TransformPoint(new(0, 0)).X * 2 + empty.ActualWidth - ((FrameworkElement)empty.Parent).ActualWidth) < 3);
            Check("empty selection hides invalid inspector actions", Field<Grid>(window, "_selectedDetails").Visibility == Visibility.Collapsed
                && FindButton(window, "打开文稿").Visibility == Visibility.Collapsed);
            Invoke(Descendants(window.Content).OfType<Button>().Single(button => button.Content?.ToString() == "清除筛选")); await Until(() => files.Items.Count == 2);
            await BoardWindowRegression.SaveVisual((FrameworkElement)window.Content, Path.Combine(directory, "library-cleared-selection.png"));
            window.Close();
            var open = library.PickOpenAsync(new[] { ".icink" }); window = await LibraryWindowAsync();
            files = Descendants(window.Content).OfType<GridView>().Single(); await Until(() => files.Items.Count == 2);
            files.SelectedItem = files.Items.Cast<object>().Single(item => Value(item, "Path") == fixture);
            await Until(() => FindButton(window, "打开文稿").IsEnabled);
            Invoke(FindButton(window, "打开文稿"));
            Check("open picker returns selected path", await open.WaitAsync(TimeSpan.FromSeconds(5)) == fixture);
            var cancelled = library.PickOpenAsync(new[] { ".icink" }); window = await LibraryWindowAsync(); window.Close();
            Check("cancel resolves picker without altering the board", await cancelled is null && services.Board.PageCount == 2);
            shell.SaveStrokes(); window = await LibraryWindowAsync();
            var saveButton = FindButton(window, "保存文稿");
            await Until(() => saveButton.IsEnabled);
            Check("save picker only offers folder locations", Field<ListView>(window, "_locations").Items.Count == 0
                && !Descendants(window.Content).OfType<ListView>().Any(list => AutomationProperties.GetName(list) == "常用文稿位置")
                && Field<ListView>(window, "_folders").Items.Count > 0);
            var name = Descendants(window.Content).OfType<TextBox>().Single(input => input.Header?.ToString() == "文稿名称"); name.Text = "课堂另存";
            Invoke(saveButton);
            string saved = Path.Combine(services.Settings.Archive.DefaultDirectory, "课堂另存.icink");
            await Until(() => File.Exists(saved) && services.Archives.LastSave?.Path == saved);
            var reopened = new BoardService();
            try { await reopened.LoadBoardAsync(saved); Check("normal SaveStrokes flow preserves editable pages", reopened.PageCount == 2 && reopened.Pages[0].Document.Count == 1000 && reopened.Pages[1].Document.Count == 1); }
            finally { foreach (var page in reopened.Pages) page.Dispose(); }
            library.Open(); window = await LibraryWindowAsync();
            locations = Descendants(window.Content).OfType<ListView>().Single(list => AutomationProperties.GetName(list) == "常用文稿位置");
            await Until(() => locations.Items.Count == 2); locations.SelectedItem = locations.Items.Cast<object>().Single(item => Value(item, "Title") == "最近使用");
            files = Descendants(window.Content).OfType<GridView>().Single();
            await Until(() => files.Items.Count > 0);
            Check("saved documents appear in recent files", files.Items.Cast<object>().Any(item => Value(item, "Path") == saved));
            window.Close();
            await CheckUInkAsync();
            await CheckPdfAsync();

            async Task CheckLegacyAsync()
            {
                // This run uses the staged plugin in settings/Plugins/inkcanvas.legacy-import.
                string folder = services.Settings.Archive.DefaultDirectory;
                string isf = Path.Combine(folder, "旧墨迹.ISF");
                string icstk = Path.Combine(folder, "旧墨迹.icstk");
                string icart = Path.Combine(folder, "旧白板.icart");
                // One WPF StrokeCollection.Save stroke, from (3,5) to (100,41).
                var stroke = Convert.FromBase64String("ACQDBkgQRTVGNREAAIA/HwkRAAAAAAAA8D8KCgINAnqVgAwIRD0=");
                File.WriteAllBytes(isf, stroke);
                File.WriteAllBytes(icstk, stroke);
                using (var archive = System.IO.Compression.ZipFile.Open(icart, System.IO.Compression.ZipArchiveMode.Create))
                using (var ink = archive.CreateEntry("strokes.icstk").Open()) ink.Write(stroke);
                var originalArchive = File.ReadAllBytes(icart);
                var sources = new[] { isf, icstk, icart };
                var supported = services.OpenFileTypes;
                Check("cold start resolves all importer extensions once", sources.All(source =>
                    supported.Count(type => type.Matches(source) && !type.CanPreview) == 1));
                string relative = Path.GetRelativePath(Environment.CurrentDirectory, isf);
                var arguments = Environment.GetCommandLineArgs().Skip(1).Concat(new[] {
                    "--board", "--pdf=explicit.pdf", "other.PDF", "--ignored=other.icstk", relative, "later.icink" });
                string startup = services.FindStartupBoardArgument(arguments);
                if (startup != relative) throw new InvalidOperationException("Unexpected startup board argument.");
                await shell.OpenLibraryDocumentAsync(startup).WaitAsync(TimeSpan.FromSeconds(15));
                Check("startup accepts a relative ISF alongside flags and PDF arguments",
                    services.Board.Current.Document.Count == 1);
                services.Board.ClearCurrentPage();
                library.Open();
                var browse = await LibraryWindowAsync();
                var items = Field<GridView>(browse, "_files");
                await Until(() => Field<bool>(browse, "_ready"));
                Check("browse includes all legacy formats", sources.All(source => items.Items.Cast<object>()
                    .Any(item => Value(item, "Path") == source)));
                items.SelectedItem = items.Items.Cast<object>().Single(item => Value(item, "Path") == icart);
                var action = Field<Button>(browse, "_action");
                await Until(() => action.IsEnabled);
                Check("selection avoids automatic conversion and hides page controls",
                    Field<StackPanel>(browse, "_previewSection").Visibility == Visibility.Collapsed
                    && Field<Image>(browse, "_preview").Source is null && !services.Board.HasContent);
                Invoke(action);
                await Until(() => !shell.OpenWindows.Contains(browse));
                Check("explicit open imports editable ink", services.Board.Current.Document.Count == 1);
                var pick = library.PickOpenAsync(new[] { ".ISF" });
                var picker = await LibraryWindowAsync();
                await Until(() => Field<bool>(picker, "_ready"));
                items = Field<GridView>(picker, "_files");
                items.SelectedItem = items.Items.Cast<object>().Single();
                Invoke(Field<Button>(picker, "_action"));
                Check("extension filter is case insensitive", await pick.WaitAsync(TimeSpan.FromSeconds(5)) == isf);
                var save = library.PickSaveAsync("转换.icink");
                var saveWindow = await LibraryWindowAsync();
                await Until(() => Field<bool>(saveWindow, "_ready"));
                Check("importers are absent from save choices and file list",
                    !Field<ComboBox>(saveWindow, "_format").Items.OfType<BoardFileType>().Any(type => sources.Any(type.Matches))
                    && Field<GridView>(saveWindow, "_files").Items.Count == 0);
                Invoke(Field<Button>(saveWindow, "_action"));
                string destination = await save.WaitAsync(TimeSpan.FromSeconds(5));
                var annotation = new InkStroke(new StrokeAttributes { BaseWidth = 4 });
                annotation.AddPoint(56, 90);
                annotation.AddPoint(70, 120);
                annotation.Complete();
                services.Board.Current.Document.Add(annotation);
                await services.SaveInkAsync(services.Board, destination, entireBoard: true);
                Check("saving to a new native file preserves the legacy sources", BoardFileType.Native.Matches(destination)
                    && File.ReadAllBytes(isf).SequenceEqual(stroke) && File.ReadAllBytes(icart).SequenceEqual(originalArchive));
                await services.Plugins.SetEnabledAsync(importer, false);
                Check("disabling the plugin immediately removes open choices",
                    !services.OpenFileTypes.Any(type => sources.Any(type.Matches))
                    && services.FindStartupBoardArgument(new[] { isf, "other.pdf", destination }) == destination);
                services.Board.ClearCurrentPage();
                await shell.OpenLibraryDocumentAsync(destination).WaitAsync(TimeSpan.FromSeconds(15));
                Check("reopening without the importer restores original and added ink as editable strokes",
                    services.Board.Current.Document.Count == 2);
            }

            async Task CheckUInkAsync()
            {
                Check("format module has no separate open or export command",
                    !shell.ExtensionCommands.Any(command => command.PluginId == "inkcanvas.format-compatibility"));
                services.Board.AddImage(new() { Data = cover.Cover, Width = 240, Height = 135 });
                shell.SaveStrokes();
                window = await LibraryWindowAsync();
                var save = FindButton(window, "保存文稿");
                var formats = Field<ComboBox>(window, "_format");
                await Until(() => save.IsEnabled);
                Check("native board starts as the default save format", formats.SelectedItem is BoardFileType { Extension: ".icink" });
                var type = formats.Items.OfType<BoardFileType>().SingleOrDefault(type => type.Extension == ".uink");
                if (formatDisabled)
                {
                    Check("disabling compatibility removes UInk from the existing pickers", type is null
                        && !services.InkOpenExtensions().Contains(".uink"));
                    window.Close();
                    return;
                }
                if (type is null) throw new InvalidOperationException("UInk is missing from the library save picker.");
                formats.SelectedItem = type;
                Field<TextBox>(window, "_name").Text = "统一入口课堂";
                Invoke(save);
                string path = Path.Combine(services.Settings.Archive.DefaultDirectory, "统一入口课堂.uink");
                await Until(() => File.Exists(path));
                var format = services.Modules.GetExport<IBoardFormatExtension>();
                var exported = await format.ReadAsync(path);
                Check("normal save flow writes UInk pages, strokes and resources", exported.Count == 2
                    && exported[0].Strokes.Count == 1000 && exported[1].Strokes.Count == 1 && exported[1].Images.Count == 1
                    && File.Exists(path + type.CompanionSuffix));

                string single = Path.Combine(directory, "当前页.UINK");
                await services.SaveInkAsync(services.Board, single, entireBoard: false);
                var exportedSingle = await format.ReadAsync(single);
                Check("single-page export uses the current page and accepts an uppercase extension", exportedSingle.Count == 1
                    && exportedSingle[0].Strokes.Count == 1 && exportedSingle[0].Images.Count == 1);

                library.Open(); window = await LibraryWindowAsync();
                files = Descendants(window.Content).OfType<GridView>().Single();
                var recent = Field<ListView>(window, "_locations");
                await Until(() => recent.Items.Count == 2);
                recent.SelectedItem = recent.Items.Cast<object>().Single(item => Value(item, "Title") == "最近使用");
                await Until(() => files.Items.Cast<object>().Any(item => Value(item, "Path") == path));
                Check("UInk export appears in library recent files with native archives", files.Items.Cast<object>().Any(item => Value(item, "Path") == saved));
                var entry = files.Items.Cast<object>().Single(item => Value(item, "Path") == path);
                files.SelectedItem = entry;
                var uinkPreview = Field<Image>(window, "_preview");
                await Until(() => uinkPreview.Source is not null && FindButton(window, "预览下一页").IsEnabled);
                Invoke(FindButton(window, "预览下一页"));
                await Until(() => uinkPreview.Source is not null && Field<TextBlock>(window, "_pageText").Text == "2 / 2");
                Check("library renders individual UInk pages", true);

                var store = Field<object>(window, "_store");
                window.Close();

                var open = library.PickOpenAsync(services.InkOpenExtensions().ToArray());
                window = await LibraryWindowAsync();
                files = Descendants(window.Content).OfType<GridView>().Single();
                await Until(() => files.Items.Cast<object>().Any(item => Value(item, "Path") == path));
                files.SelectedItem = files.Items.Cast<object>().Single(item => Value(item, "Path") == path);
                var openButton = FindButton(window, "打开文稿");
                await Until(() => openButton.IsEnabled);
                Invoke(openButton);
                Check("UInk is selectable in the existing open picker", await open.WaitAsync(TimeSpan.FromSeconds(5)) == path);

                foreach (var page in services.Board.Pages) page.Document.Clear();
                while (services.Board.PageCount > 1) services.Board.RemovePage(services.Board.PageCount - 1);
                services.Board.ClearCurrentPage();
                if (services.Board.HasContent) throw new InvalidOperationException("Could not reset the library open target.");
                await shell.OpenLibraryDocumentAsync(path);
                Check("library opens the full UInk document with editable ink", services.Board.PageCount == 2
                    && services.Board.Pages[0].Document.Count == 1000 && services.Board.GetPageInfo(1).Images.Count == 1);

                var transfer = store.GetType().GetMethod("TransferAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                string copy = Path.Combine(data.Scratch, "文稿副本.uink");
                string moved = Path.Combine(data.Scratch, "文稿重命名.uink");
                await (Task)transfer.Invoke(store, [entry, copy, true, CancellationToken.None]);
                await (Task)transfer.Invoke(store, [entry, moved, false, CancellationToken.None]);
                Check("copy and rename keep UInk image resources with the document", !File.Exists(path) && !File.Exists(path + type.CompanionSuffix)
                    && (await format.ReadAsync(copy))[1].Images.Count == 1 && (await format.ReadAsync(moved))[1].Images.Count == 1);
            }

            async Task CheckPdfAsync()
            {
                shell.SaveStrokes(); window = await LibraryWindowAsync();
                var save = FindButton(window, "保存文稿");
                var formats = Field<ComboBox>(window, "_format");
                await Until(() => save.IsEnabled);
                var pdf = formats.Items.OfType<BoardFileType>().SingleOrDefault(type => type == BoardFileType.Pdf);
                if (pdfDisabled)
                {
                    Check("disabled PDF module removes PDF from both pickers", pdf is null && !services.InkOpenExtensions().Contains(".pdf"));
                    if (formatDisabled) Check("only native format is shown without format modules", formats.Items.Count == 1
                        && formats.SelectedItem is BoardFileType { Extension: ".icink" } && !formats.IsEnabled);
                    window.Close();
                    return;
                }
                Check("existing open and save pickers offer PDF when its module is loaded", pdf is not null
                    && formats.IsEnabled && services.InkOpenExtensions().Contains(".pdf"));
                formats.SelectedItem = pdf ?? throw new InvalidOperationException("PDF is missing from the save selector.");
                Field<TextBox>(window, "_name").Text = "课堂导出";
                Invoke(save);
                string path = Path.Combine(services.Settings.Archive.DefaultDirectory, "课堂导出.pdf");
                await Until(() => File.Exists(path));
                var first = await services.PreviewInkAsync(path, 0, default);
                var second = await services.PreviewInkAsync(path, 1, default);
                Check("normal save flow produces a multipage PDF with distinct rendered previews", first.PageCount == 2 && second.PageCount == 2
                    && first.Png.Length > 100 && second.Png.Length > 100 && !first.Png.SequenceEqual(second.Png));

                string singlePage = Path.Combine(directory, "当前页.PDF");
                await services.SaveInkAsync(services.Board, singlePage, entireBoard: false);
                Check("current-page export writes a single PDF page", (await services.PreviewInkAsync(singlePage, 0, default)).PageCount == 1);
                library.Open(); window = await LibraryWindowAsync();
                files = Descendants(window.Content).OfType<GridView>().Single();
                await Until(() => files.Items.Cast<object>().Any(item => Value(item, "Path") == path));
                files.SelectedItem = files.Items.Cast<object>().Single(item => Value(item, "Path") == path);
                var preview = Field<Image>(window, "_preview");
                await Until(() => preview.Source is not null && FindButton(window, "预览下一页").IsEnabled);
                Invoke(FindButton(window, "预览下一页"));
                await Until(() => preview.Source is not null && Field<TextBlock>(window, "_pageText").Text == "2 / 2");
                Check("library lists and previews exported PDF pages", true);
                await Until(() => FindButton(window, "预览上一页").IsEnabled);
                Invoke(FindButton(window, "预览上一页"));
                await Until(() => Field<TextBlock>(window, "_pageText").Text == "1 / 2"
                    && FindButton(window, "预览下一页").IsEnabled);
                Check("PDF preview can return to the first page", true);
                var boardId = services.Board.DocumentId;
                await Until(() => FindButton(window, "打开文稿").IsEnabled);
                Invoke(FindButton(window, "打开文稿"));
                await Until(() => shell.OpenWindows.Any(win => win.GetType().Name == "PdfWindow")
                    && !shell.OpenWindows.Any(win => ReferenceEquals(win, window)));
                Check("opening PDF from the library enters the PDF editor and retains the source board", services.Board.DocumentId == boardId
                    && services.Board.PageCount == 2 && services.Board.Pages[0].Document.Count == 1000);
                var workspace = shell.OpenWindows.OfType<IDocumentWorkspace>().Single();
                var original = services.Board.Pages[0].Document.Strokes[0];
                var ink = workspace.Controller.Document.Strokes.SingleOrDefault(stroke => stroke.Id == original.Id);
                Check("whiteboard PDF opens with its original editable strokes", workspace.CanEdit
                    && workspace.Controller.Document.Count == 1000 && ink?.Points.SequenceEqual(original.Points) == true);
                if (ink is null) return;
                workspace.Controller.Selection.Add(ink);
                workspace.Controller.DeleteSelection();
                Check("PDF editor removes a selected exported stroke and saves the file", workspace.Controller.Document.Count == 999
                    && await workspace.SaveAsync());
                await workspace.CloseAsync();
                Check("reopened PDF preserves the edited ink without changing the original board", await shell.OpenPdfAsync(path)
                    && shell.OpenWindows.OfType<IDocumentWorkspace>().Single().Controller.Document.Count == 999
                    && services.Board.Pages[0].Document.Count == 1000);
            }
        }
        catch (Exception ex) { Environment.ExitCode = 1; checks.Add(new { check = "library regression exception", passed = false, detail = ex.ToString() }); }
        finally
        {
            foreach (var window in shell.OpenWindows.Where(window => window.GetType().Name == "LibraryWindow").ToArray()) window.Close();
            services.Settings.Archive.SaveOnExit = false;
            foreach (var board in shell.OpenWindows.OfType<Views.BoardWindow>().ToArray()) board.Close();
            await File.WriteAllTextAsync(Path.Combine(directory, "library-check.json"), JsonSerializer.Serialize(checks, new JsonSerializerOptions { WriteIndented = true }));
            shell.Dispose(); Application.Current.Exit();
        }
        void Check(string name, bool passed, object detail = null)
        {
            if (!passed) Environment.ExitCode = 1;
            checks.Add(new { check = name, passed, detail });
        }
        async Task<Window> LibraryWindowAsync()
        {
            await Until(() => shell.OpenWindows.Any(window => window.GetType().Name == "LibraryWindow"));
            var window = shell.OpenWindows.Single(window => window.GetType().Name == "LibraryWindow");
            await Until(() => (window.Content as FrameworkElement)?.XamlRoot is not null);
            return window;
        }
    }
    private static string Value(object item, string property) => item.GetType().GetProperty(property)?.GetValue(item)?.ToString();
    private static Button FindButton(Window window, string name) => Descendants(window.Content).OfType<Button>().Single(button => AutomationProperties.GetName(button) == name);
    private static T Field<T>(Window window, string name) => (T)window.GetType().GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(window);
    private static bool Fits(FrameworkElement element, FrameworkElement root)
    {
        var bounds = element.TransformToVisual(root).TransformBounds(new(0, 0, element.ActualWidth, element.ActualHeight));
        return element.ActualWidth > 0 && bounds.Left >= -1 && bounds.Right <= root.ActualWidth + 1 && bounds.Bottom <= root.ActualHeight + 1;
    }
    private static void Invoke(Button button) => ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
    private static async Task Until(Func<bool> condition)
    {
        var timer = Stopwatch.StartNew();
        while (!condition()) { if (timer.Elapsed > TimeSpan.FromSeconds(15)) throw new TimeoutException("文稿库验证超时。"); await Task.Delay(40); }
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        yield return parent;
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
            foreach (var child in Descendants(VisualTreeHelper.GetChild(parent, index))) yield return child;
    }
}
