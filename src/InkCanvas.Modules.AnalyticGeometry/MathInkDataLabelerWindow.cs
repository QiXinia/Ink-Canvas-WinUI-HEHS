using System.Diagnostics;
using Windows.Storage;
using Windows.Storage.Pickers;
using InkCanvas.AnalyticGeometry.Handwriting;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Settings;
using InkCanvas.Host.Contracts;
using InkCanvas.Platform.Interop;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WinRT.Interop;

namespace InkCanvas.Modules.AnalyticGeometry;

internal sealed class MathInkLabelerFactory : IMathInkLabelerFactory
{
    public IMathInkLabelerService Create(ICanvasToolsHost host, out IDisposable lifetime)
    {
        var labeler = new MathInkDataLabelerService(host);
        lifetime = labeler;
        return labeler;
    }
}

internal sealed class MathInkDataLabelerService(ICanvasToolsHost host) : IMathInkLabelerService, IDisposable
{
    private MathInkDataLabelerWindow _window;
    private bool _disposed;

    public void Open()
    {
        if (_disposed) return;
        if (_window is null)
        {
            var created = new MathInkDataLabelerWindow(host, Path.Combine(host.ArchiveDirectory, "MathInkLabeler"));
            created.Closed += (_, _) =>
            {
                if (ReferenceEquals(_window, created)) _window = null;
            };
            _window = created;
        }

        if (_window.AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
            presenter.Restore();
        _window.Activate();
        nint handle = WindowNative.GetWindowHandle(_window);
        if (NativeMethods.GetForegroundWindow() != handle) NativeMethods.SetForegroundWindow(handle);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _window?.Close();
        _window = null;
    }

}

internal sealed class MathInkDataLabelerWindow : Window
{
    private readonly HandwritingInput _handwriting = new();
    private readonly string _archiveDirectory;
    private readonly MathInkAnnotationEditor _label = new();
    private readonly Button _save = new() { Content = "保存标注并继续", MinHeight = 42, MinWidth = 152 };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Opacity = .75 };
    private bool _saving, _disposed;

