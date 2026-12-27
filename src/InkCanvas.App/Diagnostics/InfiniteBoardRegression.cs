using System.Numerics;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using InkCanvas.App.Services;
using InkCanvas.App.Views;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Ink;
using InkCanvas.Features.Board;
using InkCanvas.Features.Board.AiObjects;
using InkCanvas.Host.Contracts;
using InkCanvas.Ink;
using InkCanvas.Ink.Rendering;
using InkCanvas.Platform.Windows;
using Microsoft.Graphics.Canvas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Windowing;

namespace InkCanvas.App.Diagnostics;

internal static class InfiniteBoardRegression
{
    public static async Task Run(string directory)
    {
        Directory.CreateDirectory(directory);
        var checks = new List<object>();
        using var services = new AppServices(Path.Combine(directory, "settings-" + Guid.NewGuid().ToString("N")));
        services.Settings.Startup.IsAutoUpdate = false;
        services.Settings.PowerPoint.PowerPointSupport = false;
        using var shell = new ShellController(services);
        try
        {
            shell.Start();
            shell.StartInClickThrough();
            var bar = shell.OpenWindows.OfType<FloatingBarWindow>().Single();
            OpenMore();
            var launch = Find(bar.GetOpenPanel(BarPanelKind.More).Content, "无边画布");
            Invoke(launch);
            await Task.Delay(260);
            var workspace = shell.OpenWindows.OfType<IInfiniteBoardWorkspace>().Single();
            shell.RefreshDocumentTarget(WindowChrome.GetHwnd(workspace.Window));
            var ink = workspace.Controller;
            var surface = Descendants(workspace.Window.Content).OfType<InkSurface>().Single();
            Check("More opens one window with an unclipped ink surface and binds the shared toolbar", surface.ContentBounds is null
                && ReferenceEquals(bar.Bar.Controller, ink) && ReferenceEquals(surface.Controller, ink));
            var frame = (WindowFrame)workspace.Window.Content;
            Check("workspace uses native WinUI title bar, Mica and normal window z-order",
                workspace.Window.ExtendsContentIntoTitleBar && workspace.Window.SystemBackdrop is MicaBackdrop
                && frame.Header.Title == "未命名" && workspace.Window.AppWindow.Presenter is OverlappedPresenter
                    { IsAlwaysOnTop: false, IsResizable: true, IsMaximizable: true, IsMinimizable: true });
            var commands = Descendants(frame).OfType<CommandBar>().Single();
            Check("toolbar uses automatic overflow", commands.IsDynamicOverflowEnabled);
            var appWindow = workspace.Window.AppWindow;
            var originalSize = appWindow.ClientSize;
            appWindow.ResizeClient(new Windows.Graphics.SizeInt32(470, 540));
            await Task.Delay(140);
            bool adaptivePane = Descendants(frame).OfType<SplitView>().Single().DisplayMode == SplitViewDisplayMode.Overlay;
            Check("narrow window wraps tools into overflow and overlays the navigation pane",
                adaptivePane && commands.PrimaryCommands.OfType<AppBarToggleButton>().Any(button => button.IsInOverflow));
            appWindow.ResizeClient(originalSize);
            await Task.Delay(140);
            OpenMore();
            Invoke(Find(bar.GetOpenPanel(BarPanelKind.More).Content, "无边画布"));
            Check("the launcher reuses the current document window", shell.OpenWindows.OfType<IInfiniteBoardWorkspace>().Single() == workspace);

            ToggleTool(commands, "平移");
            var mouse = new OverlayPointer(101, 150, 150, .5f, 1, 1, OverlayPointerKind.Mouse, 10);
            ink.OnPointerDown(mouse);
            ink.OnPointerMove(mouse with { X = 250, Y = 180 });
            ink.OnPointerUp(mouse with { X = 250, Y = 180 });
            Check("hand tool drags the camera without creating ink", ink.ViewTransform.Translation == new Vector2(100, 30) && ink.Document.Count == 0);
            ToggleTool(commands, "画笔");
            ink.RecognizeShapes = false;
            var touch = mouse with { Kind = OverlayPointerKind.Touch, ContactWidth = 4, ContactHeight = 4, TimeMs = 40 };
            var touch2 = touch with { Id = 102, X = 250 };
            ink.OnPointerDown(touch);
            ink.OnPointerDown(touch2);
            ink.OnPointerMove(touch2 with { X = 320, TimeMs = 55 });
            ink.OnPointerUp(touch2 with { X = 320, TimeMs = 56 });
            ink.OnPointerUp(touch with { TimeMs = 57 });
            Check("two-finger pinch zooms in writing mode", ink.ViewTransform.GetDeterminant() > 1 && ink.Document.Count == 0);

            ink.SetView(Matrix3x2.CreateTranslation(30_000, -45_000));
            ink.OnPointerDown(mouse);
            ink.OnPointerMove(mouse with { X = 210, Y = 165, TimeMs = 35 });
            ink.OnPointerUp(mouse with { X = 210, Y = 165, TimeMs = 36 });
            var stroke = ink.Document.Strokes.Single();
            var position = stroke.Points[0].Position;
            Check("writing beyond the initial viewport keeps signed world coordinates", position.X < -29_000 && position.Y > 45_000);
            Invoke(Descendants(frame).OfType<TouchIconButton>().Single(button =>
                Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(button) == "适合内容"));
            await Task.Delay(120);
            Check("fit content returns to distant writing", Vector2.Distance(Vector2.Transform(stroke.Bounds.Center, ink.ViewTransform), ink.ViewCenter) < 1);
            var type = workspace.GetType();
            var binding = BindingFlags.Instance | BindingFlags.NonPublic;
            var nav = Descendants(frame).OfType<SplitView>().Single();
            nav.IsPaneOpen = true;
            await Task.Delay(180);
            ink.SetView(Matrix3x2.CreateScale(.8f) * Matrix3x2.CreateRotation(.25f) * Matrix3x2.CreateTranslation(90, -40));
            var bookmarkView = ink.ViewTransform;
            var bookmark = (Task)type.GetMethod("AddLocationAsync", binding).Invoke(workspace, [false]);
            await AcceptEditor(frame.XamlRoot, "章节一");
            await bookmark.WaitAsync(TimeSpan.FromSeconds(3));

            var textEdit = (Task)type.GetMethod("EditTextAsync", binding).Invoke(workspace, [true, null]);
            await AcceptEditor(frame.XamlRoot, "课堂便签\n第二行");
            await textEdit.WaitAsync(TimeSpan.FromSeconds(3));
            var note = ink.SelectedElements.OfType<BoardTextObject>().Single();
            Check("sticky note is editable native text", note.Content == "课堂便签\n第二行" && note.BackgroundColor is not null && note.IsPresent);
            var editNote = (Task)type.GetMethod("EditSelectionAsync", binding).Invoke(workspace, null);
            await AcceptEditor(frame.XamlRoot, "修订便签");
            await editNote.WaitAsync(TimeSpan.FromSeconds(3));
            ink.Undo();
            Check("editing a note is undoable", note.Content == "课堂便签\n第二行");
            ink.Redo();
            Check("redo restores edited note text", note.Content == "修订便签");

            var formula = (Task)type.GetMethod("EditFormulaAsync", binding).Invoke(workspace, [null]);
            await AcceptEditor(frame.XamlRoot, @"\frac{1}{2}");
            await formula.WaitAsync(TimeSpan.FromSeconds(3));
            Check("inserting a formula keeps editable LaTeX", ink.SelectedElements.OfType<BoardFormulaObject>().Single().Latex == @"\frac{1}{2}");
            ink.SelectElement(note);
            var artboard = (Task)type.GetMethod("AddLocationAsync", binding).Invoke(workspace, [true]);
            await AcceptEditor(frame.XamlRoot, "课堂任务");
            await artboard.WaitAsync(TimeSpan.FromSeconds(3));
            var list = Descendants(nav.Pane).OfType<ListView>().Single();
            Check("navigator shows named bookmarks and artboards", list.Items.Cast<ListViewItem>()
                .Select(item => ((TextBlock)item.Content).Text).SequenceEqual(new[] { "书签 · 章节一", "区域 · 课堂任务" }));

            var jump = type.GetMethod("JumpTo", binding);
            ink.SetView(Matrix3x2.Identity);
            jump.Invoke(workspace, [((ListViewItem)list.Items[0]).Tag]);
            Check("jump restores saved zoom, rotation and camera center", EqualView(bookmarkView, ink.ViewTransform));
            jump.Invoke(workspace, [((ListViewItem)list.Items[1]).Tag]);
            Check("jump fits a selected object's artboard", Vector2.Distance(Vector2.Transform(note.Bounds.Center, ink.ViewTransform), ink.ViewCenter) < 1);
            var savedView = ink.ViewTransform;
            var export = type.GetMethod("ExportToAsync", binding);
            string pngPath = Path.Combine(directory, "viewport.png");
            Check("view exports to a PNG file", await (Task<bool>)export.Invoke(workspace, [pngPath, true, null, CancellationToken.None])
                && File.ReadAllBytes(pngPath).Take(8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }));
            string regionPath = Path.Combine(directory, "region.png");
            Check("artboard export has the expected cropped dimensions", await (Task<bool>)export.Invoke(workspace,
                [regionPath, false, note.Bounds.Inflate(24), CancellationToken.None])
                && System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(File.ReadAllBytes(regionPath).AsSpan(16, 4))
                    == (int)Math.Ceiling(note.Bounds.Inflate(24).Width * 1.5f));

            var settingsButton = commands.SecondaryCommands.OfType<AppBarButton>().Single(button => button.Label == "画布设置");
            ((IInvokeProvider)new ButtonAutomationPeer(settingsButton).GetPattern(PatternInterface.Invoke)).Invoke();
            await CompleteDialog(frame.XamlRoot, "应用", async controls =>
            {
                Named<ComboBox>(controls, "纸张样式").SelectedIndex = 3;
                Named<NumberBox>(controls, "网格间距（DIP）").Value = 72;
                Named<CheckBox>(controls, "背景颜色使用自动颜色").IsChecked = false;
                var color = Named<Button>(controls, "背景颜色");
                color.Flyout.ShowAt(color);
                await Task.Delay(120);
                Named<ColorPicker>(PopupControls(frame.XamlRoot), "背景颜色取色器").Color = Windows.UI.Color.FromArgb(255, 23, 45, 67);
                color.Flyout.Hide();
                Named<ToggleSwitch>(controls, "导出 PNG 时使用透明背景").IsOn = true;
                Named<ToggleSwitch>(controls, "双指旋转").IsOn = true;
                controls.OfType<CheckBox>().Single(box => box.Content as string == "将当前纸张设为新建画布的默认值").IsChecked = true;
            });
            await Task.Delay(100);
            var customPaper = Windows.UI.Color.FromArgb(255, 23, 45, 67);
            Check("canvas settings apply the background and gesture option", surface.ClearColor.Equals(customPaper)
                && workspace.Gestures.IsEnableTwoFingerRotation);
            ink.Undo();
            Check("undo restores the previous canvas background", !surface.ClearColor.Equals(customPaper));
            ink.Redo();
            Check("redo restores the custom background", surface.ClearColor.Equals(customPaper));
            string transparentPath = Path.Combine(directory, "transparent.png");
            bool transparentExported = await (Task<bool>)export.Invoke(workspace,
                [transparentPath, false, new InkCanvas.Core.Ink.Rect(0, 0, 80, 80), CancellationToken.None]);
            using (var bitmap = await CanvasBitmap.LoadAsync(CanvasDevice.GetSharedDevice(), transparentPath))
                Check("transparent export removes the paper and grid", transparentExported && bitmap.GetPixelColors().All(pixel => pixel.A == 0));

            string path = Path.Combine(directory, "continuous.icboard");
            var save = type.GetMethod("SaveToAsync", binding);
            var open = type.GetMethod("SwitchAsync", binding);
            Check("save completes", await (Task<bool>)save.Invoke(workspace, [path]));
            Check("the native title follows the saved document", frame.Header.Title == "continuous" && frame.Header.Subtitle == "无边画布");
            await (Task)open.Invoke(workspace, [false, null]);
            Check("new document resets camera, ink and history", workspace.Controller.Document.Count == 0 && workspace.Controller.ViewTransform == Matrix3x2.Identity
                && workspace.Controller.History.UndoCount == 0 && list.Items.Count == 0);
            Check("new documents inherit the saved default paper", surface.ClearColor.Equals(customPaper));
            await (Task)open.Invoke(workspace, [true, path]);
            var restored = workspace.Controller;
            Check("reopening restores the camera and editable world-space ink", restored.Document.Count == 1
                && restored.Document.Strokes[0].Points[0].Position == position && restored.ViewTransform == savedView);
            Check("reopening restores the sticky note and navigation items", list.Items.Count == 2
                && restored.DrawingObjects.Any(item => item.Element is BoardTextObject { Content: "修订便签", BackgroundColor: not null }));
            Check("reopening restores custom paper and grid spacing", surface.ClearColor.Equals(customPaper)
                && type.GetField("_board", binding).GetValue(workspace) is BoardService { GridSpacing: 72 });
            jump.Invoke(workspace, [((ListViewItem)list.Items[1]).Tag]);
            Check("reopened artboard still frames its world-space content", EqualView(savedView, restored.ViewTransform));
            string multiPath = Path.Combine(directory, "multipage.icink");
            var multi = new BoardService();
            try
            {
                multi.NextPage();
                await multi.SaveBoardAsync(multiPath);
                await (Task)open.Invoke(workspace, [true, multiPath]);
                Check("opening a multipage file preserves the current canvas", ReferenceEquals(restored, workspace.Controller)
                    && restored.Document.Count == 1 && workspace.Window.Title.StartsWith("continuous"));
            }
            finally { foreach (var page in multi.Pages) page.Dispose(); }
            var pensButton = commands.PrimaryCommands.OfType<AppBarButton>().Single(button => button.Label == "常用笔");
            restored.Tool = InkTool.Highlighter;
            await OpenPenAction(pensButton, "保存当前笔为常用笔");
            await CompleteDialog(frame.XamlRoot, "保存", controls =>
            {
                Named<TextBox>(controls, "名称").Text = "课堂标记";
                Named<NumberBox>(controls, "笔宽（DIP）").Value = 18;
                Named<NumberBox>(controls, "不透明度（%）").Value = 42;
                Named<ComboBox>(controls, "笔尖").SelectedIndex = 1;
                controls.OfType<CheckBox>().Single(box => box.Content as string == "启动无边画布时使用这支笔").IsChecked = true;
                return Task.CompletedTask;
            });
            await Task.Delay(120);
            restored.Tool = InkTool.Pen;
            Check("regular pen keeps its own width", restored.CurrentAttributes.BaseWidth != 18);
            await OpenPenAction(pensButton, "课堂标记");
            Check("saved highlighter can be selected from the toolbar", HasSavedBrush(restored));
            services.ApplySettings();
            Check("applying unrelated settings preserves the active saved brush", HasSavedBrush(restored));
            Check("close detaches the workspace and restores the desktop controller", await workspace.CloseAsync()
                && ReferenceEquals(bar.Bar.Controller, services.OverlayInk) && shell.OpenWindows.OfType<IInfiniteBoardWorkspace>().Count() == 0);

            var pdfService = services.Modules.GetExport<IPdfWorkspaceService>();
            if (pdfService is not null)
            {
                string pdfPath = Path.Combine(directory, "workspace.pdf");
                pdfService.GetType().Assembly.GetType("InkCanvas.Modules.Pdf.PdfDiagnostics", true)
                    .GetMethod("CreateFixture", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, [pdfPath, 1]);
                await shell.OpenPdfAsync(pdfPath);
                Check("PDF can open after closing the canvas", shell.OpenWindows.OfType<IDocumentWorkspace>().Single() is not IInfiniteBoardWorkspace);
                await shell.ExecuteExtensionCommandAsync(shell.ExtensionCommands.Single(command => command.PluginId == "inkcanvas.infinite-board"));
                var replacement = shell.OpenWindows.OfType<IDocumentWorkspace>().Single() as IInfiniteBoardWorkspace;
                Check("opening the canvas replaces the PDF workspace", replacement is not null);
                await shell.OpenPdfAsync(pdfPath);
                Check("opening a PDF replaces the canvas workspace", shell.OpenWindows.OfType<IDocumentWorkspace>().Single() is not IInfiniteBoardWorkspace);
                await shell.OpenWindows.OfType<IDocumentWorkspace>().Single().CloseAsync();
            }

            await shell.ExecuteExtensionCommandAsync(shell.ExtensionCommands.Single(command => command.PluginId == "inkcanvas.infinite-board"));
            var dense = shell.OpenWindows.OfType<IInfiniteBoardWorkspace>().Single();
            await Task.Delay(250);
            Check("starting a new workspace reloads the configured favorite pen", HasSavedBrush(dense.Controller));
            var densePens = Descendants(dense.Window.Content).OfType<CommandBar>().Single().PrimaryCommands
                .OfType<AppBarButton>().Single(button => button.Label == "常用笔");
            var denseRoot = ((FrameworkElement)dense.Window.Content).XamlRoot;
            await OpenPenAction(densePens, "管理常用笔");
            await CompleteDialog(denseRoot, "编辑", _ => Task.CompletedTask);
            await CompleteDialog(denseRoot, "保存", controls =>
            {
                Named<TextBox>(controls, "名称").Text = "荧光批注";
                return Task.CompletedTask;
            });
            await Task.Delay(120);
            await OpenPenAction(densePens, "荧光批注");
            Check("edited favorite retains its brush when renamed", HasSavedBrush(dense.Controller));
            await OpenPenAction(densePens, "管理常用笔");
            await CompleteDialog(denseRoot, "删除", _ => Task.CompletedTask);
            await Task.Delay(120);
            string settingsPath = Path.Combine(services.Store.Directory, "PluginData", "inkcanvas.infinite-board", "settings.json");
            using (var settings = JsonDocument.Parse(File.ReadAllBytes(settingsPath)))
                Check("deleting the startup favorite also clears the startup selection",
                    settings.RootElement.GetProperty("Pens").GetArrayLength() == 0
                    && settings.RootElement.GetProperty("StartupPen").ValueKind == JsonValueKind.Null);
            var denseSurface = Descendants(dense.Window.Content).OfType<InkSurface>().Single();
            var strokes = Enumerable.Range(0, 10_000).Select(index =>
            {
                var stroke = new InkStroke(new StrokeAttributes { BaseWidth = 2, TaperKind = TaperKind.None });
                float x = index % 100 * 80 - 3900, y = index / 100 * 80 - 3900;
                for (int i = 0; i < 12; i++) stroke.AddPoint(x + i * 4, y + MathF.Sin(i * .4f) * 9);
                stroke.Complete();
                return stroke;
            }).ToArray();
            dense.Controller.Document.AddRange(strokes);
            var samples = new List<double>();
            var watch = new Stopwatch();
            for (int i = 0; i <= 36; i++)
            {
                var rendered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                void CompleteFrame() => rendered.TrySetResult();
                denseSurface.FrameDrawn += CompleteFrame;
                try
                {
                    watch.Restart();
                    dense.Controller.SetView(Matrix3x2.CreateScale(.25f + i * .015f)
                        * Matrix3x2.CreateTranslation(600 - i * 15, 390 - i * 7));
                    await rendered.Task.WaitAsync(TimeSpan.FromSeconds(3));
                    if (i > 0) samples.Add(watch.Elapsed.TotalMilliseconds);
                }
                finally { denseSurface.FrameDrawn -= CompleteFrame; }
            }
            samples.Sort();
            checks.Add(new { check = "10,000 strokes keep their world coordinates during pan and zoom",
                passed = dense.Controller.Document.Strokes.SequenceEqual(strokes), medianMs = samples[samples.Count / 2], p95Ms = samples[(int)(.95 * samples.Count)] });
            foreach (var mode in new[] { InkEraserMode.Area, InkEraserMode.WholeStroke, InkEraserMode.Smart })
                checks.Add(await EraseAcrossCanvasAsync(dense.Controller, denseSurface, strokes, mode));
            checks.Add(VerifyMixedInkTiles());
            using (var runtime = services.Modules)
            {
                runtime.Dispose();
                Check("module cleanup releases its workspace and launcher", shell.OpenWindows.OfType<IInfiniteBoardWorkspace>().Count() == 0
                    && shell.ExtensionCommands.All(command => command.PluginId != "inkcanvas.infinite-board"));
            }

            void OpenMore() => Invoke(Find(bar.Bar, "工具"));
        }
        catch (Exception error) { Environment.ExitCode = 1; checks.Add(new { check = "infinite board exception", passed = false, error = error.ToString() }); }
        finally
        {
            shell.Dispose();
            await File.WriteAllTextAsync(Path.Combine(directory, "infinite-board.json"), JsonSerializer.Serialize(checks, new JsonSerializerOptions { WriteIndented = true }));
            Application.Current.Exit();
        }

