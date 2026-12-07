using System.Numerics;
using System.Globalization;
using System.Text.Json;
using InkCanvas.AnalyticGeometry;
using InkCanvas.AnalyticGeometry.Algebra;
using InkCanvas.AnalyticGeometry.Construction;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Localization;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Svg;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using Windows.Storage.Pickers;

namespace InkCanvas.Modules.AnalyticGeometry;

public sealed partial class GeometryWorkbenchWindow
{
    private bool _fileBusy;
    private void CaptureTarget()
    {
        _target?.Controller.ClearExtensionPreview(_previewOwner);
        _target = _host.CaptureTarget();
        var selection = _target.Controller.Selection;
        var source = selection.FirstOrDefault()?.ShapeSource;
        _editing = source is not null && selection.All(stroke => stroke.ShapeSource?.GroupId == source.GroupId)
            && source.Provider is ConstructionShapes.Provider or PlotShapes.Provider
            ? _target.Controller.Document.Strokes.Where(stroke => stroke.ShapeSource?.GroupId == source.GroupId).ToArray() : Array.Empty<InkStroke>();
        if (_editing.Count > 0)
        {
            _protocolStep = int.MaxValue;
            if (source.Provider == ConstructionShapes.Provider) Document.Load(ConstructionExport.Decode(source.Definition));
            else
            {
                var old = JsonSerializer.Deserialize<PlotDefinition>(source.Definition, PlotShapes.JsonOptions) ?? new();
                old.Validate();
                Document.Load(new() { XMin = old.XMin, XMax = old.XMax, YMin = old.YMin, YMax = old.YMax, Axes = old.IncludeAxes });
                Document.Execute($"a={ComputerAlgebra.Number(old.A)};b={ComputerAlgebra.Number(old.B)};c={ComputerAlgebra.Number(old.C)}");
                Document.Execute(old.Kind switch
                {
                    PlotKind.Parametric => $"g=Curve({old.Formula},{old.SecondFormula},t,{ComputerAlgebra.Number(old.TMin)},{ComputerAlgebra.Number(old.TMax)})",
                    PlotKind.Polar => $"g=PolarCurve({old.Formula},{ComputerAlgebra.Number(old.TMin)},{ComputerAlgebra.Number(old.TMax)})",
                    _ => "g=" + old.Formula,
                });
                var attributes = _editing.First(stroke => stroke.ShapeSource?.GroupId == source.GroupId).Attributes;
                Document.Update("g", item => item with { Color = attributes.Color.PackedArgb, LineWidth = Math.Clamp(attributes.BaseWidth,.1,30) });
            }
        }
        _insert.Content = _editing.Count > 0 ? Loc.T("modules.geometry.files.updateSelectedConstruction") : Loc.T("modules.geometry.files.insertCanvas");
        QueueCalculation();
    }

    private bool CanInsert() => !_closed && _target?.CanEdit == true && _host.IsCurrent(_target)
        && !_viewCalculationPending && Evaluation is not null && _renderedRevision == Document.EvaluationRevision;

    private Matrix3x2 Placement()
    {
        if (_editing.Count > 0)
        {
            var frame = _editing[0].ObjectFrame;
            return Matrix3x2.CreateScale(frame.Bounds.Width / 1000, frame.Bounds.Height / 750) * frame.Transform;
        }
        if (!Matrix3x2.Invert(_target.Controller.ViewTransform, out var inverse)) throw new InvalidOperationException(Loc.T("modules.geometry.files.invalidCanvasScale"));
        var center = _target.Controller.ViewCenter;
        float scale = Math.Clamp(Math.Min(center.X * 1.5f / 1000, center.Y * 1.4f / 750), .1f, 1);
        return Matrix3x2.CreateScale(scale) * Matrix3x2.CreateTranslation(center.X - 500 * scale, center.Y - 375 * scale) * inverse;
    }

    private void PreviewCanvas()
    {
        if (_live.IsChecked != true || !CanInsert()) return;
        Guard(() =>
        {
            _host.EnsureVisible(_target);
            _target.Controller.SetExtensionPreview(_previewOwner,
                ConstructionShapes.Create(GraphicsForExport(), Evaluation, Placement(), _display.Typography, _textOutlines, preview: true));
        });
    }

