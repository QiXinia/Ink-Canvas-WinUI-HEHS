using System.Numerics;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using InkCanvas.App.Services;
using InkCanvas.App.Views;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Ink;
using InkCanvas.Features.Board;
using InkCanvas.Host.Contracts;
using InkCanvas.Ink;
using InkCanvas.Platform.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Media;

namespace InkCanvas.App.Diagnostics;

internal static class InfiniteBoardRegression
{
    public static async Task Run(string directory)
    {
        Directory.CreateDirectory(directory);
        var checks = new List<object>();
        using var services = new AppServices(Path.Combine(directory, "settings"));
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
            OpenMore();
            Invoke(Find(bar.GetOpenPanel(BarPanelKind.More).Content, "无边画布"));
            Check("the launcher reuses the current document window", shell.OpenWindows.OfType<IInfiniteBoardWorkspace>().Single() == workspace);

            Invoke(Find(workspace.Window.Content, "平移"));
            var mouse = new OverlayPointer(101, 150, 150, .5f, 1, 1, OverlayPointerKind.Mouse, 10);
            ink.OnPointerDown(mouse);
            ink.OnPointerMove(mouse with { X = 250, Y = 180 });
            ink.OnPointerUp(mouse with { X = 250, Y = 180 });
            Check("hand tool drags the camera without creating ink", ink.ViewTransform.Translation == new Vector2(100, 30) && ink.Document.Count == 0);
            Invoke(Find(workspace.Window.Content, "画笔"));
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
            Invoke(Find(workspace.Window.Content, "适合内容"));
            await Task.Delay(120);
            Check("fit content returns to distant writing", Vector2.Distance(Vector2.Transform(stroke.Bounds.Center, ink.ViewTransform), ink.ViewCenter) < 1);
            var savedView = ink.ViewTransform;
            string path = Path.Combine(directory, "continuous.icboard");
            var type = workspace.GetType();
            var save = type.GetMethod("SaveToAsync", BindingFlags.Instance | BindingFlags.NonPublic);
            var open = type.GetMethod("SwitchAsync", BindingFlags.Instance | BindingFlags.NonPublic);
            Check("save completes", await (Task<bool>)save.Invoke(workspace, [path]));
            await (Task)open.Invoke(workspace, [false, null]);
            Check("new document resets camera, ink and history", workspace.Controller.Document.Count == 0 && workspace.Controller.ViewTransform == Matrix3x2.Identity
                && workspace.Controller.History.UndoCount == 0);
            await (Task)open.Invoke(workspace, [true, path]);
            var restored = workspace.Controller;
            Check("reopening restores the camera and editable world-space ink", restored.Document.Count == 1
                && restored.Document.Strokes[0].Points[0].Position == position && restored.ViewTransform == savedView);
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
            using (var runtime = services.Modules)
            {
                runtime.Dispose();
                Check("module cleanup releases its workspace and launcher", shell.OpenWindows.OfType<IInfiniteBoardWorkspace>().Count() == 0
                    && shell.ExtensionCommands.All(command => command.PluginId != "inkcanvas.infinite-board"));
            }

            void OpenMore() => Invoke(Find(bar.Bar, "工具"));
        }
        catch (Exception error) { checks.Add(new { check = "infinite board exception", passed = false, error = error.ToString() }); }
        finally
        {
            await File.WriteAllTextAsync(Path.Combine(directory, "infinite-board.json"), JsonSerializer.Serialize(checks, new JsonSerializerOptions { WriteIndented = true }));
            Application.Current.Exit();
        }

        void Check(string check, bool passed) => checks.Add(new { check, passed });
    }

    private static TouchIconButton Find(DependencyObject root, string label) => Descendants(root).OfType<TouchIconButton>().Single(button => button.Label == label);
    private static void Invoke(TouchIconButton button) => ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Descendants(VisualTreeHelper.GetChild(root, i))) yield return child;
    }
}