        void Check(string check, bool passed)
        {
            if (!passed) Environment.ExitCode = 1;
            checks.Add(new { check, passed });
        }
    }

    private static bool HasSavedBrush(InkController ink) => ink.Tool == InkTool.Highlighter
        && ink.CurrentAttributes.BaseWidth == 18 && ink.CurrentAttributes.HighlighterAlpha == 107
        && ink.CurrentAttributes.Nib == PenNib.Ellipse45;

    private static async Task OpenPenAction(AppBarButton button, string label)
    {
        var menu = (MenuFlyout)button.Flyout;
        menu.ShowAt(button);
        await Task.Delay(100);
        var item = menu.Items.OfType<MenuFlyoutItem>().Single(item => item.Text == label);
        ((IInvokeProvider)new MenuFlyoutItemAutomationPeer(item).GetPattern(PatternInterface.Invoke)).Invoke();
        menu.Hide();
    }

    private static DependencyObject[] PopupControls(XamlRoot root) => VisualTreeHelper.GetOpenPopupsForXamlRoot(root)
        .Where(item => item.Child is not null).SelectMany(item => Descendants(item.Child)).ToArray();

    private static T Named<T>(DependencyObject[] controls, string name) where T : DependencyObject =>
        controls.OfType<T>().Single(control => AutomationProperties.GetName(control) == name);

    private static async Task CompleteDialog(XamlRoot root, string action, Func<DependencyObject[], Task> edit)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (true)
        {
            var controls = PopupControls(root);
            if (controls.OfType<Button>().FirstOrDefault(button => button.IsLoaded && button.Content as string == action) is { } ok)
            {
                await edit(controls);
                await Task.Delay(50);
                ((IInvokeProvider)new ButtonAutomationPeer(ok).GetPattern(PatternInterface.Invoke)).Invoke();
                return;
            }
            await Task.Delay(30, timeout.Token);
        }
    }

    private static object VerifyMixedInkTiles()
    {
        var board = new BoardService();
        using var ink = board.Current;
        using var scene = new InkSceneRenderer();
        using var cache = new CommittedInkLayer { QuantizeZoom = true, UseSmallerTiles = true };
        using var target = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), 512, 192, 96);
        ink.Document.Changed += cache.Invalidate;
        var cut = AddLine(32, 32, 0);
        AddLine(240, 32, 1);
        board.AddNativeBoardObjects(new[] { new BoardTextObject { Content = "便签", Left = 230, Top = 24,
            Width = 120, Height = 64, BackgroundColor = "#FFFFE6A0" } }, Array.Empty<BoardFormulaObject>(), "便签");
        AddLine(248, 54, 3);
        AddLine(400, 70, 4);
        var distant = AddLine(1300, 32, 5);
        byte[] original = Draw(cache);
        long initialDraws = cache.CommittedStrokeDraws;
        ink.Tool = InkTool.Eraser;
        ink.EraserMode = InkEraserMode.Area;
        ink.EraserRadius = 5;
        var pointer = new OverlayPointer(74, 50, 32, .5f, 4, 4, OverlayPointerKind.Touch, 1);
        ink.OnPointerDown(pointer);
        ink.OnPointerUp(pointer);
        byte[] erased = Draw(cache);
        long redraws = cache.CommittedStrokeDraws - initialDraws;
        using var fresh = new CommittedInkLayer { QuantizeZoom = true, UseSmallerTiles = true };
        bool matches = erased.SequenceEqual(Draw(fresh)) && !original.SequenceEqual(erased)
            && !ink.Document.Strokes.Contains(cut) && redraws < initialDraws;

        ink.SetView(Matrix3x2.CreateTranslation(-1200, 0));
        Draw(cache);
        ink.Undo();
        Draw(cache);
        ink.Document.Remove(distant);
        Draw(cache);
        ink.SetView(Matrix3x2.Identity);
        bool offscreenUndo = original.SequenceEqual(Draw(cache));
        return new { check = "mixed ink and notes reuse clean tiles and refresh offscreen undo", passed = matches && offscreenUndo,
            initialDraws, redraws, matches, offscreenUndo };

        InkStroke AddLine(float x, float y, long order)
        {
            var stroke = new InkStroke(new StrokeAttributes { BaseWidth = 6, TaperKind = TaperKind.None }) { LayerOrder = order };
            stroke.AddPoint(x, y);
            stroke.AddPoint(x + 64, y);
            stroke.Complete();
            ink.Document.Add(stroke);
            return stroke;
        }

        byte[] Draw(CommittedInkLayer layer)
        {
            using (var draw = target.CreateDrawingSession())
            {
                draw.Clear(Microsoft.UI.Colors.Transparent);
                layer.Draw(draw, scene, ink, 512, 192);
            }
            return target.GetPixelBytes();
        }
    }

    private static async Task<object> EraseAcrossCanvasAsync(InkController ink, InkSurface surface, InkStroke[] strokes, InkEraserMode mode)
    {
        ink.Tool = InkTool.Eraser;
        ink.EraserMode = mode;
        ink.EraserRadius = 12;
        float zoom = mode == InkEraserMode.Area ? .65f : .024f;
        var view = Matrix3x2.CreateScale(zoom) * Matrix3x2.CreateTranslation(60 + 3900 * zoom, 90 + 3900 * zoom);
        ink.SetView(view);
        await NextFrame(surface.InvalidateDrawing);
        var start = new OverlayPointer(103, 60, 90, .5f, 4, 4, OverlayPointerKind.Touch, 100);
        await NextFrame(() => ink.OnPointerDown(start));
        var inputTimes = new List<double>();
        var frameTimes = new List<double>();
        float step = mode == InkEraserMode.Area ? 10 : 6;
        var pointer = start;
        for (int i = 1; i <= 24; i++)
        {
            pointer = start with { X = start.X + i * step, TimeMs = (uint)(100 + i * 8) };
            long started = Stopwatch.GetTimestamp();
            await NextFrame(() =>
            {
                ink.OnPointerMove(pointer);
                inputTimes.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            });
            frameTimes.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
        await NextFrame(() => ink.OnPointerUp(pointer));
        bool changed = !ink.Document.Strokes.SequenceEqual(strokes) && ink.ViewTransform == view;
        await NextFrame(ink.Undo);
        bool restored = mode == InkEraserMode.WholeStroke
            ? ink.Document.Count == strokes.Length && ink.Document.Strokes.ToHashSet().SetEquals(strokes)
            : ink.Document.Strokes.SequenceEqual(strokes);
        // Each mode starts with the same drawing order.
        if (mode == InkEraserMode.WholeStroke) ink.Document.ReplaceAll(strokes);
        inputTimes.Sort();
        frameTimes.Sort();
        return new { check = $"large infinite canvas erases using {mode} and restores ink with one undo",
            passed = changed && restored, inputP95Ms = inputTimes[22], frameP95Ms = frameTimes[22] };

        async Task NextFrame(Action action)
        {
            var rendered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void CompleteFrame() => rendered.TrySetResult();
            surface.FrameDrawn += CompleteFrame;
            try
            {
                action();
                surface.InvalidateDrawing();
                await rendered.Task.WaitAsync(TimeSpan.FromSeconds(3));
            }
            finally { surface.FrameDrawn -= CompleteFrame; }
        }
    }

    private static TouchIconButton Find(DependencyObject root, string label) => Descendants(root).OfType<TouchIconButton>().Single(button => button.Label == label);
    private static void Invoke(TouchIconButton button) => ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
    private static void ToggleTool(CommandBar commands, string label)
    {
        var tool = commands.PrimaryCommands.OfType<AppBarToggleButton>().Single(button => button.Label == label);
        ((IToggleProvider)new ToggleButtonAutomationPeer(tool).GetPattern(PatternInterface.Toggle)).Toggle();
    }

    private static bool EqualView(Matrix3x2 expected, Matrix3x2 actual)
        => Vector2.Distance(expected.Translation, actual.Translation) < .01f
            && Math.Abs(expected.M11 - actual.M11) < .001f && Math.Abs(expected.M12 - actual.M12) < .001f;

    private static async Task AcceptEditor(XamlRoot root, string text)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        while (true)
        {
            var popup = VisualTreeHelper.GetOpenPopupsForXamlRoot(root)
                .SelectMany(item => Descendants(item.Child)).ToArray();
            var entry = popup.OfType<TextBox>().FirstOrDefault(item => item.Header as string is "名称" or "内容" or "LaTeX");
            var ok = popup.OfType<Button>().FirstOrDefault(button => button.Content as string == "确定");
            if (entry is not null && ok is not null)
            {
                if (entry.Text != text) entry.Text = text;
                if (ok.IsEnabled && ok.IsLoaded)
                {
                    ((IInvokeProvider)new ButtonAutomationPeer(ok).GetPattern(PatternInterface.Invoke)).Invoke();
                    return;
                }
            }
            await Task.Delay(30, timeout.Token);
        }
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Descendants(VisualTreeHelper.GetChild(root, i))) yield return child;
    }
}