    public bool InsertShape()
    {
        if (!CanInsert()) return false;
        try
        {
            var strokes = ConstructionShapes.Create(GraphicsForExport(), Evaluation, Placement(), _display.Typography, _textOutlines,
                _editing.FirstOrDefault()?.ShapeSource?.GroupId, document: Document.State);
            if (strokes.Count == 0) { SetStatus(Loc.T("modules.geometry.files.noInsertableContent")); return false; }
            if (!_host.CommitShape(_target, strokes, _editing)) { SetStatus(Loc.T("modules.geometry.files.targetChanged")); return false; }
            _editing = strokes; _insert.Content = Loc.T("modules.geometry.files.updateSelectedConstruction");
            _target.Controller.ClearExtensionPreview(_previewOwner);
            SetStatus(Loc.T("modules.geometry.files.insertedEditableOutline"));
            return true;
        }
        catch (Exception ex) { SetStatus(ex.GetBaseException().Message); return false; }
    }

    private void TargetChanged()
    {
        if (_closed || _host.IsCurrent(_target)) return;
        _target?.Controller.ClearExtensionPreview(_previewOwner);
        _insert.IsEnabled = false;
        SetStatus(Loc.T("modules.geometry.files.canvasSwitched"));
    }

    private async void RunFileAction(Func<Task> action)
    {
        if (_fileBusy) return;
        _fileBusy = true;
        try { await action(); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { SetStatus(ex.GetBaseException().Message); }
        finally { _fileBusy = false; }
    }

    private void InitializePicker(object picker) => WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));

    private async Task InsertConstructionImageAsync()
    {
        if (ActiveGraphics.ThreeDimensional) throw new InvalidOperationException(Loc.T("modules.geometry.files.switchTo2D"));
        var picker = new FileOpenPicker();
        foreach (string extension in new[] { ".png", ".jpg", ".jpeg" }) picker.FileTypeFilter.Add(extension);
        InitializePicker(picker);
        var file = await picker.PickSingleFileAsync();
        if (file is null || _closed || ActiveGraphics.ThreeDimensional) return;
        await using var input = File.OpenRead(file.Path);
        if (input.Length > ConstructionImage.MaximumBytes) throw new FormatException(Loc.T("modules.geometry.files.imageTooLarge"));
        var bytes = new byte[(int)input.Length];
        await input.ReadExactlyAsync(bytes, _lifetime.Token);
        var image = ConstructionImage.Read(bytes);
        var state = ActiveGraphics;
        double width = Math.Min((state.XMax - state.XMin) * .45, (state.YMax - state.YMin) * .6 * image.Width / image.Height);
        double height = width * image.Height / image.Width;
        double left = (state.XMin + state.XMax - width) / 2, bottom = (state.YMin + state.YMax - height) / 2;
        var names = state.Objects.ToList();
        string NewPoint()
        {
            string label = ConstructionDocument.NextPointLabel(names);
            names.Add(new ConstructionObject { Label = label });
            return label;
        }
        string a = NewPoint(), b = NewPoint(), c = NewPoint();
        string label = ConstructionDocument.NextLabel(names, "img");
        string definition = $"ImageCorners({a},{b},{c},{ComputerAlgebra.Number((double)image.Width / image.Height)},{ComputerAlgebra.Number(width)})";
        ExecuteInGraphics($"{label}={definition};{a}={Coordinates(new(left, bottom))};{b}={Coordinates(new(left + width, bottom))};{c}={Coordinates(new(left, bottom + height))}",
            item => item.Label == label ? item with { Image = image, ShowLabel = false, Opacity = 1, HideInSpatialGraphics = true } : item);
        SelectAlgebraItem(label);
        SetStatus(Loc.T("modules.geometry.files.imageInserted"));
    }

    private async Task OpenAsync()
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(".icgeo");
        picker.FileTypeFilter.Add(".ggb");
        InitializePicker(picker);
        var file = await picker.PickSingleFileAsync();
        if (file is null || _closed) return;
        await OpenConstructionAsync(file.Path);
    }

    internal async Task OpenConstructionAsync(string path)
    {
        ConstructionSnapshot state;
        IReadOnlyList<string> warnings = Array.Empty<string>();
        bool geoGebra = string.Equals(Path.GetExtension(path), ".ggb", StringComparison.OrdinalIgnoreCase);
        if (geoGebra)
        {
            var imported = await Task.Run(() =>
            {
                var result = GeoGebraImport.Load(path, _lifetime.Token);
                if (result.RestoredNative || result.Snapshot.AppletScript.Length == 0) return result;
                var transaction = new ConstructionDocument();
                transaction.Load(result.Snapshot);
                try
                {
                    transaction.InitializeApplet();
                    return result with { Snapshot = transaction.State };
                }
                catch (Exception ex) when (!_lifetime.IsCancellationRequested)
                {
                    return result with { Warnings = result.Warnings.Append(Loc.T("modules.geometry.files.appletInitFailed") + ex.GetBaseException().Message).ToArray() };
                }
            }, _lifetime.Token);
            state = imported.Snapshot;
            warnings = imported.Warnings;
        }
        else state = await ConstructionDocument.OpenAsync(path, _lifetime.Token);
        if (_closed) return;
        StopAnimation(); _protocolStep = int.MaxValue; _editing = Array.Empty<InkStroke>(); _insert.Content = Loc.T("modules.geometry.files.insertCanvas");
        _scriptQueue.Clear();
        _observedConstruction = state;
        _settledEvaluation = null;
        _committingEventScript = true;
        try { ClearToolSelection(); Document.Load(state); }
        finally { _committingEventScript = false; }
        await CalculateAsync();
        if (_closed) return;
        if (geoGebra && Evaluation is { } evaluation && _renderedRevision == Document.EvaluationRevision)
        {
            var undefined = state.Objects.Where(item => evaluation.Values.TryGetValue(item.Label, out var value) && !value.Defined)
                .Select(item => item.Label).ToArray();
            if (undefined.Length > 0)
                warnings = warnings.Prepend(Loc.T("modules.geometry.files.definitionsToFix", undefined.Length) + string.Join("、", undefined.Take(5))).ToArray();
        }
        SetStatus(!geoGebra ? Loc.T("modules.geometry.files.constructionOpened") : warnings.Count == 0
            ? Loc.T("modules.geometry.files.geogebraOpened")
            : Loc.T("modules.geometry.files.geogebraOpenedWithWarnings", state.Objects.Count, warnings.Count) + string.Join("；", warnings.Take(8)));
    }

    private async Task SaveAsync()
    {
        var state = Document.State;
        var picker = new FileSavePicker { SuggestedFileName = Loc.T("modules.geometry.files.constructionTitle") };
        picker.FileTypeChoices.Add(Loc.T("modules.geometry.files.constructionTitleInkCanvas"), new[] { ".icgeo" });
        picker.FileTypeChoices.Add(Loc.T("modules.geometry.files.constructionTitleGeoGebra"), new[] { ".ggb" });
        InitializePicker(picker);
        var file = await picker.PickSaveFileAsync();
        if (file is null || _closed) return;
        if (string.Equals(Path.GetExtension(file.Path), ".ggb", StringComparison.OrdinalIgnoreCase))
        {
            var warnings = await SaveGeoGebraAsync(file.Path, state);
            if (!_closed) SetStatus(warnings.Count == 0 ? Loc.T("modules.geometry.files.geogebraSaved")
                : Loc.T("modules.geometry.files.geogebraSavedWithWarnings", warnings.Count) + string.Join("；", warnings.Take(5)));
            return;
        }
        await ConstructionDocument.SaveAsync(file.Path, state, _lifetime.Token);
        var typography = _display.Typography;
        if (_host.DocumentAi?.Available == true)
            _host.DocumentAi.Saved(new InkCanvas.Host.Contracts.AiDocumentRequest(file.Path, "inkcanvas.analytic-geometry")
            { ExportImages = (directory, token) => ExportAiGeometryAsync(state, typography, directory, token) });
        SetStatus(Loc.T("modules.geometry.files.constructionSaved"));
    }

    internal Task<IReadOnlyList<string>> SaveGeoGebraAsync(string path, ConstructionSnapshot state)
        => Task.Run(() =>
        {
            using var request = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
            request.CancelAfter(TimeSpan.FromSeconds(8));
            var evaluation = new ConstructionKernel().Evaluate(SamplingGraphics(state), request.Token);
            return GeoGebraExport.Save(path, state, evaluation, request.Token);
        }, _lifetime.Token);

    private async Task ExportProtocolAsync()
    {
        await CalculateAsync();
        if (_closed || Evaluation is null || _renderedRevision != Document.EvaluationRevision) return;
        var snapshot = Document.State;
        var evaluation = Evaluation;
        var picker = new FileSavePicker { SuggestedFileName = Loc.T("modules.geometry.files.constructionSteps") };
        picker.FileTypeChoices.Add(Loc.T("modules.geometry.files.htmlPage"), new[] { ".html" });
        InitializePicker(picker);
        var file = await picker.PickSaveFileAsync();
        if (file is null || _closed) return;
        await Task.Run(async () =>
        {
            static string Escape(string value) => System.Net.WebUtility.HtmlEncode(value);
            var html = new System.Text.StringBuilder("""
                <!doctype html><html lang="zh-CN"><meta charset="utf-8"><title>构造步骤</title>
                <style>body{font:1rem system-ui;margin:2rem}table{border-collapse:collapse;width:100%}td,th{border:1px solid #999;padding:.5rem;text-align:left;overflow-wrap:anywhere}</style>
                <h1>构造步骤</h1><table><thead><tr><th>步骤</th><th>对象</th><th>定义</th><th>值</th><th>断点</th></tr></thead><tbody>
                """);
            foreach (var (item, index) in snapshot.Objects.Select((item, index) => (item, index)))
            {
                _lifetime.Token.ThrowIfCancellationRequested();
                evaluation.Values.TryGetValue(item.Label, out var value);
                html.Append($"<tr><td>{index + 1}</td><td>{Escape(item.Label)}</td><td>{Escape(item.Definition)}</td>"
                    + $"<td>{Escape(value?.Error ?? value?.Display ?? "")}</td><td>{(item.ProtocolBreakpoint ? "●" : "")}</td></tr>");
            }
            html.Append("</tbody></table></html>");
            await File.WriteAllTextAsync(file.Path, html.ToString(), _lifetime.Token);
        }, _lifetime.Token);
        DispatchExportStarted("HTML");
        SetStatus(Loc.T("modules.geometry.files.stepsExported"));
    }

    internal Task<IReadOnlyList<string>> SaveGeoGebraAsync(string path, ConstructionSnapshot state)
        => Task.Run(() =>
        {
            using var request = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
            request.CancelAfter(TimeSpan.FromSeconds(8));
            var evaluation = new ConstructionKernel().Evaluate(SamplingGraphics(state), request.Token);
            return GeoGebraExport.Save(path, state, evaluation, request.Token);
        }, _lifetime.Token);

    private async Task ExportProtocolAsync()
    {
        await CalculateAsync();
        if (_closed || Evaluation is null || _renderedRevision != Document.EvaluationRevision) return;
        var snapshot = Document.State;
        var evaluation = Evaluation;
        var picker = new FileSavePicker { SuggestedFileName = "构造步骤" };
        picker.FileTypeChoices.Add("HTML 网页", new[] { ".html" });
        InitializePicker(picker);
        var file = await picker.PickSaveFileAsync();
        if (file is null || _closed) return;
        await Task.Run(async () =>
        {
            static string Escape(string value) => System.Net.WebUtility.HtmlEncode(value);
            var html = new System.Text.StringBuilder("""
                <!doctype html><html lang="zh-CN"><meta charset="utf-8"><title>构造步骤</title>
                <style>body{font:1rem system-ui;margin:2rem}table{border-collapse:collapse;width:100%}td,th{border:1px solid #999;padding:.5rem;text-align:left;overflow-wrap:anywhere}</style>
                <h1>构造步骤</h1><table><thead><tr><th>步骤</th><th>对象</th><th>定义</th><th>值</th><th>断点</th></tr></thead><tbody>
                """);
            foreach (var (item, index) in snapshot.Objects.Select((item, index) => (item, index)))
            {
                _lifetime.Token.ThrowIfCancellationRequested();
                evaluation.Values.TryGetValue(item.Label, out var value);
                html.Append($"<tr><td>{index + 1}</td><td>{Escape(item.Label)}</td><td>{Escape(item.Definition)}</td>"
                    + $"<td>{Escape(value?.Error ?? value?.Display ?? "")}</td><td>{(item.ProtocolBreakpoint ? "●" : "")}</td></tr>");
            }
            html.Append("</tbody></table></html>");
            await File.WriteAllTextAsync(file.Path, html.ToString(), _lifetime.Token);
        }, _lifetime.Token);
        DispatchExportStarted("HTML");
        SetStatus("已导出构造步骤。");
    }

    private static async IAsyncEnumerable<InkCanvas.Host.Contracts.AiDocumentImage> ExportAiGeometryAsync(ConstructionSnapshot state, ConstructionTypography typography, string directory,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token)
    {
        var evaluation = await Task.Run(() => new ConstructionKernel().Evaluate(state), token);
        using var svg = CanvasSvgDocument.LoadFromXml(CanvasDevice.GetSharedDevice(), ConstructionExport.Svg(state, evaluation, typography));
        using var target = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), 1600, 1200, 96);
        using (var drawing = target.CreateDrawingSession())
        { drawing.Clear(Microsoft.UI.Colors.White); drawing.Transform = Matrix3x2.CreateScale(1.6f); drawing.DrawSvg(svg, new Windows.Foundation.Size(1000, 750)); }
        string output = Path.Combine(directory, "geometry.png");
        await target.SaveAsync(output, CanvasBitmapFileFormat.Png).AsTask(token);
        yield return new(output, 1, "geometry", 1600, 1200);
    }

    private async Task ExportAsync(string format)
    {
        StopAnimation();
        await CalculateAsync();
        if (_closed || Evaluation is null || _renderedRevision != Document.EvaluationRevision) return;
        var state = GraphicsForExport();
        var evaluation = Evaluation;
        string extension = format is "TikZ" or "PSTricks" ? ".tex" : "." + format.ToLowerInvariant();
        var picker = new FileSavePicker { SuggestedFileName = Loc.T("modules.geometry.files.constructionTitle") };
        picker.FileTypeChoices.Add(format, new[] { extension }); InitializePicker(picker);
        DispatchEvent("", "OnOpenDialog", "export");
        var file = await picker.PickSaveFileAsync();
        if (file is null || _closed) return;
        DispatchExportStarted(format);
        var typography = _display.Typography;
        switch (format)
        {
            case "SVG": await File.WriteAllTextAsync(file.Path, ConstructionExport.Svg(state, evaluation, typography), _lifetime.Token); break;
            case "STL": await File.WriteAllTextAsync(file.Path, ConstructionExport.Stl(state, evaluation), _lifetime.Token); break;
            case "TikZ": await File.WriteAllTextAsync(file.Path, ConstructionExport.Tikz(state, evaluation), _lifetime.Token); break;
            case "PSTricks": await File.WriteAllTextAsync(file.Path, ConstructionExport.Pstricks(state, evaluation), _lifetime.Token); break;
            case "PNG":
                using (var svg = CanvasSvgDocument.LoadFromXml(CanvasDevice.GetSharedDevice(), ConstructionExport.Svg(state, evaluation, typography)))
                using (var target = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), 1600, 1200, 96))
                {
                    using (var ds = target.CreateDrawingSession())
                    { ds.Clear(Microsoft.UI.Colors.White); ds.Transform = Matrix3x2.CreateScale(1.6f); ds.DrawSvg(svg, new Windows.Foundation.Size(1000, 750)); }
                    await target.SaveAsync(file.Path, CanvasBitmapFileFormat.Png);
                }
                break;
            case "PDF": await Task.Run(() => ExportPdf(file.Path, state, evaluation, typography), _lifetime.Token); break;
        }
        SetStatus(Loc.T("modules.geometry.files.exportedPrefix") + format);
    }

    private async Task ExportGifAsync()
    {
        StopAnimation();
        await CalculateAsync();
        if (_closed || Evaluation is null || _renderedRevision != Document.EvaluationRevision) return;

        var state = GraphicsForExport();
        if (!state.Objects.Any(IsAnimatedNumber)) throw new InvalidOperationException(Loc.T("modules.geometry.files.enableAnimationFirst"));

        var picker = new FileSavePicker { SuggestedFileName = Loc.T("modules.geometry.files.constructionAnimation") };
        picker.FileTypeChoices.Add(Loc.T("modules.geometry.files.animatedGif"), new[] { ".gif" });
        InitializePicker(picker);
        DispatchEvent("", "OnOpenDialog", "export");
        var file = await picker.PickSaveFileAsync();
        if (file is null || _closed) return;
        DispatchExportStarted("GIF");
        await WriteAnimatedGifAsync(file.Path, state);
        SetStatus(Loc.T("modules.geometry.files.gifExported"));
    }

    private static bool IsAnimatedNumber(ConstructionObject item)
        => item.Animate && double.TryParse(item.Definition, NumberStyles.Float, CultureInfo.InvariantCulture, out _);

    internal async Task WriteAnimatedGifAsync(string outputPath, ConstructionSnapshot state)
    {
        var typography = _display.Typography;
        var animated = state.Objects.Where(IsAnimatedNumber)
            .ToDictionary(item => item.Label, item => double.Parse(item.Definition, CultureInfo.InvariantCulture), StringComparer.Ordinal);
        const int width = 480;
        const int height = 360;
        const int frameCount = 64;
        const double frameDurationSeconds = .125;
        string temporary = outputPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, useAsync: true))
                await AnimatedGifEncoder.EncodeAsync(output, width, height, frameCount, RenderFrames(),
                    TimeSpan.FromSeconds(frameDurationSeconds), _lifetime.Token);
            _lifetime.Token.ThrowIfCancellationRequested();
            File.Move(temporary, outputPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
        async IAsyncEnumerable<byte[]> RenderFrames()
        {
            var kernel = new ConstructionKernel();
            for (int frameIndex = 0; frameIndex < frameCount; frameIndex++)
            {
                _lifetime.Token.ThrowIfCancellationRequested();
                var objects = state.Objects.Select(item =>
                {
                    if (!animated.TryGetValue(item.Label, out double initial)) return item;
                    double span = item.SliderMax - item.SliderMin;
                    double offset = initial - item.SliderMin + span * (frameIndex * frameDurationSeconds / 8);
                    double next = item.SliderMin + ((offset % span) + span) % span;
                    return item with { Definition = ComputerAlgebra.Number(next) };
                }).ToList();
                var frameState = state with { Objects = objects };
                var evaluation = await Task.Run(() => kernel.Evaluate(frameState, _lifetime.Token), _lifetime.Token);
                using var svg = CanvasSvgDocument.LoadFromXml(CanvasDevice.GetSharedDevice(), ConstructionExport.Svg(frameState, evaluation, typography));
                using var target = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), width, height, 96);
                using (var drawing = target.CreateDrawingSession())
                {
                    drawing.Clear(Microsoft.UI.Colors.White);
                    drawing.Transform = Matrix3x2.CreateScale((float)(width / ConstructionExport.Width));
                    drawing.DrawSvg(svg, new Windows.Foundation.Size(ConstructionExport.Width, ConstructionExport.Height));
                }
                if ((frameIndex + 1) % 8 == 0) SetStatus(Loc.T("modules.geometry.files.renderingGif", frameIndex + 1, frameCount));
                yield return target.GetPixelBytes();
            }
        }
    }

    internal static void ExportPdf(string path, ConstructionSnapshot state, ConstructionEvaluation evaluation, ConstructionTypography typography = null)
    {
        typography ??= ConstructionTypography.Default;
        var outlines = new ConstructionTextOutlines();
        using var document = new PdfDocument();
        var page = document.AddPage(); page.Width = XUnit.FromPoint(1000); page.Height = XUnit.FromPoint(750);
        using (var graphics = XGraphics.FromPdfPage(page))
        {
            var projection = new GeometryProjection(state, 1000, 750);
            foreach (var item in state.Objects.Where(evaluation.IsVisible).OrderByDescending(item => item.Image?.Background == true))
            {
                if (!evaluation.Values.TryGetValue(item.Label, out var value) || !value.Defined) continue;
                if (item.Image is { } asset)
                {
                    if (state.ThreeDimensional || value.ImageCorners is not { } corners) continue;
                    if (item.Opacity == 0) continue;
                    var transform = asset.Transform(corners, projection);
                    using var stream = new MemoryStream(asset.Data, 0, asset.Data.Length, writable: false, publiclyVisible: true);
                    using var image = XImage.FromStream(stream);
                    var saved = graphics.Save();
                    try
                    {
                        graphics.MultiplyTransform(new XMatrix(transform.M11, transform.M12, transform.M21, transform.M22, transform.M31, transform.M32));
                        if (asset.Crop is { } crop) graphics.IntersectClip(new XRect(crop.X, crop.Y, crop.Width, crop.Height));
                        graphics.DrawImage(image, 0, 0, 1, 1);
                    }
                    finally { graphics.Restore(saved); }
                    continue;
                }
                var color = XColor.FromArgb((int)item.Color);
                var fill = new XSolidBrush(XColor.FromArgb((int)(255 * item.Opacity), color.R, color.G, color.B));
                XPoint P(GeoVector point) { var p = projection.Project(point); return new(p.X, p.Y); }
                var fillPath = new XGraphicsPath { FillMode = XFillMode.Winding };
                foreach (var face in value.Faces)
                {
                    var a = P(face.A); var b = P(face.B); var c = P(face.C);
                    if ((b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X) < 0) (b, c) = (c, b);
                    fillPath.AddPolygon(new[] { a, b, c });
                }
                if (value.Faces.Count > 0) graphics.DrawPath(fill, fillPath);
                else if (value.Kind == GeometryKind.Region)
                    foreach (var line in projection.Paths(value)) graphics.DrawPolygon(fill, line.Select(p => new XPoint(p.X, p.Y)).ToArray(), XFillMode.Winding);
                var pen = new XPen(color, item.LineWidth) { LineCap = XLineCap.Round };
                var pattern = GeometryObjectStyle.Dashes(item.LineStyle);
                if (!pattern.IsEmpty) pen.DashPattern = pattern.ToArray().Select(length => Math.Max(.01, length)).ToArray();
                foreach (var line in projection.Paths(value))
                    graphics.DrawLines(pen, line.Select(p => new XPoint(p.X, p.Y)).ToArray());
                if (value.Points.Count == 0) continue;
                float radius = GeometryObjectStyle.Radius(item);
                var pointPen = new XPen(color, 1.6);
                var pointBrush = new XSolidBrush(color);
                foreach (var point in value.Points)
                {
                    var p = projection.Project(point);
                    if (item.PointStyle is GeometryPointStyle.Dot or GeometryPointStyle.PlainDot)
                        graphics.DrawEllipse(pointBrush, p.X - radius, p.Y - radius, radius * 2, radius * 2);
                    else if (item.PointStyle == GeometryPointStyle.Ring)
                        graphics.DrawEllipse(pointPen, p.X - radius, p.Y - radius, radius * 2, radius * 2);
                    else
                        foreach (var outline in GeometryObjectStyle.MarkerPaths(item.PointStyle, p, radius))
                        {
                            var marker = outline.Select(vertex => new XPoint(vertex.X, vertex.Y)).ToArray();
                            if (GeometryObjectStyle.FilledMarker(item.PointStyle)) graphics.DrawPolygon(pointBrush, marker, XFillMode.Winding);
                            else graphics.DrawLines(pointPen, marker);
                        }
                }
            }
            foreach (var item in state.Objects.Where(evaluation.IsVisible))
            {
                if (!evaluation.Values.TryGetValue(item.Label, out var value) || !value.Defined
                    || typography.GetText(item, value, projection) is not { } label) continue;
                var rings = outlines.Create(label.Text, label.Position, label.Size);
                if (rings.Length == 0) continue;
                var text = new XGraphicsPath { FillMode = XFillMode.Winding };
                foreach (var ring in rings) text.AddPolygon(ring.Select(point => new XPoint(point.X, point.Y)).ToArray());
                graphics.DrawPath(new XSolidBrush(XColor.FromArgb((int)item.Color)), text);
            }
        }
        document.Save(path);
    }
}
