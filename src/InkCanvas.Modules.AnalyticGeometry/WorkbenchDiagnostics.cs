using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using InkCanvas.AnalyticGeometry.Algebra;
using InkCanvas.AnalyticGeometry.Construction;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Ink;
using InkCanvas.Features.Persistence;
using InkCanvas.Host.Contracts;
using InkCanvas.Ink.Rendering;
using InkCanvas.Platform.Interop;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Svg;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Windows.System;

namespace InkCanvas.Modules.AnalyticGeometry;

public static class WorkbenchDiagnostics
{
    public static async Task RunAsync(ICanvasToolsHost host, string directory)
    {
        var checks = new List<object>();
        GeometryWorkbenchWindow window = null;
        try
        {
            var target = host.CaptureTarget();
            var legacy = target.Controller.Selection.FirstOrDefault(stroke => stroke.ShapeSource?.Provider == PlotShapes.Provider);
            if (legacy is not null)
            {
                var originalFrame = legacy.ObjectFrame;
                window = new(host); window.Activate(); await window.CalculateAsync();
                Check("legacy formula opens in native workbench", window.Document.State.Objects.Any(item => item.Label == "g") && window.Evaluation.Values["g"].Defined);
                bool migrated = window.InsertShape();
                var converted = target.Controller.Selection.FirstOrDefault(stroke => stroke.ShapeSource?.Provider == ConstructionShapes.Provider);
                Check("legacy migration retains style and object placement", migrated && converted is not null
                    && converted.Attributes.Color == legacy.Attributes.Color && Math.Abs(converted.Attributes.BaseWidth - legacy.Attributes.BaseWidth) < .001
                    && System.Numerics.Vector2.Distance(originalFrame.Corners(System.Numerics.Matrix3x2.Identity)[0],converted.ObjectFrame.Corners(System.Numerics.Matrix3x2.Identity)[0]) < .01
                    && System.Numerics.Vector2.Distance(originalFrame.Corners(System.Numerics.Matrix3x2.Identity)[2],converted.ObjectFrame.Corners(System.Numerics.Matrix3x2.Identity)[2]) < .01, window.StatusText);
                window.Close(); window = null;
            }
            target.Controller.ClearSelection();
            window = new(host); window.Activate(); await Task.Delay(400);
            Check("native workbench uses shared WinUI title bar", window.ExtendsContentIntoTitleBar && window.Content is Controls.Controls.WindowFrame);
            Check("workbench has normal z-order", window.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter { IsAlwaysOnTop: false }
                && !NativeMethods.HasExStyle(WinRT.Interop.WindowNative.GetWindowHandle(window), NativeMethods.WS_EX_TOPMOST));
            window.FormulaInput.Text = "h(x)=";
            window.FormulaInput.FocusInput();
            var nativeFormula = Descendants(window.FormulaInput).OfType<RichEditBox>().SingleOrDefault();
            window.Keyboard.SendKey("分数");
            Check("workbench fraction template selects its numerator in the inline editor",
                nativeFormula?.TextDocument.Selection.Text == "□" && window.FormulaMathML?.Contains("mfrac") == true,
                new { window.FormulaInput.Text, selection = nativeFormula?.TextDocument.Selection.Text, window.FormulaMathML, window.StatusText });
            window.Keyboard.SendKey("x"); window.Keyboard.SendKey("x²"); window.Keyboard.SendKey("⇥"); window.Keyboard.SendKey("2");
            await Task.Delay(200);
            Check("workbench keyboard fills and navigates structural placeholders",
                !window.FormulaInput.Text.Contains('□') && window.FormulaMathML?.Contains("msup") == true
                    && window.FormulaMathML.Contains("mfrac"), new { window.FormulaInput.Text, window.FormulaMathML });
            Check("main plugin entry displays MathML before creating a shape", window.FormulaMathML?.Contains("mfrac", StringComparison.Ordinal) == true,
                new { nativeRichEdit = window.FormulaUsesRichEdit });
            window.Execute(window.FormulaInput.Text); await window.CalculateAsync();
            Check("template expression uses the normal construction and algebra pipeline", window.Evaluation.Values.GetValueOrDefault("h")?.Defined == true);
            window.FormulaInput.Text = "k(x)=(x)/(7)";
            window.FormulaInput.FocusInput();
            await Task.Delay(70);
            int denominatorLength = 0;
            if (nativeFormula is not null)
            {
                var document = nativeFormula.TextDocument;
                var denominator = document.GetRange(0, 0);
                denominatorLength = denominator.FindText("7", int.MaxValue, FindOptions.None);
                if (denominatorLength > 0)
                {
                    document.Selection.SetRange(denominator.StartPosition, denominator.EndPosition);
                    document.Selection.TypeText("4");
                }
                await Task.Delay(70);
            }
            Check("native text selection edits a denominator without rebuilding the fraction",
                window.FormulaInput.Text == "k(x)=(x)/(4)" && window.FormulaMathML?.Contains("mfrac") == true,
                new { window.FormulaInput.Text, window.FormulaMathML, denominatorLength,
                    documentText = nativeFormula?.TextDocument.GetRange(0, int.MaxValue).Text });
            var workbench = (Controls.Controls.WindowFrame)window.Content;
            var backdrop = workbench.Background;
            workbench.Background = new SolidColorBrush(workbench.ActualTheme == ElementTheme.Dark
                ? Windows.UI.Color.FromArgb(255, 32, 32, 32) : Windows.UI.Color.FromArgb(255, 243, 243, 243));
            try { await ScreenshotAsync(window, Path.Combine(directory, "math-inline-editor.png")); }
            finally { workbench.Background = backdrop; }
            window.FormulaInput.Text = "(x)/(3)";
            if (nativeFormula is not null)
            {
                var document = nativeFormula.TextDocument;
                int last = document.GetRange(0, int.MaxValue).EndPosition - 1;
                document.Selection.SetRange(0, last);
                window.Keyboard.SendKey("平方根");
            }
            Check("a selected fraction can be wrapped in an editable square root",
                window.FormulaMathML?.Contains("msqrt") == true && window.FormulaMathML.Contains("mfrac"),
                new { window.FormulaInput.Text, window.FormulaMathML });
            window.FormulaInput.Text = "12";
            window.Keyboard.SendKey("x²");
            Check("square applies to the entire number before the caret", window.FormulaInput.Text == "(12)^(2)", window.FormulaInput.Text);
            window.FormulaInput.Text = "";
            nativeFormula?.TextDocument.Selection.TypeText("A=(4,5)");
            await Task.Delay(60);
            Check("physical keyboard text path accepts a geometry definition in the same editor",
                window.FormulaInput.Text == "A=(4,5)", window.FormulaInput.Text);
            var keyboardPanel = Descendants(window.Content).OfType<Expander>().Single(item => AutomationProperties.GetName(item) == "数学键盘与手写输入");
            keyboardPanel.IsExpanded = true;
            (window.Content as FrameworkElement)?.UpdateLayout();
            await Task.Delay(150);
            var keys = Descendants(window.Keyboard).OfType<Button>().Where(button => AutomationProperties.GetName(button).StartsWith("公式键 ")).ToArray();
            Check("formula keyboard uses touch-sized keys across its input width", keys.Length > 20 && keys.All(button => button.ActualHeight >= 44 && button.ActualWidth >= 44));
            var fractionKey = Key("分数");
            window.FormulaInput.Text = "";
            InvokeKey("分数"); InvokeKey("2"); InvokeKey("⇥"); InvokeKey("3");
            Check("formula key buttons preserve focused fraction placeholders", window.FormulaMathML?.Contains("mfrac") == true
                && window.FormulaInput.Text.Contains("2") && window.FormulaInput.Text.Contains("3") && !window.FormulaInput.Text.Contains('□'),
                window.FormulaInput.Text);
            var keyboardTabs = Descendants(window.Keyboard).OfType<Controls.Controls.SegmentedSelector>()
                .Single(item => AutomationProperties.GetName(item) == "公式键盘分类");
            keyboardTabs.SelectedIndex = 2;
            await Task.Delay(80);
            window.FormulaInput.Text = "";
            var shift = (ToggleButton)Key("⇧");
            ((IToggleProvider)new ToggleButtonAutomationPeer(shift).GetPattern(PatternInterface.Toggle)).Toggle();
            InvokeKey("A"); InvokeKey("b");
            Check("letter page supports one-shot uppercase and preserves editor focus", window.FormulaInput.Text == "Ab"
                && shift.IsChecked == false, window.FormulaInput.Text);
            window.FormulaInput.Text = "KeyboardPoint=(2,3)";
            InvokeKey(FormulaKeyboard.ConfirmKey);
            await window.CalculateAsync();
            Check("keyboard confirmation uses the normal construction submission path", window.FormulaInput.Text.Length == 0
                && window.Evaluation?.Values.GetValueOrDefault("KeyboardPoint")?.Origin.X == 2);
            keyboardTabs.SelectedIndex = 0;
            await Task.Delay(80);
            Check("returning to a keypad page reuses button controls", ReferenceEquals(fractionKey, Key("分数"))
                && Key("⌫") is RepeatButton { Interval: < 100 });
            await ScreenshotAsync(window, Path.Combine(directory, "math-keyboard.png"));
            double keyboardMaxWidth = window.Keyboard.MaxWidth;
            window.Keyboard.MaxWidth = 336;
            await Task.Delay(120);
            var compactKeys = Descendants(window.Keyboard).OfType<ButtonBase>()
                .Where(button => AutomationProperties.GetName(button).StartsWith("公式键 ")).ToArray();
            Check("compact keyboard wraps categories and keeps confirmed touch targets", compactKeys.Length >= 24
                && compactKeys.All(button => button.ActualHeight >= 44 && button.ActualWidth >= 44)
                && Key(FormulaKeyboard.ConfirmKey).ActualWidth >= 60,
                new { window.Keyboard.ActualWidth, keyWidth = compactKeys.Min(button => button.ActualWidth) });
            await ScreenshotAsync(window, Path.Combine(directory, "math-keyboard-compact.png"));
            window.Keyboard.MaxWidth = keyboardMaxWidth;

            ButtonBase Key(string key) => Descendants(window.Keyboard).OfType<ButtonBase>()
                .Single(button => AutomationProperties.GetAutomationId(button) == "FormulaKey:" + key);
            void InvokeKey(string key) => ((IInvokeProvider)FrameworkElementAutomationPeer.CreatePeerForElement(Key(key))
                .GetPattern(PatternInterface.Invoke)).Invoke();

            window.FormulaInput.Text = "[[1,2],[3/2,-1/2]]";
            await Task.Delay(150);
            Check("workbench displays matrix and fraction structure", window.FormulaMathML?.Contains("mtable", StringComparison.Ordinal) == true);
            var surface = (FrameworkElement)window.Content;
            surface.RequestedTheme = ElementTheme.Dark;
            await Task.Delay(150);
            Check("formula keyboard and dock follow the dark theme", window.Keyboard.ActualTheme == ElementTheme.Dark
                && ((Border)window.Keyboard.Content).Background is SolidColorBrush { Color.R: < 75, Color.A: 255 }
                && keyboardPanel.Background is SolidColorBrush { Color.R: < 75, Color.A: 255 }
                && Descendants(Key("分数")).OfType<Border>().Any(border => border.Background is SolidColorBrush { Color.R: > 200 }));
            await ScreenshotAsync(window, Path.Combine(directory, "math-dark.png"));
            surface.RequestedTheme = ElementTheme.Light;
            await Task.Delay(100);
            await ScreenshotAsync(window, Path.Combine(directory, "math-matrix.png"));
            window.FormulaInput.Text = "f(x)=";
            await Task.Delay(150);
            Check("incomplete input stays in the single formula editor", window.FormulaInput.Text == "f(x)="
                && !Descendants(window.FormulaInput).OfType<TextBox>().Any()
                && !Descendants(window.FormulaInput).OfType<MathFormulaView>().Any());
            await CheckHandwritingAsync(window, keyboardPanel, Check);
            window.FormulaInput.Text = "";
            keyboardPanel.IsExpanded = false;
            foreach (var example in GeometryWorkbenchWindow.ExampleCommands)
            {
                try
                {
                    if (example.Group == "CAS")
                    {
                        var result = await Task.Run(() => ComputerAlgebra.Calculate(example.Input));
                        Check("CAS example " + example.Name, result.Exact.Length > 0, result.Exact);
                    }
                    else
                    {
                        window.Document.Load(new()); window.Execute(example.Input); await window.CalculateAsync();
                        var errors = window.Evaluation?.Values.Where(pair => !pair.Value.Defined).Select(pair => pair.Key + " " + pair.Value.Error).ToArray();
                        Check("construction example " + example.Name, errors?.Length == 0, errors);
                    }
                }
                catch (Exception ex) { Check("example " + example.Name, false, ex.ToString()); }
            }
            window.Document.Load(new());
            window.Execute("a=2;show=Checkbox(true);input=InputBox(a);choice=Dropdown({1,2,3},2);next=Button(\"下一步\")");
            window.Document.Update("next", item => item with { OnClick = "js: ggbApplet.setValue('a',ggbApplet.getValue('a')+1);" });
            await window.CalculateAsync(); await Task.Delay(100);
            var nextButton = Descendants(window.Content).OfType<Button>().FirstOrDefault(button => button.Content?.ToString() == "下一步");
            Check("native graph hosts interactive controls", nextButton is not null && Descendants(window.Content).OfType<TextBox>().Any(box => box.Header?.ToString() == "a"));
            if (nextButton is not null)
            {
                ((IInvokeProvider)new ButtonAutomationPeer(nextButton).GetPattern(PatternInterface.Invoke)).Invoke();
                for (int i = 0; i < 40 && window.Evaluation?.Values.GetValueOrDefault("a")?.Number != 3; i++) await Task.Delay(50);
                Check("native button runs local JavaScript and refreshes dependencies", window.Evaluation?.Values.GetValueOrDefault("a")?.Number == 3);
            }
            window.Document.Load(new());
            var input = window.FormulaInput;
            input.Text = "a=1;A=(-3,0);B=(3,2);M=Midpoint(A,B);s=Segment(A,B);f(x)=a*x^2";
            var create = Descendants(window.Content).OfType<Button>().First(button => button.Content?.ToString() == "创建 / 更新");
            ((IInvokeProvider)new ButtonAutomationPeer(create).GetPattern(PatternInterface.Invoke)).Invoke();
            await window.CalculateAsync();
            Check("native command input creates linked objects", window.Evaluation?.Values["M"].Origin.X == 0);
            input.Text = "x";
            window.Keyboard.SendKey("x²");
            Check("native math keyboard preserves caret insertion", input.MathML?.Contains("msup") == true, input.Text);
            input.Text = "Integral(f,x,0,3)";
            var tabs = Descendants(window.Content).OfType<Controls.Controls.SegmentedSelector>()
                .First(selector => AutomationProperties.GetName(selector) == "工作区视图切换");
            tabs.SelectedIndex = 2;
            await window.CalculateCasAsync();
            await Task.Delay(80);
            Check("CAS input resolves geometry function definitions", window.LastCasResult?.Exact == "9"
                && Descendants(window.Content).OfType<TextBox>().Any(box => box.IsReadOnly && box.Text == "9"), window.LastCasResult);
            window.FormulaInput.Text = "$1+1";
            await window.CalculateCasAsync();
            Check("native CAS worksheet persists and evaluates dynamic row references",
                window.LastCasResult?.Exact == "10" && window.Document.State.CasRows.Count == 2 && window.Document.State.CasRows[1].Input == "$1+1",
                window.LastCasResult);
            window.FormulaInput.Text = "casCurve(t):=a*t^3";
            await window.CalculateCasAsync();
            await window.CalculateAsync();
            Check("native CAS shares an assigned function with the construction",
                window.Evaluation?.Values.GetValueOrDefault("casCurve")?.Kind == GeometryKind.Function);
            for (int attempt = 0; attempt < 20 && !Descendants(window.Content).OfType<ToggleButton>()
                .Any(toggle => AutomationProperties.GetName(toggle) == "在图形区显示 casCurve"); attempt++)
                await Task.Delay(50);
            var casVisibility = Descendants(window.Content).OfType<ToggleButton>()
                .FirstOrDefault(toggle => AutomationProperties.GetName(toggle) == "在图形区显示 casCurve");
            Check("native CAS function row has graphics visibility control", casVisibility?.IsChecked == true);
            window.Document.SetCasRows(CasWorksheet.Remove(window.Document.State.CasRows, 2));
            tabs.SelectedIndex = 0;
            window.Document.BeginGesture(); window.Execute("A=(-5,2)"); window.Execute("A=(-7,4)"); window.Document.EndGesture();
            await window.CalculateAsync();
            Check("point edits update dependent geometry", window.Evaluation.Values["M"].Origin.X == -2 && window.Evaluation.Values["M"].Origin.Y == 3);
            window.Document.Undo(); await window.CalculateAsync();
            Check("drag transaction undoes in one step", window.Evaluation.Values["A"].Origin.X == -3);
            var watch = Stopwatch.StartNew();
            for (int i = 0; i < 40; i++) window.Execute("a=" + ComputerAlgebra.Number(i / 10d));
            await window.CalculateAsync();
            Check("rapid parameters coalesce to latest result", window.Evaluation.Values["a"].Number == 3.9 && watch.ElapsedMilliseconds < 3000, new { ms = watch.ElapsedMilliseconds });
            var live = Descendants(window.Content).OfType<CheckBox>().First(box => box.Content?.ToString() == "实时预览到画布");
            window.Execute("T=Text(\"O 中文\",(3,-2))");
            window.Document.Update("T", item => item with { Color = 0xFF9A145B });
            window.Document.Update("B", item => item with { ShowLabel = false, Color = 0xFF116622 });
            await window.CalculateAsync();
            live.IsChecked = true;
            Check("native workbench previews without committing", target.Controller.ExtensionPreview.Count > 0);
            Check("preview keeps visible text and respects label visibility",
                target.Controller.ExtensionPreview.Any(stroke => stroke.ShapeSource?.IsFill == true && stroke.Attributes.Color.R == 0x9A)
                && !target.Controller.ExtensionPreview.Any(stroke => stroke.ShapeSource?.IsFill == true && stroke.Attributes.Color.G == 0x66));
            int count = target.Controller.Document.Count;
            Check("workbench inserts grouped editable contours", window.InsertShape(), window.StatusText);
            var group = target.Controller.Selection.FirstOrDefault()?.ShapeSource;
            Check("construction metadata round trips", group?.Provider == ConstructionShapes.Provider
                && ConstructionExport.Decode(group.Definition).Objects.Any(item => item.Label == "M"));
            var fills = target.Controller.Selection.Where(stroke => stroke.ShapeSource?.IsFill == true).ToArray();
            Check("inserted text and labels share the editable construction group",
                fills.Length >= 3 && fills.All(stroke => stroke.ShapeSource.GroupId == group?.GroupId)
                && fills.Any(stroke => stroke.Attributes.Color.PackedArgb == 0xFF9A145B && stroke.FillContours().Count() > 3));
            Check("canvas insertion keeps coordinate tick labels", fills.Any(stroke => stroke.Attributes.Color.PackedArgb == 0xFF64748B));
            int inserted = target.Controller.Document.Count;
            target.Controller.Undo(); Check("construction insertion is a single undo step", target.Controller.Document.Count == count);
            target.Controller.Redo(); Check("construction insertion is a single redo step", target.Controller.Document.Count == inserted);
            string archive = Path.Combine(directory, "construction.icink"); InkFileStore.Save(archive, target.Controller.Document.Strokes);
            var restored = InkFileStore.Load(archive);
            Check("canvas archive retains full construction", restored.Any(stroke => stroke.ShapeSource?.Provider == ConstructionShapes.Provider));
            var textStroke = restored.Single(stroke => stroke.ShapeSource?.IsFill == true && stroke.Attributes.Color.PackedArgb == 0xFF9A145B);
            using (var bitmap = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), Math.Max(1, (float)Math.Ceiling(textStroke.Bounds.Width + 12)),
                Math.Max(1, (float)Math.Ceiling(textStroke.Bounds.Height + 12)), 96))
            using (var renderer = new StrokeRenderer())
            {
                using (var draw = bitmap.CreateDrawingSession())
                {
                    draw.Clear(Microsoft.UI.Colors.White);
                    renderer.Draw(draw, textStroke, System.Numerics.Matrix3x2.CreateTranslation(6 - textStroke.Bounds.Left, 6 - textStroke.Bounds.Top));
                }
                Check("restored text glyphs render as filled ink", bitmap.GetPixelColors().Count(pixel => pixel.G < 130 && pixel.R > 120) > 50);
                await bitmap.SaveAsync(Path.Combine(directory, "inserted-geometry-text.png"), CanvasBitmapFileFormat.Png);
            }
            var textOnly = new ConstructionSnapshot { Axes = false, Objects = [window.Document.State.Objects.Single(item => item.Label == "T")] };
            var textOnlyInk = ConstructionShapes.Create(textOnly, new ConstructionKernel().Evaluate(textOnly), System.Numerics.Matrix3x2.Identity,
                ConstructionTypography.Default, new ConstructionTextOutlines());
            Check("text-only constructions can be inserted with editable metadata", textOnlyInk is [{ ShapeSource.IsFill: true }]
                && ConstructionExport.Decode(textOnlyInk[0].ShapeSource.Definition).Objects.Single().Label == "T");
            string workspace = Path.Combine(directory, "construction.icgeo");
            await ConstructionDocument.SaveAsync(workspace, window.Document.State);
            Check("workspace retains definitions", (await ConstructionDocument.OpenAsync(workspace)).Objects.Count == window.Document.State.Objects.Count);
            var svg = ConstructionExport.Svg(window.Document.State, window.Evaluation);
            await File.WriteAllTextAsync(Path.Combine(directory, "construction.svg"), svg);
            using (var document = CanvasSvgDocument.LoadFromXml(CanvasDevice.GetSharedDevice(), svg))
            using (var bitmap = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), 1000, 750, 96))
            {
                using (var ds = bitmap.CreateDrawingSession()) { ds.Clear(Microsoft.UI.Colors.White); ds.DrawSvg(document, new Windows.Foundation.Size(1000, 750)); }
                await bitmap.SaveAsync(Path.Combine(directory, "construction.png"), CanvasBitmapFileFormat.Png);
                Check("native SVG and PNG render nonempty geometry", bitmap.GetPixelBytes().Count(b => b < 220) > 1000);
            }
            GeometryWorkbenchWindow.ExportPdf(Path.Combine(directory, "construction.pdf"), window.Document.State, window.Evaluation);
            Check("native vector PDF export", new FileInfo(Path.Combine(directory, "construction.pdf")).Length > 300);
            await File.WriteAllTextAsync(Path.Combine(directory, "construction-pstricks.tex"),
                ConstructionExport.Pstricks(window.Document.State, window.Evaluation));
            var animation = window.Document.State with
            {
                Objects = window.Document.State.Objects.Select(item => item.Label == "a" ? item with { Animate = true } : item).ToList(),
            };
            string gifPath = Path.Combine(directory, "construction.gif");
            await window.WriteAnimatedGifAsync(gifPath, animation);
            using (var gif = File.OpenRead(gifPath).AsRandomAccessStream())
            {
                var decoder = await BitmapDecoder.CreateAsync(BitmapDecoder.GifDecoderId, gif);
                var first = await decoder.GetFrameAsync(0);
                var later = await decoder.GetFrameAsync(16);
                var firstPixels = (await first.GetPixelDataAsync()).DetachPixelData();
                var laterPixels = (await later.GetPixelDataAsync()).DetachPixelData();
                Check("animated GIF contains 64 changing frames", decoder.FrameCount == 64
                    && decoder.PixelWidth == 480 && decoder.PixelHeight == 360 && !firstPixels.SequenceEqual(laterPixels));
            }
            await ScreenshotAsync(window, Path.Combine(directory, "workbench-2d.png"));
            window.Document.Load(new() { ThreeDimensional = true });
            window.Execute("g=Cube((-2,-2,-2),4);p=Plane((0,0,0),Vector((1,1,1)));c=Intersect(p,g)");
            await window.CalculateAsync(); await Task.Delay(180);
            Check("3D view renders solid and section", window.Evaluation.Values["c"].Paths.Count > 0);
            Check("3D mode button follows loaded construction", Descendants(window.Content).OfType<Controls.Controls.SegmentedSelector>().Any(selector => selector.SelectedIndex == 1));
            await ScreenshotAsync(window, Path.Combine(directory, "workbench-3d.png"));
            window.Document.SetView(window.Document.State with { Perspective = true, Anaglyph = true });
            await ScreenshotAsync(window, Path.Combine(directory, "workbench-anaglyph.png"));
            window.Document.SetView(window.Document.State with { AnaglyphBlue = true });
            await ScreenshotAsync(window, Path.Combine(directory, "workbench-anaglyph-blue.png"));
            window.Document.Load(new());
            window.Execute("a=0;A=(0,0);B=(2,0);M=Midpoint(A,B)");
            await window.CalculateAsync();
            window.Document.RegisterEvent("*", "OnRename", "js: if (eventTarget === 'P' && previousEventTarget === 'A') ggbApplet.setValue('a', 7);");
            window.Execute("Rename(A,P)");
            for (int attempt = 0; attempt < 20 && window.Document.State.Objects.First(item => item.Label == "a").Definition != "7"; attempt++)
                await Task.Delay(20);
            await window.CalculateAsync();
            Check("construction event registration preserves rename context and dependent geometry",
                window.Evaluation.Values["a"].Number == 7 && window.Evaluation.Values["M"].Origin.X == 1);

            string geoGebra = Path.Combine(directory, "applet.ggb");
            using (var file = File.Create(geoGebra))
            using (var ggb = new ZipArchive(file, ZipArchiveMode.Create))
            {
                using (var xml = new StreamWriter(ggb.CreateEntry("geogebra.xml").Open()))
                    xml.Write("""
                        <geogebra><construction>
                          <element type="numeric" label="n"><value val="0"/></element>
                          <element type="numeric" label="mode"><value val="0"/></element>
                          <element type="button" label="next"><caption val="Next"/><listener type="objectClick" val="nextStep"/></element>
                        </construction></geogebra>
                        """);
                using var js = new StreamWriter(ggb.CreateEntry("geogebra_javascript.js").Open());
                js.Write("""
                    function ggbOnInit() {
                        ggbApplet.setValue('n', 1);
                        ggbApplet.registerClientListener(onClient);
                    }
                    function onClient(event) {
                        if (event.type === 'setMode') ggbApplet.setValue('mode', Number(event.argument));
                    }
                    function nextStep() { ggbApplet.setValue('n', ggbApplet.getValue('n') + 1); }
                    """);
            }
            await window.OpenConstructionAsync(geoGebra);
            Check("GeoGebra opens through the workbench and runs applet initialization", window.Evaluation.Values["n"].Number == 1);
            var next = Descendants(window.Content).OfType<Button>().First(button => Equals(button.Content, "Next"));
            ((IInvokeProvider)new ButtonAutomationPeer(next).GetPattern(PatternInterface.Invoke)).Invoke();
            for (int attempt = 0; attempt < 30 && window.Document.State.Objects.First(item => item.Label == "n").Definition != "2"; attempt++)
                await Task.Delay(20);
            await window.CalculateAsync();
            Check("imported GeoGebra control dispatches its object listener", window.Evaluation.Values["n"].Number == 2);
            tabs.SelectedIndex = 3;
            await Task.Delay(100);
            var attachmentTool = Descendants(window.Content).OfType<Button>()
                .Single(button => AutomationProperties.GetName(button) == "几何工具 附着 / 脱离");
            ((IInvokeProvider)new ButtonAutomationPeer(attachmentTool).GetPattern(PatternInterface.Invoke)).Invoke();
            for (int attempt = 0; attempt < 30 && window.Document.State.Objects.First(item => item.Label == "mode").Definition != "67"; attempt++)
                await Task.Delay(20);
            await window.CalculateAsync();
            Check("selecting attachment tool emits the GeoGebra mode number", window.Evaluation.Values["mode"].Number == 67);

            window.Document.Load(new());
            window.Execute("A=(-6,-2);B=(2,-2);s=Segment(A,B);c=Circle((5,3),2);"
                + "l=Line((-7,6),(-7,2));m=Line((-9,4),(-5,4))");
            await window.CalculateAsync();
            var view = Descendants(window.Content).OfType<ConstructionView>().Single();
            async Task SelectDrawingTool(string name)
            {
                var button = Descendants(window.Content).OfType<Button>()
                    .Single(candidate => AutomationProperties.GetName(candidate) == "几何工具 " + name);
                ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
                await Task.Delay(35);
            }
            void Pick(double x, double y) => view.PickConstructionAt(view.Project(new(x, y)));
            GeometryValue LastValue() => window.Evaluation.Values[window.Document.State.Objects[^1].Label];

            int originalCount = window.Document.State.Objects.Count;
            await SelectDrawingTool("中点 / 中心");
            Pick(-3, -2);
            await window.CalculateAsync();
            Check("midpoint tool accepts a segment with no helper point", window.Document.State.Objects.Count == originalCount + 1
                && LastValue().Kind == GeometryKind.Point && LastValue().Origin == new GeoVector(-2, -2));
            Pick(5, 5);
            await window.CalculateAsync();
            Check("midpoint tool accepts a circle", LastValue().Origin == new GeoVector(5, 3));
            window.Execute("B=(4,-2)");
            await window.CalculateAsync();
            var midpoint = window.Document.State.Objects.Single(item => item.Definition == "Midpoint(s)");
            Check("midpoint follows an edited endpoint", window.Evaluation.Values[midpoint.Label].Origin == new GeoVector(-1, -2));

            await SelectDrawingTool("角平分线");
            int beforeBisectors = window.Document.State.Objects.Count;
            Pick(-7, 6);
            Pick(-4, 4);
            await window.CalculateAsync();
            var bisectors = window.Document.State.Objects.Skip(beforeBisectors).Select(item => window.Evaluation.Values[item.Label]).ToArray();
            Check("angle bisector creates two independently selectable lines", bisectors.Length == 2
                && bisectors.All(value => value.Kind == GeometryKind.Line) && Math.Abs(bisectors[0].Direction.Dot(bisectors[1].Direction)) < 1e-8);
            await SelectDrawingTool("交点");
            Pick(-7, 4);
            await window.CalculateAsync();
            Check("intersection tool selects both paths at their crossing", LastValue().Kind == GeometryKind.Point
                && LastValue().Origin == new GeoVector(-7, 4));
            await SelectDrawingTool("斜率");
            int beforeInvalidPick = window.Document.State.Objects.Count;
            Pick(0, 6);
            Check("object-only tool ignores empty space", window.Document.State.Objects.Count == beforeInvalidPick);
            await SelectDrawingTool("距离 / 长度");
            Pick(-3, -2);
            await window.CalculateAsync();
            Check("length tool creates a dynamic canvas measurement", LastValue().Number == 10 && LastValue().TextAnchor == new GeoVector(-1, -2));
            await SelectDrawingTool("对象上的点");
            Pick(5, 3);
            await window.CalculateAsync();
            Check("point tool places a constrained region point", LastValue().AttachmentTarget?.Kind == GeometryKind.Circle
                && ConstructionDocument.IsRegionPoint(window.Document.State.Objects[^1]));

            await SelectDrawingTool("定半径圆");
            int beforeDialog = window.Document.State.Objects.Count;
            Pick(0, -4);
            await Task.Delay(150);
            var root = (FrameworkElement)window.Content;
            ContentDialog RadiusDialog() => VisualTreeHelper.GetOpenPopupsForXamlRoot(root.XamlRoot)
                .Where(popup => popup.IsOpen).SelectMany(popup => Descendants(popup.Child)).OfType<ContentDialog>().FirstOrDefault();
            async Task<ContentDialog> WaitForRadiusDialog()
            {
                for (int attempt = 0; attempt < 20; attempt++)
                {
                    if (RadiusDialog() is { } dialog) return dialog;
                    await Task.Delay(50);
                }
                throw new InvalidOperationException($"Radius dialog did not open. {window.StatusText}");
            }
            async Task InvokeDialogButtonAsync(string name)
            {
                var dialog = await WaitForRadiusDialog();
                var buttons = Descendants(dialog).OfType<Button>().ToArray();
                var button = buttons.FirstOrDefault(candidate => candidate.Name == name)
                    ?? throw new InvalidOperationException($"Missing {name}. Buttons: {string.Join(", ", buttons.Select(candidate => candidate.Name))}");
                ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
                for (int attempt = 0; attempt < 60; attempt++)
                {
                    await Task.Delay(50);
                    if (!window.HasOpenToolDialog && RadiusDialog() is null) return;
                }
                throw new InvalidOperationException($"Tool dialog did not close after {name}. {window.StatusText}");
            }
            await InvokeDialogButtonAsync("CloseButton");
            Check("cancelling radius input leaves no extra center point", window.Document.State.Objects.Count == beforeDialog);
            Pick(0, -4);
            await InvokeDialogButtonAsync("PrimaryButton");
            await window.CalculateAsync();
            Check("confirming radius input creates the center and circle", window.Document.State.Objects.Count == beforeDialog + 2
                && LastValue().Radius == 3);
            window.Document.Undo();
            await window.CalculateAsync();
            Check("one undo removes the circle and its new center", window.Document.State.Objects.Count == beforeDialog);

            window.Document.Load(new());
            window.Execute("A=(-5,-2);B=(-1,-2);C=(-5,-2);s=Segment(A,B);l=Line((3,-3),(3,4));"
                + "m=Line((0,2),(6,2));c=Circle((5,-2),1)");
            await window.CalculateAsync();
            await SelectDrawingTool("点");
            int beforePoint = window.Document.State.Objects.Count;
            Pick(-5, -2);
            Check("point tool reuses an overlapping existing point", window.Document.State.Objects.Count == beforePoint);
            Pick(-3, -1.9);
            await window.CalculateAsync();
            Check("point tool snaps to a segment and constrains the new point", LastValue().AttachmentTarget?.Kind == GeometryKind.Segment
                && Math.Abs(LastValue().Origin.Y + 2) < 1e-8);
            Pick(3, 2);
            await window.CalculateAsync();
            Check("point tool creates a dependent intersection when clicking a crossing", LastValue().Origin == new GeoVector(3, 2)
                && window.Document.State.Objects[^1].Definition.StartsWith("ConstructionOutput(Intersect(", StringComparison.Ordinal));

            await SelectDrawingTool("交点");
            int beforeIntersections = window.Document.State.Objects.Count;
            window.Execute("k=Line((2,-2),(7,-2))");
            await window.CalculateAsync();
            Pick(5, -1); Pick(2, -2);
            await window.CalculateAsync();
            var intersections = window.Document.State.Objects.Skip(beforeIntersections + 1)
                .Select(item => window.Evaluation.Values[item.Label]).ToArray();
            Check("two-object intersection creates separately named points", intersections.Length == 2
                && intersections.All(value => value.Kind == GeometryKind.Point)
                && intersections.Select(value => value.Origin.X).Order().SequenceEqual(new[] { 4d, 6d }));

            await SelectDrawingTool("多边形");
            int beforePolygon = window.Document.State.Objects.Count;
            Pick(-7, 5); Pick(-3, 5); Pick(-4, 6.5); Pick(-7, 5);
            await window.CalculateAsync();
            var polygonObjects = window.Document.State.Objects.Skip(beforePolygon).ToArray();
            Check("polygon commits vertices and independently selectable sides", polygonObjects.Length == 7
                && polygonObjects.Count(item => window.Evaluation.Values[item.Label].Kind == GeometryKind.Segment) == 3
                && polygonObjects.Count(item => window.Evaluation.Values[item.Label].Kind == GeometryKind.Polygon) == 1);
            window.Document.Undo();
            await window.CalculateAsync();
            Check("undo removes polygon and generated outputs together", window.Document.State.Objects.Count == beforePolygon);

            await SelectDrawingTool("移动 / 选择");
            view.Focus(FocusState.Programmatic);
            var overlapping = view.PickObjectsAt(view.Project(new(-5, -2)));
            Check("both coincident points and the underlying segment can be picked",
                new[] { "A", "C", "s" }.All(label => overlapping.Any(item => item.Label == label)));
            Check("closest point wins across nearby point hit areas", view.PickObject(view.Project(new(-3.01, -2)))?.Label == "D");
            window.ShowGraphicsContext(view.Project(new(-5, -2)));
            await Task.Delay(120);
            IEnumerable<MenuFlyoutItemBase> MenuItems() => VisualTreeHelper.GetOpenPopupsForXamlRoot(root.XamlRoot)
                .Where(popup => popup.IsOpen).SelectMany(popup => Descendants(popup.Child)).OfType<MenuFlyoutItemBase>();
            Check("context flyout lists both overlapping points", new[] { "A", "C" }.All(label =>
                MenuItems().OfType<MenuFlyoutSubItem>().Any(entry => entry.Text == label)));
            window.ShowGraphicsContext(view.Project(new(8, 6)));
            await Task.Delay(150);
            var axes = MenuItems().OfType<ToggleMenuFlyoutItem>().Single(item => item.Text == "显示坐标轴");
            bool hadAxes = window.Document.State.Axes;
            ((IToggleProvider)new ToggleMenuFlyoutItemAutomationPeer(axes).GetPattern(PatternInterface.Toggle)).Toggle();
            await Task.Delay(220);
            Check("empty graphics context toggles axes", window.Document.State.Axes != hadAxes);

            tabs.SelectedIndex = 0;
            await Task.Delay(120);
            var objects = Descendants(window.Content).OfType<ListView>().First(list => list.Items.Contains("A"));
            objects.SelectedItem = "A";
            view.Focus(FocusState.Programmatic);
            Check("Ctrl+Shift+G toggles the selected label", window.HandleGeometryShortcut(VirtualKey.G,
                VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift)
                && !window.Document.State.Objects.Single(item => item.Label == "A").ShowLabel);
            Check("Delete removes the selected object and its dependents", window.HandleGeometryShortcut(VirtualKey.Delete, VirtualKeyModifiers.None)
                && window.Document.State.Objects.All(item => item.Label is not ("A" or "s" or "D")));
            Check("Ctrl+Z restores the deleted dependency graph", window.HandleGeometryShortcut(VirtualKey.Z, VirtualKeyModifiers.Control)
                && new[] { "A", "s", "D" }.All(label => window.Document.State.Objects.Any(item => item.Label == label)));
            await window.CalculateAsync();
            objects.SelectedItem = "A";
            view.Focus(FocusState.Programmatic);
            Check("F2 edits the selected object in the input field", window.HandleGeometryShortcut(VirtualKey.F2, VirtualKeyModifiers.None)
                && window.FormulaInput.Text == "A=(-5,-2)");
            Check("Delete in the formula field preserves construction objects",
                !window.HandleGeometryShortcut(VirtualKey.Delete, VirtualKeyModifiers.None)
                && window.Document.State.Objects.Any(item => item.Label == "A"));

            window.Document.Load(new());
            window.Execute("A=(-5,-3);C=(4,2);c=Circle(C,1);l=Line((0,0),(8,0))");
            await window.CalculateAsync();
            tabs.SelectedIndex = 3;
            await SelectDrawingTool("交点");
            int beforeDisjoint = window.Document.State.Objects.Count;
            Pick(4, 3); Pick(4, 0);
            await window.CalculateAsync();
            var pendingIntersections = window.Document.State.Objects.Skip(beforeDisjoint).Select(item => item.Label).ToArray();
            bool disjoint = pendingIntersections.Length == 2 && pendingIntersections.All(label => !window.Evaluation.Values[label].Defined);
            window.Execute("C=(4,0)");
            await window.CalculateAsync();
            Check("disjoint circle and line retain intersection outputs that appear when moved", disjoint
                && pendingIntersections.Select(label => window.Evaluation.Values[label]).All(value => value.Defined && value.Kind == GeometryKind.Point));

            await SelectDrawingTool("定长线段");
            int beforeFixedSegment = window.Document.State.Objects.Count;
            Pick(-5, -3);
            await InvokeDialogButtonAsync("PrimaryButton");
            await window.CalculateAsync();
            var fixedObjects = window.Document.State.Objects.Skip(beforeFixedSegment).ToArray();
            bool createdFixedSegment = fixedObjects.Length == 2 && LastValue().Kind == GeometryKind.Segment
                && LastValue().Direction.Length == 3;
            if (createdFixedSegment)
            {
                window.Document.Update(fixedObjects[0].Label, item => item with { Definition = "PointOnObject(Circle(A,3),pi/2)" });
                await window.CalculateAsync();
            }
            Check("fixed-length segment creates a constrained endpoint that preserves segment length",
                createdFixedSegment && LastValue().Direction.Y > 2.99 && Math.Abs(LastValue().Direction.Length - 3) < 1e-8);
            window.Document.Load(new() { ThreeDimensional = true, WorkPlane = GeometryWorkPlane.XZ, WorkPlaneOffset = 2 });
            await window.CalculateAsync();
            await SelectDrawingTool("点");
            view.PickConstructionAt(view.Project(new(-5, 2, 3)));
            await window.CalculateAsync();
            Check("3D drawing creates a point on the offset XZ work plane",
                LastValue().Kind == GeometryKind.Point && (LastValue().Origin - new GeoVector(-5, 2, 3)).Length < 1e-5);

            window.Document.Load(new() { ThreeDimensional = true });
            window.Execute("A=(-3,0,0);B=(-1,0,0);t=Polygon((2,-2,0),(6,-2,0),(4,2,0))");
            await window.CalculateAsync();
            await SelectDrawingTool("球（两点）");
            view.PickConstructionAt(view.Project(new(-3, 0, 0)));
            view.PickConstructionAt(view.Project(new(-1, 0, 0)));
            await window.CalculateAsync();
            Check("3D sphere tool binds the selected center and radius point", LastValue().Kind == GeometryKind.Solid
                && LastValue().Radius == 2 && window.Document.State.Objects[^1].Definition == "Sphere(A,B)");
            await SelectDrawingTool("体积");
            view.PickConstructionAt(view.Project(new(-3.4, 0, .4)));
            await window.CalculateAsync();
            Check("3D interior picking supplies the sphere to volume tool", LastValue().TextAnchor is not null
                && Math.Abs(LastValue().Number - 32 * Math.PI / 3) < 1e-8);

            await SelectDrawingTool("按高度拉伸");
            view.PickConstructionAt(view.Project(new(4, -1, 0)));
            await InvokeDialogButtonAsync("PrimaryButton");
            await window.CalculateAsync();
            Check("3D prism extrusion accepts the filled polygon and defaults to height three",
                LastValue().Kind == GeometryKind.Solid && Math.Abs(LastValue().Number - 24) < 1e-8);
            await ScreenshotAsync(window, Path.Combine(directory, "workbench-spatial-tools.png"));
            window.Document.SetView(window.Document.State with { ThreeDimensional = false });
            Check("spatial tool selection clears when returning to 2D", !view.ConstructionToolActive);
            tabs.SelectedIndex = 0;

            window.Document.Load(new());
            window.Execute("A=(1,1);B=(4,2);M=Midpoint(A,B)");
            await window.CalculateAsync();
            tabs.SelectedIndex = 4;
            await Task.Delay(100);
            var spreadsheet = Descendants(window.Content).OfType<GeometrySpreadsheetView>().Single();
            var cellEntry = Descendants(spreadsheet).OfType<TextBox>()
                .Single(box => AutomationProperties.GetName(box) == "单元格定义");
            var applyCell = Descendants(spreadsheet).OfType<Button>().Single(button => Equals(button.Content, "应用"));
            cellEntry.Text = "=2+3";
            ((IInvokeProvider)new ButtonAutomationPeer(applyCell).GetPattern(PatternInterface.Invoke)).Invoke();
            await Task.Delay(100);
            window.Execute("total=Sum(A1:A2)");
            await window.CalculateAsync();
            Check("native spreadsheet commits a formula and feeds the construction dependency graph",
                window.Evaluation.Values.GetValueOrDefault("A1")?.Number == 5
                && window.Evaluation.Values.GetValueOrDefault("total")?.Number == 5,
                new { input = cellEntry.Text, cell = window.Evaluation.Values.GetValueOrDefault("A1")?.Display,
                    sum = window.Evaluation.Values.GetValueOrDefault("total")?.Display, window.StatusText });
            await ScreenshotAsync(window, Path.Combine(directory, "geometry-spreadsheet.png"));

            tabs.SelectedIndex = 5;
            var protocol = Descendants(window.Content).OfType<GeometryProtocolView>().Single();
            var timeline = Descendants(protocol).OfType<ListView>().Single();
            timeline.SelectedIndex = 0;
            Check("construction protocol filters later objects from the drawing and hit testing",
                view.ProtocolStep == 1 && view.PickObjectsAt(view.Project(new(4, 2))).All(pick => pick.Label != "B"));
            timeline.SelectedIndex = timeline.Items.Count - 1;

            tabs.SelectedIndex = 6;
            await Task.Delay(100);
            var probability = Descendants(window.Content).OfType<GeometryProbabilityView>().Single();
            var insertDistribution = Descendants(probability).OfType<Button>()
                .Single(button => Equals(button.Content, "将分布图插入构造"));
            ((IInvokeProvider)new ButtonAutomationPeer(insertDistribution).GetPattern(PatternInterface.Invoke)).Invoke();
            await window.CalculateAsync();
            Check("probability panel creates a plot through the workbench",
                window.Evaluation.Values.Values.Any(value => value.Display == "正态" && value.Paths.Count > 0));
            tabs.SelectedIndex = 6;
            var probabilityTabs = Descendants(probability).OfType<Controls.Controls.SegmentedSelector>().First();
            probabilityTabs.SelectedIndex = 1;
            await Task.Delay(100);
            var statistics = Descendants(probability).OfType<GeometryStatisticsView>().Single();
            var samples = Descendants(statistics).OfType<TextBox>()
                .Where(box => box.Header is "样本均值" or "标准差" or "样本量" or "原假设均值").ToArray();
            var sampleInputs = new Dictionary<string, string> { ["样本均值"] = "4", ["标准差"] = "1", ["样本量"] = "12", ["原假设均值"] = "4" };
            foreach (var sample in samples) sample.Text = sampleInputs[(string)sample.Header];
            await Task.Delay(250);
            Check("native statistics shows the test statistic and p-value",
                samples.Length == 4 && Descendants(statistics).OfType<TextBlock>()
                    .Any(block => AutomationProperties.GetName(block) == "统计结果" && block.Text.Contains("p = 1")));
            await ScreenshotAsync(window, Path.Combine(directory, "geometry-statistics.png"));
            tabs.SelectedIndex = 0;

            window.SetSecondaryGraphicsOpen(true);
            await window.CalculateAsync();
            await Task.Delay(150);
            var secondary = Descendants(window.Content).OfType<ConstructionView>().Single(graph => graph.IsSecondary);
            var secondaryFrame = (Border)((Grid)secondary.Parent).Parent;
            window.SetGraphicsLayout(GeometryGraphicsLayout.Stacked);
            bool stacked = Grid.GetRow(secondaryFrame) == 1 && Grid.GetColumn(secondaryFrame) == 0;
            var layoutRoundTrip = ConstructionExport.Decode(ConstructionExport.Encode(window.Document.State)).GraphicsLayout;
            window.SetGraphicsLayout(GeometryGraphicsLayout.SideBySide);
            Check("native graphics panes stack or arrange side by side and save the layout",
                stacked && Grid.GetRow(secondaryFrame) == 0 && Grid.GetColumn(secondaryFrame) == 1
                && layoutRoundTrip == GeometryGraphicsLayout.Stacked);
            var activateSecond = Descendants(window.Content).OfType<Button>().Single(button => AutomationProperties.GetName(button) == "激活图形 2");
            ((IInvokeProvider)new ButtonAutomationPeer(activateSecond).GetPattern(PatternInterface.Invoke)).Invoke();
            window.Execute("V=(2,3)");
            await window.CalculateAsync();
            var added = window.Document.State.Objects.Single(item => item.Label == "V");
            var firstBounds = (window.Document.State.XMin, window.Document.State.XMax);
            secondary.ZoomIn();
            Check("secondary graphics creates objects in the active view and keeps independent zoom",
                added.HideInPrimaryGraphics && added.ShowInSecondaryGraphics
                && firstBounds == (window.Document.State.XMin, window.Document.State.XMax)
                && window.Document.State.SecondaryGraphics.XMax < 10);
            Check("secondary graphics visibility applies to drawing and hit testing",
                secondary.PickObjectsAt(secondary.Project(new(2, 3))).Any(pick => pick.Label == "V")
                && view.PickObjectsAt(view.Project(new(2, 3))).All(pick => pick.Label != "V"));
            var secondViewport = window.Document.State.SecondaryGraphics;
            window.Document.SetView(window.Document.State with
                { SecondaryGraphics = secondViewport with { PointCapture = GeometryPointCapture.FixedToGrid, Axes = false, Grid = false } });
            var snapped = secondary.CapturePoint(new(.13, .27));
            Check("fixed grid capture stays active with axes and grid hidden", (snapped - new GeoVector(.2, .2)).Length < 1e-8,
                new { snapped, secondViewport });
            await ScreenshotAsync(window, Path.Combine(directory, "geometry-two-graphics.png"));
            window.SetSecondaryGraphicsOpen(false);

            window.SetSpatialGraphicsOpen(true);
            await window.CalculateAsync();
            var spatial = Descendants(window.Content).OfType<ConstructionView>().Single(graph => graph.IsSpatial);
            await Task.Delay(120);
            var primaryBounds = (window.Document.State.XMin, window.Document.State.XMax);
            double spatialRight = window.Document.State.SpatialGraphics.Bounds.XMax;
            spatial.ZoomIn();
            Check("independent 3D viewport stays in the workbench and zooms without changing planar bounds",
                spatial.Visibility == Visibility.Visible && window.Document.State.SpatialGraphics is { Bounds.Open: true } spatialState
                && spatialState.Bounds.XMax < spatialRight && !window.Document.State.ThreeDimensional
                && primaryBounds == (window.Document.State.XMin, window.Document.State.XMax),
                new { spatial.ActualWidth, spatial.ActualHeight, spatialRight, after = window.Document.State.SpatialGraphics, primaryBounds });
            await ScreenshotAsync(window, Path.Combine(directory, "geometry-spatial-view.png"));
            window.SetSpatialGraphicsOpen(false);
            window.SelectPerspective(3, spatial: false);
            bool toolPerspective = tabs.SelectedIndex == 3 && !window.Document.State.Axes && !window.Document.State.Grid;
            window.SelectPerspective(2, spatial: false);
            Check("native perspectives open the geometry tools or CAS with the expected viewport", toolPerspective
                && tabs.SelectedIndex == 2 && !window.Document.State.ThreeDimensional);
            var divider = Descendants(window.Content).OfType<ContentControl>()
                .Single(control => AutomationProperties.GetName(control) == "调整侧栏宽度");
            window.SetSidebarLayout(right: true, width: 370);
            var layoutState = ConstructionExport.Decode(ConstructionExport.Encode(window.Document.State));
            Check("WinUI sidebar can dock to the right and remembers its chosen width",
                Grid.GetColumn(divider) == 1 && layoutState.SidebarOnRight && layoutState.SidebarWidth == 370);
            window.SetSidebarLayout(right: false, width: 0);

            window.Execute("f(x)=x^2");
            await window.CalculateAsync();
            tabs.SelectedIndex = 7;
            await Task.Delay(350);
            var functionTable = Descendants(window.Content).OfType<GeometryFunctionTable>().Single();
            var functionRows = Descendants(functionTable).OfType<ListView>().Single();
            Check("function table computes current function values in a native virtualized list",
                functionRows.Items.Count == 11 && functionRows.Items[0].ToString() == "-5\t25");
            await ScreenshotAsync(window, Path.Combine(directory, "geometry-function-table.png"));
            var inspectionModes = Descendants(functionTable).OfType<SegmentedSelector>().Single();
            inspectionModes.SelectedIndex = 1;
            functionTable.SetProbe(2);
            await Task.Delay(350);
            Check("function probe displays nine samples centered at the selected x without adding objects",
                functionRows.Items.Count == 9 && functionRows.SelectedIndex == 4 && functionRows.Items[4].ToString() == "2    4"
                && window.Document.State.Objects.Count(item => item.Definition.StartsWith("Function(", StringComparison.Ordinal)) == 1);
            inspectionModes.SelectedIndex = 2;
            await Task.Delay(350);
            Check("function inspector reports seven interval measurements in WinUI",
                functionRows.Items.Count == 7 && functionRows.Items[0].ToString().Contains("x=0, y=0", StringComparison.Ordinal),
                functionRows.Items.Select(item => item.ToString()).ToArray());
            tabs.SelectedIndex = 0;

            var imageFile = Path.Combine(directory, "geometry-sample.png");
            var sampleColor = Microsoft.UI.Colors.MediumVioletRed;
            using (var sample = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), 16, 16, 96))
            {
                using (var drawing = sample.CreateDrawingSession()) drawing.Clear(sampleColor);
                await sample.SaveAsync(imageFile, CanvasBitmapFileFormat.Png);
            }
            var embedded = ConstructionImage.Read(await File.ReadAllBytesAsync(imageFile));
            var exchange = new ConstructionDocument();
            exchange.Execute("M=Midpoint(A,B);A=(0,0);B=(4,2);C=(0,2);s=Segment(A,B);p=Polygon(A,B,C);"
                + "c=Circle(A,B);a=2;f(x)=a*x^2;g=LineEquation(x+y=2);v=Vector(A,B);h=ConvexHull({A,B,C})");
            exchange.Update("M", item => item with { PointStyle = GeometryPointStyle.Diamond, PointSize = 8,
                LabelMode = GeometryLabelMode.Caption, Caption = "中点 %n %v" });
            exchange.Update("s", item => item with { LineStyle = GeometryLineStyle.DashDot });
            exchange.Execute("photo=ImageCorners(A,B,C,1,4)", item => item with { Image = embedded, ShowLabel = false, Opacity = 1 });
            exchange.SetCasRows([new("Factor(x^2-1)")]);
            var ggbPath = Path.Combine(directory, "geometry-exchange.ggb");
            var exchangeWarnings = await window.SaveGeoGebraAsync(ggbPath, exchange.State);
            var importedExchange = GeoGebraImport.Load(ggbPath);
            Check("GeoGebra archive saves through the workbench and restores editable Ink Canvas definitions",
                exchangeWarnings.Count == 0 && importedExchange.RestoredNative
                && importedExchange.Snapshot.Objects.Select(item => item.Definition)
                    .SequenceEqual(exchange.State.Objects.Select(item => item.Definition)), exchangeWarnings);
            using (var exchangeArchive = System.IO.Compression.ZipFile.Open(ggbPath, System.IO.Compression.ZipArchiveMode.Update))
            {
                var entry = exchangeArchive.GetEntry("geogebra.xml");
                using var xml = entry.Open();
                xml.Seek(0, SeekOrigin.End);
                xml.WriteByte((byte)'\n');
            }
            var editedExchange = GeoGebraImport.Load(ggbPath);
            var reloaded = new ConstructionDocument();
            reloaded.Load(editedExchange.Snapshot);
            reloaded.Execute("B=(6,4)");
            var editedValues = new ConstructionKernel().Evaluate(reloaded.State).Values;
            Check("GeoGebra XML remains editable when it differs from the Ink Canvas snapshot",
                !editedExchange.RestoredNative && editedExchange.Warnings.Count == 0
                && editedValues["M"].Origin == new GeoVector(3, 2) && editedValues["photo"].ImageCorners?.BottomRight == new GeoVector(6, 4)
                && editedExchange.Snapshot.CasRows.SingleOrDefault()?.Input == "Factor(x^2-1)", editedExchange.Warnings);
            var restoredPoint = reloaded.State.Objects.Single(item => item.Label == "M");
            var styledEvaluation = new ConstructionKernel().Evaluate(reloaded.State);
            var styledSvg = ConstructionExport.Svg(reloaded.State, styledEvaluation);
            var styledPdf = Path.Combine(directory, "geometry-styles.pdf");
            GeometryWorkbenchWindow.ExportPdf(styledPdf, reloaded.State, styledEvaluation);
            Check("GeoGebra styles survive XML import and export to SVG and PDF",
                restoredPoint.PointSize == 8 && restoredPoint.PointStyle == GeometryPointStyle.Diamond
                && styledSvg.Contains("stroke-dasharray=", StringComparison.Ordinal)
                && styledSvg.Contains("中点 M (3, 2)", StringComparison.Ordinal) && new FileInfo(styledPdf).Length > 300);
            window.Document.Update("V", item => item with { PointStyle = GeometryPointStyle.TriangleDown, PointSize = 8 });
            window.Document.Execute("photo=ImageCorners((-2,-2),(2,-2),(-2,2),1,4)", item =>
                item with { Image = embedded, Opacity = 1, ShowLabel = false });
            await window.CalculateAsync();
            await Task.Delay(150);
            Check("native image can be selected inside its evaluated corners",
                view.PickObjectsAt(view.Project(new(1, 1.5))).Any(pick => pick.Label == "photo" && pick.Inside));
            var pictureState = window.Document.State;
            using (var pictureSvg = CanvasSvgDocument.LoadFromXml(CanvasDevice.GetSharedDevice(), ConstructionExport.Svg(pictureState, window.Evaluation)))
            using (var raster = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), 1000, 750, 96))
            {
                using (var drawing = raster.CreateDrawingSession())
                {
                    drawing.Clear(Microsoft.UI.Colors.White);
                    drawing.DrawSvg(pictureSvg, new Windows.Foundation.Size(1000, 750));
                }
                var center = raster.GetPixelColors(500, 375, 1, 1)[0];
                Check("Win2D renders embedded image in the exported SVG", center == sampleColor, center);
            }
            string imagePdf = Path.Combine(directory, "geometry-image.pdf");
            GeometryWorkbenchWindow.ExportPdf(imagePdf, pictureState, window.Evaluation);
            Check("PDF embeds the source image as an image resource",
                System.Text.Encoding.Latin1.GetString(await File.ReadAllBytesAsync(imagePdf)).Contains("/Subtype/Image", StringComparison.Ordinal));
            window.Document.DeleteWithDependents("photo");
            await window.CalculateAsync();

            window.FormulaInput.Text = "";
            window.FormulaInput.FocusInput();
            nativeFormula.TextDocument.Selection.TypeText("Midp");
            await Task.Delay(240);
            var completion = VisualTreeHelper.GetOpenPopupsForXamlRoot(window.FormulaInput.XamlRoot).SelectMany(popup => Descendants(popup.Child))
                .OfType<Button>().FirstOrDefault(button => AutomationProperties.GetName(button) == "Midpoint 指令");
            if (completion is not null)
            {
                ((IInvokeProvider)new ButtonAutomationPeer(completion).GetPattern(PatternInterface.Invoke)).Invoke();
                await Task.Delay(100);
            }
            Check("command completion accepts a touch-sized candidate and selects its first placeholder",
                completion?.MinHeight >= 44 && window.FormulaInput.Text == "Midpoint(□,□)"
                && nativeFormula.TextDocument.Selection.Text == "□",
                new { candidate = completion is not null, window.FormulaInput.Text });
            window.FormulaInput.Text = "";

            window.Document.Load(new() { Objects = Enumerable.Range(1, 1000).Select(index => new ConstructionObject
                { Label = "P" + index, Definition = $"({index % 20},{index % 10})" }).ToList() });
            await window.CalculateAsync();
            await Task.Delay(150);
            var algebraList = Descendants(window.Content).OfType<ListView>().First(list => list.Items.Count == 1000);
            var visibleRows = Descendants(algebraList).OfType<ListViewItem>().Count(row => row.Tag is string);
            Check("large imported constructions only realize visible algebra rows", visibleRows is > 0 and < 100, visibleRows);
            window.Close(); window = null;
            Check("closing workbench releases canvas preview", target.Controller.ExtensionPreview.Count == 0);
            window = new(host); window.Activate(); await window.CalculateAsync();
            Check("selected construction reopens with dependencies", window.Document.State.Objects.Any(item => item.Label == "M"));
        }
        catch (Exception ex) { Check("workbench runtime exception", false, ex.ToString()); }
        finally
        {
            window?.Close();
            await File.WriteAllTextAsync(Path.Combine(directory, "workbench.json"), JsonSerializer.Serialize(checks, new JsonSerializerOptions { WriteIndented = true }));
        }
        void Check(string check, bool pass, object detail = null)
        {
            if (!pass) Environment.ExitCode = 1;
            checks.Add(new { check, pass, detail });
        }
    }

    private static async Task CheckHandwritingAsync(GeometryWorkbenchWindow window, Expander dock, Action<string, bool, object> check)
    {
        var selector = (Controls.Controls.SegmentedSelector)dock.Header;
        selector.SelectedIndex = 1;
        var pad = window.Handwriting;
        var numerator = Stroke(110, 15, 110, 39);
        var bar = Stroke(96, 47, 125, 48);
        var denominator = Stroke(110, 55, 110, 80);
        pad.Controller.Document.AddRange(new[] { numerator, bar, denominator });
        await WaitForPreview();
        check("workbench automatically recognizes a handwritten fraction", pad.LastRecognition?.Expression == "(1)/(1)"
            && pad.LastRecognition.MathML?.Contains("<mfrac>") == true, pad.LastRecognition?.Expression);
        var insert = Descendants(pad).OfType<Button>().Single(button => Equals(button.Content, "插入公式"));
        if (insert.IsEnabled) Invoke(insert);
        check("workbench inserts the recognized fraction and its MathML", window.FormulaInput.Text == "(1)/(1)"
            && window.FormulaMathML?.Contains("mfrac", StringComparison.Ordinal) == true,
            new { window.FormulaInput.Text, window.FormulaMathML });

        Invoke(Descendants(pad).OfType<Button>().Single(button => AutomationProperties.GetName(button) == "手写画板 套索更正"));
        var lasso = new InkCanvas.Platform.Windows.OverlayPointer(772, 100, 52, .5f, 0, 0,
            InkCanvas.Platform.Windows.OverlayPointerKind.Mouse, 100);
        pad.Controller.OnPointerDown(lasso);
        pad.Controller.OnPointerMove(lasso with { X = 121, TimeMs = 110 });
        pad.Controller.OnPointerMove(lasso with { X = 121, Y = 86, TimeMs = 120 });
        pad.Controller.OnPointerMove(lasso with { Y = 86, TimeMs = 130 });
        pad.Controller.OnPointerUp(lasso with { TimeMs = 140 });
        await Task.Delay(100);
        var choice = VisualTreeHelper.GetOpenPopupsForXamlRoot(pad.XamlRoot).SelectMany(popup => Descendants(popup.Child))
            .OfType<MenuFlyoutItem>().FirstOrDefault(item => item.Text == "l");
        if (choice is not null) ((IInvokeProvider)new MenuFlyoutItemAutomationPeer(choice).GetPattern(PatternInterface.Invoke)).Invoke();
        for (int attempt = 0; attempt < 25 && pad.LastRecognition?.Expression != "(1)/(l)"; attempt++) await Task.Delay(50);
        check("correcting handwritten denominator preserves the fraction", pad.LastRecognition?.Expression == "(1)/(l)", pad.LastRecognition?.Expression);
        pad.Controller.Document.Remove(numerator);
        check("editing ink disables insertion of a stale result", !insert.IsEnabled, null);
        await WaitForPreview();
        check("deleting an earlier stroke keeps the correction on the original stroke", pad.LastRecognition?.Symbols
            .Any(symbol => symbol.Symbol == "l" && symbol.Bounds.Top >= 55) == true, pad.LastRecognition?.Expression);
        pad.ClearAll();
        selector.SelectedIndex = 0;

        async Task WaitForPreview()
        {
            for (int attempt = 0; attempt < 35 && pad.LastRecognition is null; attempt++) await Task.Delay(50);
        }

        static InkStroke Stroke(float x0, float y0, float x1, float y1)
        {
            var stroke = new InkStroke(new StrokeAttributes { BaseWidth = 3, TaperKind = TaperKind.None });
            stroke.AddPoint(x0, y0);
            stroke.AddPoint(x1, y1);
            stroke.Complete();
            return stroke;
        }

        static void Invoke(Button button) => ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        if (root is null) yield break;
        yield return root;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Descendants(VisualTreeHelper.GetChild(root, i))) yield return child;
    }

    private static async Task ScreenshotAsync(Window window, string path)
    {
        await Task.Delay(120);
        var bitmap = new RenderTargetBitmap(); await bitmap.RenderAsync(window.Content as FrameworkElement);
        var pixels = await bitmap.GetPixelsAsync(); byte[] bytes = new byte[pixels.Length]; DataReader.FromBuffer(pixels).ReadBytes(bytes);
        using var memory = new InMemoryRandomAccessStream(); var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, memory);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)bitmap.PixelWidth, (uint)bitmap.PixelHeight, 96, 96, bytes);
        await encoder.FlushAsync(); memory.Seek(0);
        using var output = File.Create(path); await memory.AsStreamForRead().CopyToAsync(output);
    }
}
