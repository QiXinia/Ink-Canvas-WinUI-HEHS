using System.Diagnostics;
using Windows.Storage;
using Windows.Storage.Pickers;
using InkCanvas.AnalyticGeometry.Handwriting;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Localization;
using InkCanvas.Core.Settings;
using InkCanvas.Host.Contracts;
using InkCanvas.Platform.Interop;
using InkCanvas.Controls.Theming;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WinRT.Interop;

namespace InkCanvas.Modules.AnalyticGeometry;

internal sealed class MathInkDataLabelerService(ICanvasToolsHost host) : IMathInkLabelerService, IDisposable
{
    private MathInkDataLabelerWindow _window;
    private bool _disposed;

    public void Open()
    {
        if (_disposed) return;
        if (_window is null)
        {
            var created = new MathInkDataLabelerWindow(host, ArchiveDirectory());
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

    private static string ArchiveDirectory()
        => Path.Combine(ArchivePolicy.ResolveDirectory(ArchivePolicy.DefaultDirectory), "MathInkLabeler");
}

internal sealed class MathInkDataLabelerWindow : Window
{
    private readonly HandwritingInput _handwriting = new();
    private readonly string _archiveDirectory;
    private readonly MathInkAnnotationEditor _label = new();
    private readonly Button _save = new() { Content = Loc.T("modules.geometry.dataLabeler.saveAndContinue"), MinHeight = 42, MinWidth = 152 };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Opacity = .75 };
    private bool _saving, _disposed;

    public MathInkDataLabelerWindow(ICanvasToolsHost host, string archiveDirectory)
    {
        _archiveDirectory = Path.GetFullPath(archiveDirectory);
        Title = Loc.T("modules.geometry.dataLabeler.title");
        host.ConfigureNormalWindow(this, 880, 760);
        _handwriting.PickerOwner = () => WindowNative.GetWindowHandle(this);
        _handwriting.InsertButtonText = Loc.T("modules.geometry.dataLabeler.fillAnnotation");
        _handwriting.AnnotationInserted += FillLabel;

        var title = new TextBlock
        {
            Text = Loc.T("modules.geometry.dataLabeler.handwritingTitle"),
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
        var importButton = TouchButton(Glyphs.OpenStrokes, Loc.T("modules.geometry.dataLabeler.mergeImport"), async () => await ImportArchiveAsync());
        Grid.SetColumn(importButton, 1);
        heading.Children.Add(importButton);
        var exportButton = TouchButton(Glyphs.SaveStrokes, Loc.T("modules.geometry.dataLabeler.exportZip"), async () => await ExportArchiveAsync());
        Grid.SetColumn(exportButton, 2);
        heading.Children.Add(exportButton);
        var openArchive = TouchButton(Glyphs.OpenStrokes, Loc.T("modules.geometry.dataLabeler.openArchive"), () => OpenArchiveFolder());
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
        var suggestion = new Button { Content = Loc.T("modules.geometry.dataLabeler.fillSuggestion"), MinHeight = 42, MinWidth = 104, VerticalAlignment = VerticalAlignment.Bottom };
        AutomationProperties.SetName(suggestion, Loc.T("modules.geometry.dataLabeler.fillSuggestionTooltip"));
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
        _status.Text = Loc.T("modules.geometry.dataLabeler.instructions");
        LocalizedTypography.ApplyToWindow(this);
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
            _status.Text = Loc.T("modules.geometry.dataLabeler.fillFormulaFirst");
            return;
        }
        if (strokes.Length == 0)
        {
            _status.Text = Loc.T("modules.geometry.dataLabeler.writeFormulaFirst");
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
            _status.Text = Loc.T("modules.geometry.dataLabeler.autoSaved", result.SampleId, result.StrokeCount, result.PointCount);
        }
        catch (Exception ex)
        {
            if (!_disposed) _status.Text = Loc.T("modules.geometry.dataLabeler.saveFailed") + ex.GetBaseException().Message;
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
                _status.Text = Loc.T("modules.geometry.dataLabeler.mergeDone", result.ImportedCount, result.DuplicateCount, result.ReassignedIdCount);
        }
        catch (Exception ex)
        {
            if (!_disposed) _status.Text = Loc.T("modules.geometry.dataLabeler.mergeFailed") + ex.GetBaseException().Message;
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
            picker.FileTypeChoices.Add(Loc.T("modules.geometry.dataLabeler.datasetName"), new List<string> { ".zip" });
            picker.SuggestedFileName = $"MathInkLabeler-{DateTime.Now:yyyyMMdd-HHmmss}";
            InitializeWithWindow.Initialize(picker, owner);
            StorageFile file = await picker.PickSaveFileAsync();
            if (file is null || _disposed) return;

            _save.IsEnabled = false;
            await MathInkLabelArchive.ExportAsync(_archiveDirectory, file.Path);
            if (!_disposed) _status.Text = Loc.T("modules.geometry.dataLabeler.datasetExported", file.Path);
        }
        catch (Exception ex)
        {
            if (!_disposed) _status.Text = Loc.T("modules.geometry.dataLabeler.exportFailed") + ex.GetBaseException().Message;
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
        catch (Exception ex) { _status.Text = Loc.T("modules.geometry.dataLabeler.openFolderFailed") + ex.GetBaseException().Message; }
    }

    private void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _handwriting.AnnotationInserted -= FillLabel;
        _handwriting.Dispose();
    }
}