    public MathInkDataLabelerWindow(ICanvasToolsHost host, string archiveDirectory)
    {
        _archiveDirectory = Path.GetFullPath(archiveDirectory);
        Title = "数学公式数据标注";
        host.ConfigureNormalWindow(this, 880, 760);
        _handwriting.PickerOwner = () => WindowNative.GetWindowHandle(this);
        _handwriting.InsertButtonText = "填入标注";
        _handwriting.AnnotationInserted += FillLabel;

        var title = new TextBlock
        {
            Text = "手写公式数据标注",
            FontSize = 24,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var heading = new Grid { ColumnSpacing = 12 };
        heading.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        heading.Children.Add(title);
        var importButton = TouchButton(Glyphs.OpenStrokes, "合并导入", async () => await ImportArchiveAsync());
        Grid.SetColumn(importButton, 1);
        heading.Children.Add(importButton);
        var exportButton = TouchButton(Glyphs.SaveStrokes, "导出 ZIP", async () => await ExportArchiveAsync());
        Grid.SetColumn(exportButton, 2);
        heading.Children.Add(exportButton);
        var openArchive = TouchButton(Glyphs.OpenStrokes, "打开存档", () => OpenArchiveFolder());
        Grid.SetColumn(openArchive, 3);
        heading.Children.Add(openArchive);

        var archivePath = new TextBlock
        {
            Text = _archiveDirectory,
            TextWrapping = TextWrapping.Wrap,
            Opacity = .68,
            FontSize = 12,
        };

        var labelTools = new Grid { ColumnSpacing = 8 };
        labelTools.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        labelTools.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        labelTools.Children.Add(_label.View);
        var suggestion = new Button { Content = "填入识别建议", MinHeight = 42, MinWidth = 104, VerticalAlignment = VerticalAlignment.Bottom };
        AutomationProperties.SetName(suggestion, "填入手写识别建议，可继续人工修改");
        suggestion.Click += (_, _) => _handwriting.InsertCurrentFormula();
        Grid.SetColumn(suggestion, 1);
        labelTools.Children.Add(suggestion);

        var footer = new Grid { ColumnSpacing = 10 };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _save.Click += async (_, _) => await SaveSampleAsync();
        footer.Children.Add(_save);
        Grid.SetColumn(_status, 1);
        footer.Children.Add(_status);

        var layout = new Grid { Padding = new Thickness(18), RowSpacing = 10 };
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.Children.Add(heading);
        Grid.SetRow(archivePath, 1);
        layout.Children.Add(archivePath);
        var body = new StackPanel { Spacing = 12, Children = { labelTools, _handwriting } };
        var scroll = new ScrollViewer
        {
            Content = body, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        Grid.SetRow(scroll, 2);
        layout.Children.Add(scroll);
        Grid.SetRow(footer, 3);
        layout.Children.Add(footer);

        Content = new Border
        {
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            Child = layout,
        };
        _status.Text = "写下公式、填写人工标注，再保存样本。记录包含原始矢量笔画，可用于后续训练。";
        Closed += (_, _) => Dispose();
    }

    private static TouchIconButton TouchButton(string glyph, string label, Action action)
    {
        var button = new TouchIconButton
        {
            Glyph = glyph,
            Label = label,
            IconSize = 18,
            MinWidth = 72,
            MinHeight = 48,
        };
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => action();
        return button;
    }

    private void FillLabel(string expression, string mathMl, string latex)
    {
        if (_disposed || _saving) return;
        _label.SetFormula(expression, mathMl, latex);
        _status.Text = "";
    }

    private async Task SaveSampleAsync()
    {
        if (_saving || _disposed) return;
        var (label, mathMl) = _label.GetAnnotation();
        InkCanvas.Core.Ink.InkStroke[] strokes = _handwriting.Controller.Document.Strokes
            .Where(stroke => stroke.Points.Count > 0)
            .ToArray();
        if (string.IsNullOrWhiteSpace(label))
        {
            _status.Text = "请填写完整公式后再保存。";
            return;
        }
        if (strokes.Length == 0)
        {
            _status.Text = "请先在手写区写下公式。";
            return;
        }

        _saving = true;
        _save.IsEnabled = false;
        try
        {
            var result = await MathInkLabelArchive.SaveAsync(_archiveDirectory, label, strokes, mathMl: mathMl);
            if (_disposed) return;
            _handwriting.ClearAll();
            _label.SetFormula("");
            _status.Text = $"已自动存档 · {result.SampleId} · {result.StrokeCount} 笔 · {result.PointCount} 点";
        }
        catch (Exception ex)
        {
            if (!_disposed) _status.Text = "保存失败 · " + ex.GetBaseException().Message;
        }
        finally
        {
            _saving = false;
            if (!_disposed) _save.IsEnabled = true;
        }
    }

    private async Task ImportArchiveAsync()
    {
        nint owner = WindowNative.GetWindowHandle(this);
        try
        {
            var picker = new FileOpenPicker();
            picker.FileTypeFilter.Add(".zip");
            InitializeWithWindow.Initialize(picker, owner);
            StorageFile file = await picker.PickSingleFileAsync();
            if (file is null || _disposed) return;

            _save.IsEnabled = false;
            var result = await MathInkLabelArchive.ImportAsync(_archiveDirectory, file.Path);
            if (!_disposed)
                _status.Text = $"合并完成 · 新增 {result.ImportedCount} 条 · 跳过重复 {result.DuplicateCount} 条 · 冲突重编号 {result.ReassignedIdCount} 条";
        }
        catch (Exception ex)
        {
            if (!_disposed) _status.Text = "合并导入失败 · " + ex.GetBaseException().Message;
        }
        finally
        {
            if (!_disposed) _save.IsEnabled = true;
        }
    }

    private async Task ExportArchiveAsync()
    {
        nint owner = WindowNative.GetWindowHandle(this);
        try
        {
            var picker = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            picker.FileTypeChoices.Add("数学手写标注数据集", new List<string> { ".zip" });
            picker.SuggestedFileName = $"MathInkLabeler-{DateTime.Now:yyyyMMdd-HHmmss}";
            InitializeWithWindow.Initialize(picker, owner);
            StorageFile file = await picker.PickSaveFileAsync();
            if (file is null || _disposed) return;

            _save.IsEnabled = false;
            await MathInkLabelArchive.ExportAsync(_archiveDirectory, file.Path);
            if (!_disposed) _status.Text = $"数据集已导出 · {file.Path}";
        }
        catch (Exception ex)
        {
            if (!_disposed) _status.Text = "导出失败 · " + ex.GetBaseException().Message;
        }
        finally
        {
            if (!_disposed) _save.IsEnabled = true;
        }
    }

    private void OpenArchiveFolder()
    {
        try
        {
            Directory.CreateDirectory(_archiveDirectory);
            Process.Start(new ProcessStartInfo(_archiveDirectory) { UseShellExecute = true });
        }
        catch (Exception ex) { _status.Text = "无法打开存档目录 · " + ex.GetBaseException().Message; }
    }

    private void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _handwriting.AnnotationInserted -= FillLabel;
        _handwriting.Dispose();
    }
}
