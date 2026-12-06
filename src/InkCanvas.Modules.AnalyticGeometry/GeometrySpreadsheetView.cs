using System.Text.Json;
using InkCanvas.AnalyticGeometry.Construction;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;
using Windows.System;

namespace InkCanvas.Modules.AnalyticGeometry;

internal sealed class GeometrySpreadsheetView : UserControl
{
    private const int Columns = 12, Rows = 24;
    private const double HeaderWidth = 42, HeaderHeight = 34, CellWidth = 82, CellHeight = 40, CellGap = 1;
    private const string CellClipboardFormat = "InkCanvas.GeometrySpreadsheet";
    private sealed record CellClipboard(SpreadsheetCell Origin, string[][] Definitions);
    private readonly ConstructionDocument _document;
    private readonly Action<string> _status;
    private readonly Action<string> _selectObject;
    private readonly Func<string, string> _execute;
    private readonly Action<object> _initializePicker;
    private readonly Grid _cells = new() { ColumnSpacing = CellGap, RowSpacing = CellGap };
    private readonly ScrollViewer _scroll;
    private readonly TextBlock[] _rowLabels = new TextBlock[Rows], _columnLabels = new TextBlock[Columns];
    private readonly Button[,] _buttons = new Button[Rows, Columns];
    private readonly TextBox _address = new() { MinWidth = 64, MaxLength = 19, MinHeight = 38 };
    private readonly TextBox _entry = new() { PlaceholderText = Loc.T("modules.geometry.spreadsheet.valueOrFormula"), MinHeight = 38, MaxLength = 4096 };
    private readonly ToggleButton _extend = new() { Content = Loc.T("modules.geometry.spreadsheet.range"), MinHeight = 38 };
    private readonly Border _fillHandle = new()
    {
        Width = 26, Height = 24, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), ManipulationMode = ManipulationModes.None,
    };
    private readonly Border _fillMarker = new() { Width = 9, Height = 9, CornerRadius = new CornerRadius(2),
        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false };
    private readonly Border _fillPreview = new() { IsHitTestVisible = false, BorderThickness = new Thickness(2), Visibility = Visibility.Collapsed };
    private (SpreadsheetCell First, SpreadsheetCell Last)? _fillSource;
    private uint _fillPointer;
    private SpreadsheetCell _fillDestination;
    private SpreadsheetCell _anchor = new(1, 1), _active = new(1, 1);
    private int _firstColumn = 1, _firstRow = 1;
    private IReadOnlyDictionary<string, GeometryValue> _values;
    private IReadOnlyDictionary<string, ConstructionObject> _objects = new Dictionary<string, ConstructionObject>();
    private List<ConstructionObject> _snapshot;
    private string _editorBaseline = "";
    private bool EditorDirty => _entry.Text != _editorBaseline;

    public GeometrySpreadsheetView(ConstructionDocument document, Action<string> status, Action<string> selectObject,
        Func<string, string> execute, Action<object> initializePicker)
    {
        _document = document;
        _status = status;
        _selectObject = selectObject;
        _execute = execute;
        _initializePicker = initializePicker;
        var layout = new Grid { RowSpacing = 6 };
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new() { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        var bar = new Grid { ColumnSpacing = 4 };
        bar.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        AutomationProperties.SetName(_address, Loc.T("modules.geometry.spreadsheet.goToCell"));
        AutomationProperties.SetName(_entry, Loc.T("modules.geometry.spreadsheet.cellDefinition"));
        bar.Children.Add(_address);
        Grid.SetColumn(_entry, 1);
        bar.Children.Add(_entry);
        var apply = new Button { Content = Loc.T("modules.geometry.spreadsheet.apply"), MinHeight = 38 };
        apply.Click += (_, _) => Run(() => CommitCell());
        Grid.SetColumn(apply, 2);
        bar.Children.Add(apply);
        layout.Children.Add(bar);
        var commands = new WrapPanel { Spacing = 4 };
        commands.Children.Add(_extend);
        var menu = new MenuFlyout();
        MenuAction(menu, Loc.T("modules.geometry.spreadsheet.copyCell"), Copy);
        var paste = new MenuFlyoutItem { Text = Loc.T("modules.geometry.spreadsheet.paste") };
        paste.Click += async (_, _) => await PasteAsync();
        menu.Items.Add(paste);
        var import = new MenuFlyoutItem { Text = Loc.T("modules.geometry.spreadsheet.importDataFile") };
        import.Click += async (_, _) => await ImportAsync();
        menu.Items.Add(import);
        MenuAction(menu, Loc.T("modules.geometry.spreadsheet.clearContents"), ClearSelection);
        menu.Items.Add(new MenuFlyoutSeparator());
        MenuAction(menu, Loc.T("modules.geometry.spreadsheet.createList"), () => CreateFromRange("list"));
        MenuAction(menu, Loc.T("modules.geometry.spreadsheet.createPointList"), () => CreateFromRange("points"));
        MenuAction(menu, Loc.T("modules.geometry.spreadsheet.createMatrix"), () => CreateFromRange("matrix"));
        MenuAction(menu, Loc.T("modules.geometry.spreadsheet.createPolyline"), () => CreateFromRange("polyline"));
        MenuAction(menu, Loc.T("modules.geometry.spreadsheet.createOperationTable"), CreateOperationTable);
        menu.Items.Add(new MenuFlyoutSeparator());
        MenuAction(menu, Loc.T("modules.geometry.spreadsheet.bold"), () => ToggleStyle(style => style with { Bold = !style.Bold }));
        MenuAction(menu, Loc.T("modules.geometry.spreadsheet.italic"), () => ToggleStyle(style => style with { Italic = !style.Italic }));
        MenuAction(menu, Loc.T("modules.geometry.spreadsheet.center"), () => ApplyStyle(new SpreadsheetCellStyle(Alignment: SpreadsheetAlignment.Center)));
        MenuAction(menu, Loc.T("modules.geometry.spreadsheet.alignRight"), () => ApplyStyle(new SpreadsheetCellStyle(Alignment: SpreadsheetAlignment.Right)));
        MenuAction(menu, Loc.T("modules.geometry.spreadsheet.clearFormatting"), () => ApplyStyle(default));
        menu.Items.Add(new MenuFlyoutSeparator());
        MenuAction(menu, Loc.T("modules.geometry.spreadsheet.createPointChart"), () => CreateFromRange("dotplot"));
        MenuAction(menu, Loc.T("modules.geometry.spreadsheet.createBoxPlot"), () => CreateFromRange("boxplot"));
        MenuAction(menu, Loc.T("modules.geometry.spreadsheet.createBarChart"), () => CreateFromRange("barchart"));
        MenuAction(menu, Loc.T("modules.geometry.spreadsheet.fitLine"), () => CreateFromRange("fitline"));
        MenuAction(menu, Loc.T("modules.geometry.spreadsheet.fitQuadratic"), () => CreateFromRange("fitpoly"));
        MenuAction(menu, Loc.T("modules.geometry.spreadsheet.exponentialFit"), () => CreateFromRange("fitexp"));
        MenuAction(menu, Loc.T("modules.geometry.spreadsheet.logarithmicFit"), () => CreateFromRange("fitlog"));
        MenuAction(menu, Loc.T("modules.geometry.spreadsheet.powerFit"), () => CreateFromRange("fitpow"));
        MenuAction(menu, Loc.T("modules.geometry.spreadsheet.goToAlgebraObject"), () => _selectObject(_active.Label));
        commands.Children.Add(new Button { Content = Loc.T("modules.geometry.spreadsheet.cellActions"), Flyout = menu, MinHeight = 38 });
        Nav(Loc.T("modules.geometry.spreadsheet.pageUp"), Glyphs.ChevronUp, 0, -Rows);
        Nav(Loc.T("modules.geometry.spreadsheet.pageDown"), Glyphs.ChevronDown, 0, Rows);
        Nav(Loc.T("modules.geometry.spreadsheet.pageLeft"), Glyphs.ChevronLeft, -Columns, 0);
        Nav(Loc.T("modules.geometry.spreadsheet.pageRight"), Glyphs.ChevronRight, Columns, 0);
        Grid.SetRow(commands, 1);
        layout.Children.Add(commands);

        _scroll = new ScrollViewer { Content = _cells, HorizontalScrollMode = ScrollMode.Enabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetRow(_scroll, 2);
        layout.Children.Add(_scroll);
        BuildGrid();
        _fillHandle.Child = _fillMarker;
        ToolTipService.SetToolTip(_fillHandle, Loc.T("modules.geometry.spreadsheet.fillDrag"));
        AutomationProperties.SetName(_fillHandle, Loc.T("modules.geometry.spreadsheet.fillHandle"));
        _cells.Children.Add(_fillPreview);
        _cells.Children.Add(_fillHandle);
        _fillHandle.PointerPressed += BeginFill;
        _fillHandle.PointerMoved += PreviewFill;
        _fillHandle.PointerReleased += FinishFill;
        _fillHandle.PointerCanceled += (_, _) => CancelFill();
        _fillHandle.PointerCaptureLost += (_, _) => CancelFill();
        Unloaded += (_, _) => CancelFill();
        Content = layout;
        AutomationProperties.SetName(this, Loc.T("modules.geometry.spreadsheet.title"));
        ActualThemeChanged += (_, _) => Paint();
        _address.KeyDown += (_, args) =>
        {
            if (args.Key != VirtualKey.Enter) return;
            args.Handled = true;
            Run(() =>
            {
                if (!SpreadsheetCell.TryParse(_address.Text.Trim().ToUpperInvariant(), out var cell))
                    throw new FormatException(Loc.T("modules.geometry.spreadsheet.invalidAddress"));
                Select(cell, extend: false, focus: true);
            });
        };
        _entry.KeyDown += (_, args) =>
        {
            if (args.Key == VirtualKey.Enter)
            {
                args.Handled = true;
                Run(() => Select(Offset(_active, 0, 1), extend: false, focus: true));
            }
            else if (args.Key == VirtualKey.Escape)
            {
                args.Handled = true;
                SyncEditor();
            }
        };
        Paint();

        void Nav(string name, string glyph, int columns, int rows)
        {
            var button = new TouchIconButton { Glyph = glyph, MinWidth = 38, MinHeight = 38 };
            AutomationProperties.SetName(button, name);
            ToolTipService.SetToolTip(button, name);
            button.Click += (_, _) => Run(() => Select(Offset(_active, columns, rows), extend: false, focus: false));
            commands.Children.Add(button);
        }
    }

    public void Update(ConstructionSnapshot snapshot, ConstructionEvaluation evaluation)
    {
        if (!ReferenceEquals(snapshot.Objects, _snapshot))
        {
            _objects = snapshot.Objects.ToDictionary(item => item.Label, StringComparer.Ordinal);
            _snapshot = snapshot.Objects;
        }
        _values = evaluation?.Values;
        Paint();
    }

    private void BuildGrid()
    {
        _cells.ColumnDefinitions.Add(new() { Width = new GridLength(HeaderWidth) });
        _cells.RowDefinitions.Add(new() { Height = new GridLength(HeaderHeight) });
        for (int column = 0; column < Columns; column++)
        {
            _cells.ColumnDefinitions.Add(new() { Width = new GridLength(CellWidth) });
            _columnLabels[column] = Header(column + 1, 0);
        }
        for (int row = 0; row < Rows; row++)
        {
            _cells.RowDefinitions.Add(new() { Height = new GridLength(CellHeight) });
            _rowLabels[row] = Header(0, row + 1);
            for (int column = 0; column < Columns; column++)
            {
                var text = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 1 };
                int c = column, r = row;
                var button = new Button { Content = text, HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(7, 0, 7, 0), MinHeight = 40, CornerRadius = new CornerRadius(1) };
                button.Click += (_, _) => Run(() => Select(new(_firstColumn + c, _firstRow + r),
                    _extend.IsChecked == true || ShiftDown(), focus: false));
                button.DoubleTapped += (_, _) => _entry.Focus(FocusState.Programmatic);
                button.KeyDown += CellKeyDown;
                Grid.SetRow(button, row + 1);
                Grid.SetColumn(button, column + 1);
                _cells.Children.Add(button);
                _buttons[row, column] = button;
            }
        }
    }

    private TextBlock Header(int column, int row)
    {
        var label = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(label, column);
        Grid.SetRow(label, row);
        _cells.Children.Add(label);
        return label;
    }

    private void Paint()
    {
        var normal = ThemeBrushes.Resolve(this, "IcStrokeBrush");
        var accent = ThemeBrushes.Resolve(this, "IcAccentBrush") ?? new SolidColorBrush(Microsoft.UI.Colors.DodgerBlue);
        for (int column = 0; column < Columns; column++) _columnLabels[column].Text = SpreadsheetCell.ColumnName(_firstColumn + column);
        for (int row = 0; row < Rows; row++)
        {
            _rowLabels[row].Text = (_firstRow + row).ToString();
            for (int column = 0; column < Columns; column++)
            {
                var cell = new SpreadsheetCell(_firstColumn + column, _firstRow + row);
                var button = _buttons[row, column];
                _objects.TryGetValue(cell.Label, out var item);
                GeometryValue value = null;
                _values?.TryGetValue(cell.Label, out value);
                var content = (TextBlock)button.Content;
                string display = item is null ? "" : value?.Defined == false ? Loc.T("modules.geometry.functionTable.undefined") : value?.Display ?? item.Definition;
                if (content.Text != display) content.Text = display;
                string name = display.Length == 0 ? cell.Label : cell.Label + " " + display;
                if (AutomationProperties.GetName(button) != name) AutomationProperties.SetName(button, name);
                bool selected = Contains(cell);
                button.BorderBrush = selected ? accent : normal;
                button.BorderThickness = new Thickness(cell == _active ? 2 : 1);
                var style = _document.State.SpreadsheetStyles.GetValueOrDefault(cell.Label);
                button.FontWeight = style.Bold ? Microsoft.UI.Text.FontWeights.Bold : Microsoft.UI.Text.FontWeights.Normal;
                button.FontStyle = style.Italic ? Windows.UI.Text.FontStyle.Italic : Windows.UI.Text.FontStyle.Normal;
                button.HorizontalContentAlignment = style.Alignment switch
                {
                    SpreadsheetAlignment.Center => HorizontalAlignment.Center,
                    SpreadsheetAlignment.Right => HorizontalAlignment.Right,
                    _ => HorizontalAlignment.Left,
                };
                button.Background = style.Background is uint color
                    ? new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb((byte)(color >> 24), (byte)(color >> 16),
                        (byte)(color >> 8), (byte)color)) : null;
            }
        }
        _fillMarker.Background = _fillPreview.BorderBrush = accent;
        if (_fillSource is null)
        {
            int cornerColumn = Math.Max(_active.Column, _anchor.Column) - _firstColumn + 1;
            int cornerRow = Math.Max(_active.Row, _anchor.Row) - _firstRow + 1;
            bool inView = cornerColumn is >= 1 and <= Columns && cornerRow is >= 1 and <= Rows;
            _fillHandle.Visibility = inView ? Visibility.Visible : Visibility.Collapsed;
            if (inView)
            {
                Grid.SetColumn(_fillHandle, cornerColumn);
                Grid.SetRow(_fillHandle, cornerRow);
            }
        }
        if (!EditorDirty) SyncEditor();
    }

    private void BeginFill(object sender, PointerRoutedEventArgs args)
    {
        if (_fillSource is not null || args.GetCurrentPoint(_fillHandle).Properties.IsRightButtonPressed) return;
        Run(() =>
        {
            CommitCell();
            var (first, width, height) = Range();
            if (!_fillHandle.CapturePointer(args.Pointer)) return;
            _fillSource = (first, Offset(first, width - 1, height - 1));
            _fillDestination = _fillSource.Value.Last;
            _fillPointer = args.Pointer.PointerId;
            args.Handled = true;
        });
    }

    private void PreviewFill(object sender, PointerRoutedEventArgs args)
    {
        if (_fillSource is not { } source || _fillPointer != args.Pointer.PointerId) return;
        var point = args.GetCurrentPoint(_cells).Position;
        int column = Math.Clamp((int)Math.Floor((point.X - HeaderWidth - CellGap) / (CellWidth + CellGap)), 0, Columns - 1);
        int row = Math.Clamp((int)Math.Floor((point.Y - HeaderHeight - CellGap) / (CellHeight + CellGap)), 0, Rows - 1);
        _fillDestination = new(_firstColumn + column, _firstRow + row);
        int left = Math.Max(_firstColumn, Math.Min(source.First.Column, _fillDestination.Column));
        int right = Math.Min(_firstColumn + Columns - 1, Math.Max(source.Last.Column, _fillDestination.Column));
        int top = Math.Max(_firstRow, Math.Min(source.First.Row, _fillDestination.Row));
        int bottom = Math.Min(_firstRow + Rows - 1, Math.Max(source.Last.Row, _fillDestination.Row));
        Grid.SetColumn(_fillPreview, left - _firstColumn + 1);
        Grid.SetRow(_fillPreview, top - _firstRow + 1);
        Grid.SetColumnSpan(_fillPreview, right - left + 1);
        Grid.SetRowSpan(_fillPreview, bottom - top + 1);
        _fillPreview.Visibility = Visibility.Visible;
        args.Handled = true;
    }

    private void FinishFill(object sender, PointerRoutedEventArgs args)
    {
        if (_fillSource is not { } source || _fillPointer != args.Pointer.PointerId) return;
        PreviewFill(sender, args);
        CancelFill();
        _fillHandle.ReleasePointerCapture(args.Pointer);
        Run(() =>
        {
            _document.ExtendSpreadsheetFill(source.First, source.Last, _fillDestination);
            _anchor = new(Math.Min(source.First.Column, _fillDestination.Column), Math.Min(source.First.Row, _fillDestination.Row));
            _active = new(Math.Max(source.Last.Column, _fillDestination.Column), Math.Max(source.Last.Row, _fillDestination.Row));
            Update(_document.State, null);
        });
    }

    private void CancelFill()
    {
        _fillSource = null;
        _fillPreview.Visibility = Visibility.Collapsed;
    }

    private void SyncEditor()
    {
        if (_address.FocusState == FocusState.Unfocused) _address.Text = _active.Label;
        _editorBaseline = _objects.TryGetValue(_active.Label, out var item) ? item.Definition : "";
        if (_entry.Text != _editorBaseline) _entry.Text = _editorBaseline;
        _entry.IsReadOnly = item?.Fixed == true;
    }

    private void Select(SpreadsheetCell cell, bool extend, bool focus)
    {
        CommitCell();
        int previousColumn = _firstColumn, previousRow = _firstRow;
        _active = cell;
        _address.Text = cell.Label;
        if (!extend) _anchor = cell;
        if (cell.Column < _firstColumn || cell.Column >= _firstColumn + Columns)
            _firstColumn = (cell.Column - 1) / Columns * Columns + 1;
        if (cell.Row < _firstRow || cell.Row >= _firstRow + Rows)
            _firstRow = (cell.Row - 1) / Rows * Rows + 1;
        _firstColumn = Math.Min(_firstColumn, SpreadsheetCell.MaximumColumn - Columns + 1);
        _firstRow = Math.Min(_firstRow, SpreadsheetCell.MaximumRow - Rows + 1);
        Paint();
        var button = _buttons[cell.Row - _firstRow, cell.Column - _firstColumn];
        if (focus)
        {
            if (previousColumn != _firstColumn || previousRow != _firstRow) _scroll.ChangeView(0, 0, null, true);
            button.Focus(FocusState.Programmatic);
            button.StartBringIntoView();
        }
    }

    private static SpreadsheetCell Offset(SpreadsheetCell cell, int columns, int rows) => new(
        Math.Clamp(cell.Column + columns, 1, SpreadsheetCell.MaximumColumn), Math.Clamp(cell.Row + rows, 1, SpreadsheetCell.MaximumRow));

    internal void CommitCell()
    {
        if (!EditorDirty) return;
        _document.SetSpreadsheetCells(new Dictionary<SpreadsheetCell, string> { [_active] = _entry.Text });
        _editorBaseline = _entry.Text;
        Update(_document.State, null);
    }

    private bool Contains(SpreadsheetCell cell) =>
        cell.Column >= Math.Min(_anchor.Column, _active.Column) && cell.Column <= Math.Max(_anchor.Column, _active.Column)
        && cell.Row >= Math.Min(_anchor.Row, _active.Row) && cell.Row <= Math.Max(_anchor.Row, _active.Row);

    private void ToggleStyle(Func<SpreadsheetCellStyle, SpreadsheetCellStyle> update)
    {
        var styles = SelectedCells().ToDictionary(cell => cell,
            cell => update(_document.State.SpreadsheetStyles.GetValueOrDefault(cell.Label)));
        _document.SetSpreadsheetCells(new Dictionary<SpreadsheetCell, string>(), styles);
        Paint();
    }

    private void ApplyStyle(SpreadsheetCellStyle style)
    {
        _document.SetSpreadsheetCells(new Dictionary<SpreadsheetCell, string>(),
            SelectedCells().ToDictionary(cell => cell, _ => style));
        Paint();
    }

    private IEnumerable<SpreadsheetCell> SelectedCells()
    {
        var (first, width, height) = Range();
        return Enumerable.Range(0, height).SelectMany(row => Enumerable.Range(0, width)
            .Select(column => Offset(first, column, row)));
    }

    private (SpreadsheetCell First, int Width, int Height) Range()
    {
        var first = new SpreadsheetCell(Math.Min(_active.Column, _anchor.Column), Math.Min(_active.Row, _anchor.Row));
        int width = Math.Abs(_active.Column - _anchor.Column) + 1, height = Math.Abs(_active.Row - _anchor.Row) + 1;
        if ((long)width * height > 10_000) throw new FormatException(Loc.T("modules.geometry.spreadsheet.cellLimit"));
        return (first, width, height);
    }

    private void Copy()
    {
        CommitCell();
        var (first, width, height) = Range();
        var definitions = new string[height][];
        var values = new string[height];
        for (int row = 0; row < height; row++)
        {
            var labels = Enumerable.Range(0, width).Select(column => Offset(first, column, row).Label).ToArray();
            definitions[row] = labels.Select(label => _objects.TryGetValue(label, out var item) ? item.Definition : "").ToArray();
            values[row] = string.Join('\t', labels.Select((label, index) => _values?.TryGetValue(label, out var value) == true
                ? Escape(value.Defined ? value.Display : definitions[row][index]) : Escape(definitions[row][index])));
        }
        var clipboard = new DataPackage();
        clipboard.SetText(string.Join(Environment.NewLine, values));
        clipboard.SetData(CellClipboardFormat, JsonSerializer.Serialize(new CellClipboard(first, definitions)));
        Clipboard.SetContent(clipboard);
        _status(Loc.T("modules.geometry.spreadsheet.copiedFrom", first.Label));
    }

    private static string Escape(string value) => value.Length > 0
        && (value.StartsWith('"') || value.Contains('\t') || value.Contains('\n') || value.Contains('\r'))
        ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;

    private async Task PasteAsync()
    {
        try
        {
            var target = _active;
            int revision = _document.Revision;
            var clipboard = Clipboard.GetContent();
            CellClipboard copied = null;
            if (clipboard.Contains(CellClipboardFormat) && await clipboard.GetDataAsync(CellClipboardFormat) is string json)
            {
                if (json.Length > 2_000_000) throw new FormatException(Loc.T("modules.geometry.spreadsheet.clipboardTooLarge"));
                copied = JsonSerializer.Deserialize<CellClipboard>(json);
            }
            var rows = copied?.Definitions ?? (clipboard.Contains(StandardDataFormats.Text)
                ? ParseDelimited(await clipboard.GetTextAsync(), '\t') : []);
            if (_active != target || revision != _document.Revision || XamlRoot is null) return;
            PasteRows(target, rows, copied?.Origin);
        }
        catch (Exception error) { _status(error.GetBaseException().Message); }
    }

    private async Task ImportAsync()
    {
        try
        {
            CommitCell();
            var target = _active;
            int revision = _document.Revision;
            var picker = new FileOpenPicker();
            foreach (string extension in new[] { ".csv", ".tsv", ".txt", ".dat" }) picker.FileTypeFilter.Add(extension);
            _initializePicker(picker);
            var file = await picker.PickSingleFileAsync();
            if (file is null || XamlRoot is null || revision != _document.Revision || target != _active) return;
            if (new FileInfo(file.Path).Length > 2_000_000) throw new FormatException(Loc.T("modules.geometry.spreadsheet.dataFileTooLarge"));
            string contents = await File.ReadAllTextAsync(file.Path);
            if (XamlRoot is null || revision != _document.Revision || target != _active) return;
            char separator = file.FileType.Equals(".csv", StringComparison.OrdinalIgnoreCase)
                || !contents.Contains('\t') && contents.Contains(',') ? ',' : '\t';
            var rows = ParseDelimited(contents, separator);
            for (int row = 0; row < rows.Length; row++)
            for (int column = 0; column < rows[row].Length; column++)
            {
                string value = rows[row][column].Trim();
                if (value.Length != 0 && !value.StartsWith('=') && !double.TryParse(value, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out _))
                    rows[row][column] = JsonSerializer.Serialize(value);
            }
            PasteRows(target, rows, null);
            _status(Loc.T("modules.geometry.spreadsheet.importedRows", rows.Length, target.Label));
        }
        catch (Exception error) { _status(error.GetBaseException().Message); }
    }

    private void PasteRows(SpreadsheetCell target, string[][] rows, SpreadsheetCell? origin)
    {
        var updates = new Dictionary<SpreadsheetCell, string>();
        for (int row = 0; row < rows.Length; row++)
        for (int column = 0; column < rows[row].Length; column++)
        {
            if (updates.Count >= 10_000 || target.Column + (long)column > SpreadsheetCell.MaximumColumn
                || target.Row + (long)row > SpreadsheetCell.MaximumRow) throw new FormatException(Loc.T("modules.geometry.spreadsheet.pasteOutOfRange"));
            var destination = new SpreadsheetCell(target.Column + column, target.Row + row);
            string definition = rows[row][column] ?? "";
            updates.Add(destination, origin is { } copied
                ? SpreadsheetCell.ShiftReferences(definition, target.Column - copied.Column, target.Row - copied.Row) : definition);
        }
        _document.SetSpreadsheetCells(updates);
        _editorBaseline = _entry.Text;
        Update(_document.State, null);
    }

    private static string[][] ParseDelimited(string text, char separator)
    {
        if (text.Length > 2_000_000) throw new FormatException(Loc.T("modules.geometry.spreadsheet.clipboardTooLarge"));
        var rows = new List<string[]>();
        var fields = new List<string>();
        var field = new System.Text.StringBuilder();
        bool quoted = false;
        int count = 0;
        void EndField()
        {
            if (++count > 10_000) throw new FormatException(Loc.T("modules.geometry.spreadsheet.pasteOutOfRange"));
            fields.Add(field.ToString());
            field.Clear();
        }
        for (int index = 0; index < text.Length; index++)
        {
            char character = text[index];
            if (character == '"' && quoted)
            {
                if (index + 1 < text.Length && text[index + 1] == '"') { field.Append('"'); index++; }
                else quoted = false;
            }
            else if (character == '"' && field.Length == 0 && index + 1 < text.Length
                && (text[index + 1] == '"' || text.IndexOf('"', index + 1) >= 0)) quoted = true;
            else if (!quoted && (character == separator || character is '\r' or '\n'))
            {
                EndField();
                if (character == separator) continue;
                if (character == '\r' && index + 1 < text.Length && text[index + 1] == '\n') index++;
                rows.Add(fields.ToArray());
                fields.Clear();
            }
            else field.Append(character);
        }
        if (quoted) throw new FormatException(Loc.T("modules.geometry.spreadsheet.unclosedQuote"));
        if (fields.Count > 0 || field.Length > 0) { EndField(); rows.Add(fields.ToArray()); }
        return rows.ToArray();
    }

    private void ClearSelection()
    {
        var (first, width, height) = Range();
        var changes = new Dictionary<SpreadsheetCell, string>();
        for (int row = 0; row < height; row++)
        for (int column = 0; column < width; column++)
            changes.Add(Offset(first, column, row), "");
        _document.SetSpreadsheetCells(changes);
        _editorBaseline = _entry.Text;
        Update(_document.State, null);
    }

    private void CreateFromRange(string kind)
    {
        CommitCell();
        var (first, width, height) = Range();
        bool pointColumns = kind is "points" or "polyline" or "fitline" or "fitpoly" or "fitexp" or "fitlog" or "fitpow";
        if (pointColumns && width != 2)
            throw new FormatException(Loc.T("modules.geometry.spreadsheet.selectTwoColumns"));
        string Label(int column, int row) => Offset(first, column, row).Label;
        string List(IEnumerable<string> items) => "{" + string.Join(',', items) + "}";
        var rows = Enumerable.Range(0, height);
        var list = kind switch
        {
            _ when pointColumns => List(rows.Select(row => "(" + Label(0, row) + "," + Label(1, row) + ")")),
            "matrix" => List(rows.Select(row => List(Enumerable.Range(0, width).Select(column => Label(column, row))))),
            _ => $"CellRange({first.Label},{Label(width - 1, height - 1)})",
        };
        var definition = kind switch
        {
            "polyline" => $"Polyline({list})",
            "fitline" => $"FitLine({list})",
            "fitpoly" => $"FitPoly({list},2)",
            "fitexp" => $"FitExp({list})",
            "fitlog" => $"FitLog({list})",
            "fitpow" => $"FitPow({list})",
            "dotplot" => $"DotPlot({list})",
            "boxplot" => $"BoxPlot(0,1,{list})",
            "barchart" => $"BarChart({list},0.8)",
            _ => list,
        };
        var label = ConstructionDocument.NextLabel(_document.State.Objects, "L");
        _execute(label + "=" + definition);
        _status(Loc.T("modules.geometry.spreadsheet.created") + label + "。");
    }

    private void CreateOperationTable()
    {
        CommitCell();
        var (first, width, height) = Range();
        if (width < 2 || height < 2 || !_objects.TryGetValue(first.Label, out var function)
            || !InkCanvas.AnalyticGeometry.Algebra.MathSyntax.Call(function.Definition, out var command, out var arguments)
            || !(command.Equals("Surface", StringComparison.OrdinalIgnoreCase) && arguments.Length <= 5
                || command.Equals("SurfaceFunction", StringComparison.OrdinalIgnoreCase)))
            throw new FormatException(Loc.T("modules.geometry.spreadsheet.operationTableNeeds"));
        for (int column = 1; column < width; column++)
            if (!_objects.ContainsKey(Offset(first, column, 0).Label)) throw new FormatException(Loc.T("modules.geometry.spreadsheet.firstRowIncomplete"));
        for (int row = 1; row < height; row++)
            if (!_objects.ContainsKey(Offset(first, 0, row).Label)) throw new FormatException(Loc.T("modules.geometry.spreadsheet.firstColumnIncomplete"));
        var updates = new Dictionary<SpreadsheetCell, string>();
        for (int row = 1; row < height; row++)
        for (int column = 1; column < width; column++)
            updates.Add(Offset(first, column, row),
                $"SpreadsheetEvaluate({first.Label},{Offset(first, column, 0).Label},{Offset(first, 0, row).Label})");
        _document.SetSpreadsheetCells(updates);
        Update(_document.State, null);
        _status(Loc.T("modules.geometry.spreadsheet.operationTableCreated"));
    }

    private void CellKeyDown(object sender, KeyRoutedEventArgs args)
    {
        var movement = args.Key switch
        {
            VirtualKey.Left => (-1, 0), VirtualKey.Right => (1, 0), VirtualKey.Up => (0, -1), VirtualKey.Down or VirtualKey.Enter => (0, 1),
            VirtualKey.PageUp => (0, -Rows), VirtualKey.PageDown => (0, Rows), _ => (0, 0),
        };
        if (movement != (0, 0))
        {
            args.Handled = true;
            Run(() => Select(Offset(_active, movement.Item1, movement.Item2), ShiftDown(), focus: true));
        }
    }

    public bool HandleShortcut(VirtualKey key, VirtualKeyModifiers modifiers)
    {
        if ((modifiers & VirtualKeyModifiers.Control) != 0)
        {
            if (key == VirtualKey.C) { Run(Copy); return true; }
            if (key == VirtualKey.V) { _ = PasteAsync(); return true; }
        }
        if (key == VirtualKey.Delete) { Run(ClearSelection); return true; }
        if (key == VirtualKey.F2) { _entry.Focus(FocusState.Programmatic); return true; }
        return false;
    }

    private void MenuAction(MenuFlyout menu, string title, Action action)
    {
        var item = new MenuFlyoutItem { Text = title };
        item.Click += (_, _) => Run(action);
        menu.Items.Add(item);
    }

    private void Run(Action action)
    {
        try { action(); }
        catch (Exception error) { _status(error.GetBaseException().Message); }
    }

    private static bool ShiftDown() => Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift)
        .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
}
