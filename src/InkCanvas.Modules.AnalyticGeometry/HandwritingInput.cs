using System.Numerics;
using System.Text;
using InkCanvas.AnalyticGeometry.Algebra;
using InkCanvas.AnalyticGeometry.Handwriting;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Latex;
using InkCanvas.Core.Localization;
using InkCanvas.Core.Selection;
using InkCanvas.Ink;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;
using Windows.UI.Input.Inking;
using Windows.Storage.Pickers;

namespace InkCanvas.Modules.AnalyticGeometry;

/// <summary>
/// Built-in mathematical handwriting input panel inspired by Windows Math Input Panel.
/// Combines our offline 2D math structure recognizer (fractions, radicals, superscripts, subscripts)
/// with live WinUI 3 MathML preview, ruled ink pad, stroke eraser, and Select &amp; Correct symbol correction.
/// </summary>
public sealed class HandwritingInput : UserControl, IDisposable
{
    private enum PadMode { Write, Erase, Correct }

    private readonly InkController _controller = new() { RecognizeShapes = false, MultiTouchEnabled = true, PalmErases = false };
    private readonly InkSurface _surface;
    private readonly Canvas _gridBackdrop = new() { IsHitTestVisible = false };
    private readonly MathFormulaView _liveMath = new();
    private readonly TextBlock _expressionBadge = new() { FontFamily = new FontFamily("Cambria Math"), FontSize = 14, Opacity = 0.78, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _insertButton = new() { Content = Loc.T("modules.geometry.handwriting.insertFormula"), MinHeight = 40, MinWidth = 88, IsEnabled = false };
    private readonly StackPanel _candidates = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.78 };
    private readonly TouchIconButton _writeBtn, _eraseBtn, _correctBtn;
    private readonly Button _recognize = new() { Content = Loc.T("modules.geometry.handwriting.recognize"), MinHeight = 40, MinWidth = 64 };
    private readonly DispatcherQueueTimer _autoRecognize;
    public Func<nint> PickerOwner { get; set; }
    private readonly Dictionary<Guid, (Guid[] Strokes, string Symbol)> _symbolOverrides = new();
    private readonly CancellationTokenSource _lifetime = new();

    private InkRecognizerContainer _windowsRecognizer;
    private MathInkRecognitionResult _lastResult;
    private Guid[] _recognizedStrokeIds = [];
    private PadMode _mode = PadMode.Write;
    private int _version;
    private bool _busy, _disposed, _windowsRecognizerChecked;

    public event Action<string> CandidateChosen;
    public event Action<string, string> FormulaInserted;
    internal event Action<string, string, string> AnnotationInserted;
    internal string InsertButtonText { set => _insertButton.Content = value; }
    public bool RecognitionAvailable => true;
    public InkController Controller => _controller;
    public MathInkRecognitionResult LastRecognition => _lastResult;

    public HandwritingInput()
    {
        _controller.CurrentAttributes.BaseWidth = 3.2f;
        _controller.CurrentAttributes.Color = new InkColor(255, 22, 34, 56);
        _controller.CurrentAttributes.TaperKind = TaperKind.None;

        _surface = new InkSurface
        {
            Controller = _controller,
            Height = 200,
            ClearColor = Color.FromArgb(0, 255, 255, 255),
        };
        _controller.SelectionMode = InkSelectionMode.Lasso;
        _controller.Document.Changed += OnDocumentChanged;
        _controller.SelectionChanged += OnCorrectionSelectionChanged;

        _autoRecognize = DispatcherQueue.CreateTimer();
        _autoRecognize.IsRepeating = false;
        _autoRecognize.Interval = TimeSpan.FromMilliseconds(360);
        _autoRecognize.Tick += async (_, _) => await RecognizeAsync();
        _surface.InputStarting += _ =>
        {
            _autoRecognize.Stop();
            if (_mode != PadMode.Correct) InvalidateRecognition();
        };
        _surface.InputEnded += () =>
        {
            if (_mode != PadMode.Correct || _lastResult is null) QueueRecognition();
        };

        // Top MathML Preview Strip (Windows Math Input Panel signature yellow/cream preview bar)
        var previewHeader = new Grid { ColumnSpacing = 10, Padding = new Thickness(10, 6, 10, 6) };
        previewHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        previewHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        previewHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _liveMath.Visibility = Visibility.Collapsed;
        var previewHost = new Grid { MinHeight = 46 };
        var placeholder = new TextBlock
        {
            Text = Loc.T("modules.geometry.handwriting.placeholder"),
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0.6,
            FontSize = 13,
        };
        previewHost.Children.Add(placeholder);
        previewHost.Children.Add(_liveMath);
        _liveMath.RegisterPropertyChangedCallback(VisibilityProperty, (_, _) =>
            placeholder.Visibility = _liveMath.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible);
        previewHeader.Children.Add(previewHost);
        Grid.SetColumn(_expressionBadge, 1); previewHeader.Children.Add(_expressionBadge);
        Grid.SetColumn(_insertButton, 2); previewHeader.Children.Add(_insertButton);
        _insertButton.Click += (_, _) => InsertCurrentFormula();

        var previewCard = new Border
        {
            Child = previewHeader,
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Background = new SolidColorBrush(Color.FromArgb(255, 255, 252, 236)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(255, 224, 212, 168)),
        };

        // Ink Pad with subtle ruled math grid + Select & Correct overlay
        var padGrid = new Grid { Height = 200 };
        padGrid.Children.Add(_gridBackdrop);
        padGrid.Children.Add(_surface);
        padGrid.SizeChanged += (_, _) => DrawGridBackdrop(padGrid.ActualWidth, padGrid.ActualHeight);

        var padBorder = new Border
        {
            Child = padGrid,
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Background = new SolidColorBrush(Color.FromArgb(255, 252, 253, 255)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(255, 204, 213, 226)),
        };
        AutomationProperties.SetName(_surface, Loc.T("modules.geometry.handwriting.boardName"));

        // Right Tool Strip (Windows Math Input Panel style: Write, Erase, Select & Correct, Undo, Clear)
        _writeBtn = ToolButton(Glyphs.Pen, Loc.T("modules.geometry.handwriting.write"), () => SetPadMode(PadMode.Write));
        _eraseBtn = ToolButton(Glyphs.Eraser, Loc.T("modules.geometry.handwriting.erase"), () => SetPadMode(PadMode.Erase));
        _correctBtn = ToolButton(Glyphs.Select, Loc.T("modules.geometry.handwriting.lassoCorrect"), () => SetPadMode(PadMode.Correct));
        var undoBtn = ToolButton(Glyphs.Undo, Loc.T("modules.geometry.handwriting.undo"), () => { _controller.Undo(); });
        var clearBtn = ToolButton(Glyphs.Delete, Loc.T("modules.geometry.handwriting.clear"), ClearAll);

        var rightTools = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Top };
        rightTools.Children.Add(_writeBtn);
        rightTools.Children.Add(_eraseBtn);
        rightTools.Children.Add(_correctBtn);
        rightTools.Children.Add(undoBtn);
        rightTools.Children.Add(clearBtn);

        var mainRow = new Grid { ColumnSpacing = 8 };
        mainRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        mainRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        mainRow.Children.Add(padBorder);
        Grid.SetColumn(rightTools, 1); mainRow.Children.Add(rightTools);

        // Bottom candidate strip + status
        _recognize.Click += async (_, _) => await RecognizeAsync();
        var footer = new Grid { ColumnSpacing = 8 };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.Children.Add(_recognize);
        var candidateScroll = new ScrollViewer
        {
            Content = _candidates,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        Grid.SetColumn(candidateScroll, 1); footer.Children.Add(candidateScroll);
        var modelSettings = ToolButton(Glyphs.Settings, Loc.T("modules.geometry.handwriting.modelMenu"));
        var modelMenu = new MenuFlyout();
        var importModel = new MenuFlyoutItem { Text = Loc.T("modules.geometry.handwriting.importModel") };
        importModel.Click += async (_, _) => await ImportModelAsync();
        var modelSource = new MenuFlyoutItem { Text = Loc.T("modules.geometry.handwriting.openModelDownloadPage") };
        modelSource.Click += async (_, _) => await Windows.System.Launcher.LaunchUriAsync(
            new Uri("https://github.com/dawei7/professor-euler-math-recognition/releases/tag/m6"));
        modelMenu.Items.Add(importModel);
        modelMenu.Items.Add(modelSource);
        var removeModel = new MenuFlyoutItem { Text = Loc.T("modules.geometry.handwriting.removeLocalModel") };
        removeModel.Click += async (_, _) => await ChangeModelAsync(LocalMathInkModel.Uninstall, Loc.T("modules.geometry.handwriting.modelRemoved"));
        modelMenu.Items.Add(removeModel);
        modelMenu.Opening += (_, _) => removeModel.IsEnabled = LocalMathInkModel.IsInstalled;
        modelSettings.Flyout = modelMenu;
        Grid.SetColumn(modelSettings, 2); footer.Children.Add(modelSettings);

        var root = new StackPanel { Spacing = 8 };
        root.Children.Add(previewCard);
        root.Children.Add(mainRow);
        root.Children.Add(footer);
        root.Children.Add(_status);
        Content = root;

        SetPadMode(PadMode.Write);
        _status.Text = Loc.T("modules.geometry.handwriting.ready");
        ActualThemeChanged += (_, _) => ApplyTheme(previewCard, padBorder);
        ApplyTheme(previewCard, padBorder);
    }

    private static TouchIconButton ToolButton(string glyph, string label, Action action = null)
    {
        var btn = new TouchIconButton
        {
            Glyph = glyph,
            Label = label,
            IconSize = 16,
            LabelFontSize = 10,
            MinWidth = 48,
            MinHeight = 40,
            Padding = new Thickness(4, 3, 4, 3),
        };
        AutomationProperties.SetName(btn, Loc.T("modules.geometry.handwriting.boardPrefix") + label);
        ToolTipService.SetToolTip(btn, label);
        if (action is not null) btn.Click += (_, _) => action();
        return btn;
    }

    private void ApplyTheme(Border previewCard, Border padBorder)
    {
        bool dark = ActualTheme == ElementTheme.Dark;
        previewCard.Background = new SolidColorBrush(dark ? Color.FromArgb(255, 48, 45, 34) : Color.FromArgb(255, 255, 252, 236));
        previewCard.BorderBrush = new SolidColorBrush(dark ? Color.FromArgb(255, 92, 84, 58) : Color.FromArgb(255, 224, 212, 168));
        padBorder.Background = new SolidColorBrush(dark ? Color.FromArgb(255, 28, 31, 37) : Color.FromArgb(255, 252, 253, 255));
        padBorder.BorderBrush = new SolidColorBrush(dark ? Color.FromArgb(255, 64, 72, 84) : Color.FromArgb(255, 204, 213, 226));
        _controller.CurrentAttributes.Color = dark ? new InkColor(255, 232, 240, 255) : new InkColor(255, 22, 34, 56);
    }

    private void DrawGridBackdrop(double width, double height)
    {
        _gridBackdrop.Children.Clear();
        if (width < 20 || height < 20) return;
        bool dark = ActualTheme == ElementTheme.Dark;
        var minor = new SolidColorBrush(dark ? Color.FromArgb(28, 180, 198, 224) : Color.FromArgb(36, 120, 150, 196));
        var baseline = new SolidColorBrush(dark ? Color.FromArgb(52, 130, 170, 230) : Color.FromArgb(62, 92, 138, 206));
        const double step = 24;
        for (double x = step; x < width; x += step)
            _gridBackdrop.Children.Add(new Line { X1 = x, Y1 = 0, X2 = x, Y2 = height, Stroke = minor, StrokeThickness = 1 });
        for (double y = step; y < height; y += step)
            _gridBackdrop.Children.Add(new Line { X1 = 0, Y1 = y, X2 = width, Y2 = y, Stroke = minor, StrokeThickness = 1 });
        // Center writing guide line (like Windows Math Input Panel)
        double midY = Math.Round(height * 0.56);
        _gridBackdrop.Children.Add(new Line
        {
            X1 = 12, Y1 = midY, X2 = width - 12, Y2 = midY,
            Stroke = baseline, StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 4, 4 },
        });
    }

    private void SetPadMode(PadMode mode)
    {
        _mode = mode;
        _writeBtn.IsSelected = mode == PadMode.Write;
        _eraseBtn.IsSelected = mode == PadMode.Erase;
        _correctBtn.IsSelected = mode == PadMode.Correct;
        _controller.Tool = mode switch
        {
            PadMode.Correct => InkTool.Select,
            PadMode.Erase => InkTool.Eraser,
            _ => InkTool.Pen,
        };
        _controller.EraserMode = InkEraserMode.WholeStroke;
        if (mode == PadMode.Correct) _status.Text = Loc.T("modules.geometry.handwriting.circleSymbol");
    }

    public void ClearAll()
    {
        _autoRecognize.Stop();
        _symbolOverrides.Clear();
        _lastResult = null;
        _recognizedStrokeIds = [];
        _controller.Clear();
        _candidates.Children.Clear();
        _liveMath.Visibility = Visibility.Collapsed;
        _expressionBadge.Text = "";
        _insertButton.IsEnabled = false;
        _status.Text = Loc.T("modules.geometry.handwriting.boardCleared");
    }

    private void TryInitializeWindowsRecognizer()
    {
        if (_disposed || _windowsRecognizerChecked) return;
        _windowsRecognizerChecked = true;
        try
        {
            var container = new InkRecognizerContainer();
            var english = container.GetRecognizers().FirstOrDefault(engine => engine.Name.Contains("English", StringComparison.OrdinalIgnoreCase));
            if (english is null) return;
            container.SetDefaultRecognizer(english);
            _windowsRecognizer = container;
        }
        catch (Exception)
        {
            _windowsRecognizer = null;
        }
    }

    private void OnDocumentChanged()
    {
        InvalidateRecognition();
        if (_controller.Document.Count == 0) _symbolOverrides.Clear();
        if (_symbolOverrides.Count > 0)
        {
            var remaining = _controller.Document.Strokes.Select(stroke => stroke.Id).ToHashSet();
            foreach (var (id, correction) in _symbolOverrides.ToArray())
                if (correction.Strokes.Any(stroke => !remaining.Contains(stroke))) _symbolOverrides.Remove(id);
        }
        QueueRecognition();
    }

    private void InvalidateRecognition()
    {
        _version++;
        if (_lastResult is null) return;
        _lastResult = null;
        _recognizedStrokeIds = [];
        _candidates.Children.Clear();
        _liveMath.Visibility = Visibility.Collapsed;
        _expressionBadge.Text = "";
        _insertButton.IsEnabled = false;
        _status.Text = Loc.T("modules.geometry.handwriting.waiting");
    }

    private void QueueRecognition()
    {
        if (_disposed) return;
        _autoRecognize.Stop();
        if (_controller.Document.Count > 0 && !_controller.HasActiveInteraction) _autoRecognize.Start();
    }

    private async Task ImportModelAsync()
    {
        nint owner = PickerOwner?.Invoke() ?? 0;
        if (_disposed || owner == 0) return;
        try
        {
            var picker = new FileOpenPicker();
            picker.FileTypeFilter.Add(".zip");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, owner);
            var file = await picker.PickSingleFileAsync();
            if (file is null || _disposed) return;
            await ChangeModelAsync(() => LocalMathInkModel.Install(file.Path), Loc.T("modules.geometry.handwriting.modelImported"));
        }
        catch (Exception ex)
        {
            if (!_disposed) _status.Text = Loc.T("modules.geometry.handwriting.modelOpenFailed") + ex.GetBaseException().Message;
        }
    }

    private async Task ChangeModelAsync(Action change, string success)
    {
        try
        {
            await Task.Run(change);
            if (_disposed) return;
            InvalidateRecognition();
            _status.Text = success;
            QueueRecognition();
        }
        catch (Exception ex)
        {
            if (!_disposed) _status.Text = Loc.T("modules.geometry.handwriting.modelUpdateFailed") + ex.GetBaseException().Message;
        }
    }

    public async Task RecognizeAsync()
    {
        if (_disposed || _busy || _controller.Document.Count == 0 || _controller.HasActiveInteraction) return;
        _autoRecognize.Stop();
        _busy = true;
        _recognize.IsEnabled = false;
        int version = _version;
        try
        {
            var strokes = _controller.Document.Strokes.Where(stroke => stroke.Points.Count > 0).ToArray();
            var inkStrokes = new MathInkStroke[strokes.Length];
            var overridesSnapshot = new Dictionary<int, string>();
            for (int i = 0; i < strokes.Length; i++)
            {
                inkStrokes[i] = new MathInkStroke(i, strokes[i].Points.Select(p => new InkSample(p.X, p.Y)).ToArray());
                if (_symbolOverrides.TryGetValue(strokes[i].Id, out var correction))
                    overridesSnapshot.Add(i, correction.Symbol);
            }
            bool useModel = _mode == PadMode.Write && overridesSnapshot.Count == 0 && LocalMathInkModel.IsInstalled;
            var (builtIn, fromModel) = await Task.Run(() =>
            {
                var result = MathInkRecognizer.Recognize(inkStrokes, overridesSnapshot);
                if (!useModel || inkStrokes.Length == 0) return (result, false);
                foreach (string latex in LocalMathInkModel.Recognize(inkStrokes, _lifetime.Token))
                {
                    if (!LatexToMathML.TryConvert(latex, out string mathMl, out _)) continue;
                    try
                    {
                        string expression = MathMarkup.ToExpression(mathMl);
                        if (string.IsNullOrWhiteSpace(expression) || expression.Contains('?')) continue;
                        return (result with
                        {
                            Expression = expression,
                            MathML = mathMl,
                            Candidates = new[] { expression }.Concat(result.Candidates).Distinct().Take(6).ToArray(),
                        }, true);
                    }
                    catch (FormatException) { }
                }
                return (result, false);
            }, _lifetime.Token);
            if (_disposed || _version != version) return;
            _recognizedStrokeIds = strokes.Select(stroke => stroke.Id).ToArray();
            _lastResult = builtIn;
            UpdatePreview(builtIn);

            // Windows recognizes linear text. Keep two-dimensional layout and manual corrections in the local engine.
            if (fromModel || overridesSnapshot.Count > 0 || !IsLinear(builtIn)) return;
            TryInitializeWindowsRecognizer();
            if (_windowsRecognizer is not null)
            {
                var recognizer = _windowsRecognizer;
                InkStrokeContainer container = null;
                try
                {
                    container = new InkStrokeContainer();
                    var builder = new InkStrokeBuilder();
                    foreach (var stroke in inkStrokes)
                    {
                        var points = stroke.Points.Select(point => new Windows.Foundation.Point(point.X, point.Y)).ToList();
                        if (points.Count == 1) points.Add(new(points[0].X + .1, points[0].Y));
                        if (points.Count > 1) container.AddStroke(builder.CreateStroke(points));
                    }
                    var winResults = await recognizer.RecognizeAsync(container, InkRecognitionTarget.All);
                    if (!_disposed && _version == version && winResults.Count > 0)
                    {
                        string winText = NormalizeCandidate(string.Concat(winResults.OrderBy(item => item.BoundingRect.X)
                            .Select(item => item.GetTextCandidates().FirstOrDefault() ?? "")));
                        if (IsUsefulWindowsCandidate(winText, builtIn) && !builtIn.Candidates.Contains(winText))
                        {
                            var candidates = new List<string>(builtIn.Candidates);
                            candidates.Insert(Math.Min(candidates.Count, 1), winText);
                            _lastResult = builtIn with { Candidates = candidates.Take(6).ToArray() };
                            UpdateCandidates(_lastResult);
                        }
                    }
                }
                catch (Exception) { /* Built-in engine already succeeded; ignore OS recognizer errors. */ }
                finally
                {
                    // The non-agile stroke container stays alive until the native operation completes on this apartment.
                    GC.KeepAlive(container);
                    GC.KeepAlive(recognizer);
                }
            }

        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!_disposed) _status.Text = Loc.T("modules.geometry.handwriting.recognitionError") + ex.GetBaseException().Message;
        }
        finally
        {
            _busy = false;
            if (!_disposed)
            {
                _recognize.IsEnabled = true;
                if (_version != version && !_autoRecognize.IsRunning) QueueRecognition();
            }
        }
    }

    private void UpdatePreview(MathInkRecognitionResult result)
    {
        bool valid = !string.IsNullOrWhiteSpace(result.Expression) && !result.Expression.Contains('?');
        _insertButton.IsEnabled = valid;
        _expressionBadge.Text = valid ? result.Expression : "";
        if (valid && !string.IsNullOrEmpty(result.MathML))
        {
            _liveMath.SetMathML(result.MathML);
            _liveMath.Visibility = Visibility.Visible;
        }
        else
        {
            _liveMath.Visibility = valid && _liveMath.SetExpression(result.Expression) ? Visibility.Visible : Visibility.Collapsed;
        }

        UpdateCandidates(result);
        _status.Text = valid
            ? Loc.T("modules.geometry.handwriting.recognized", result.Symbols.Count)
            : Loc.T("modules.geometry.handwriting.unrecognized");
    }

    private void UpdateCandidates(MathInkRecognitionResult result)
    {
        _candidates.Children.Clear();
        foreach (string candidate in result.Candidates.Take(6))
        {
            string value = candidate;
            var btn = new Button
            {
                Content = value,
                MinHeight = 36,
                MinWidth = 56,
                Padding = new Thickness(10, 4, 10, 4),
                FontFamily = new FontFamily("Cambria Math"),
                FontSize = 15,
                AllowFocusOnInteraction = false,
                IsEnabled = !value.Contains('?'),
            };
            btn.Click += (_, _) =>
            {
                _insertButton.IsEnabled = true;
                _expressionBadge.Text = value;
                _liveMath.Visibility = _liveMath.SetExpression(value) ? Visibility.Visible : Visibility.Collapsed;
                InsertFormula(value, value == result.Expression ? result.MathML : _liveMath.MathML);
            };
            _candidates.Children.Add(btn);
        }
    }

    private void OnCorrectionSelectionChanged()
    {
        if (_mode != PadMode.Correct || _controller.IsRegionSelecting || _controller.Selection.Count == 0) return;

        var selected = _controller.Selection.Select(stroke => stroke.Id).ToHashSet();
        _controller.ClearSelection();
        if (_lastResult is null)
        {
            _status.Text = Loc.T("modules.geometry.handwriting.waitingForResult");
            return;
        }

        var matches = _lastResult.Symbols.Where(symbol =>
            symbol.StrokeIds.Any(index => selected.Contains(_recognizedStrokeIds[index]))).ToArray();
        if (matches.Length != 1)
        {
            _status.Text = Loc.T("modules.geometry.handwriting.selectSymbol");
            return;
        }

        var symbol = matches[0];
        var position = Vector2.Transform(new((float)symbol.Bounds.Right, (float)symbol.Bounds.Bottom), _controller.ViewTransform);
        ShowCorrectionMenu(symbol, new Windows.Foundation.Point(position.X, position.Y));
    }

    private void ShowCorrectionMenu(RecognizedSymbol symbol, Windows.Foundation.Point position)
    {
        var flyout = new MenuFlyout();
        var options = new[] { symbol.Symbol }.Concat(symbol.Alternatives)
            .Where(option => option != "?")
            .Distinct()
            .Take(6);
        foreach (string option in options)
            flyout.Items.Add(CorrectionOption(option));
        var digits = new MenuFlyoutSubItem { Text = Loc.T("modules.geometry.handwriting.categoryNumbers") };
        foreach (char digit in "0123456789") digits.Items.Add(CorrectionOption(digit.ToString()));
        flyout.Items.Add(digits);
        var operators = new MenuFlyoutSubItem { Text = Loc.T("modules.geometry.handwriting.categoryOperators") };
        foreach (char sign in "+-×÷=≠<>≤≥.,·√()[]") operators.Items.Add(CorrectionOption(sign.ToString()));
        flyout.Items.Add(operators);
        var letters = new MenuFlyoutSubItem { Text = Loc.T("modules.geometry.handwriting.categoryVariables") };
        foreach (char letter in "xyzabctnABCπθαβ") letters.Items.Add(CorrectionOption(letter.ToString()));
        flyout.Items.Add(letters);
        flyout.ShowAt(_surface, new FlyoutShowOptions { Position = position });

        MenuFlyoutItem CorrectionOption(string chosen)
        {
            var item = new MenuFlyoutItem { Text = chosen };
            item.Click += async (_, _) =>
            {
                if (_lastResult?.Symbols.Contains(symbol) != true || symbol.StrokeIds.Count == 0) return;
                var ids = symbol.StrokeIds.Select(index => _recognizedStrokeIds[index]).ToArray();
                _symbolOverrides[ids[0]] = (ids, chosen);
                InvalidateRecognition();
                if (!_busy) await RecognizeAsync();
            };
            return item;
        }
    }

    internal void InsertCurrentFormula()
    {
        string expression = _expressionBadge.Text;
        if (!_insertButton.IsEnabled || string.IsNullOrWhiteSpace(expression)) return;
        InsertFormula(expression, expression == _lastResult?.Expression ? _lastResult.MathML : _liveMath.MathML);
    }

    private void InsertFormula(string expression, string mathMl)
    {
        CandidateChosen?.Invoke(expression);
        FormulaInserted?.Invoke(expression, mathMl);
        AnnotationInserted?.Invoke(expression, null, null);
    }

    private static string NormalizeCandidate(string value)
        => string.Concat(value.Replace("²", "^2").Replace("³", "^3").Normalize(NormalizationForm.FormKC)
            .Where(character => !char.IsWhiteSpace(character)))
            .Replace("×", "*").Replace("·", "*").Replace("÷", "/").Replace("−", "-");

    private static bool IsLinear(MathInkRecognitionResult result)
        => result.Symbols.Count >= 2 && result.Expression.IndexOfAny(['^', '_']) < 0
            && result.Symbols.All(symbol => symbol.Symbol != "√")
            && result.MathML?.Contains("<mfrac>", StringComparison.Ordinal) != true;

    private static bool IsUsefulWindowsCandidate(string candidate, MathInkRecognitionResult result)
    {
        if (candidate.Length < 2 || Math.Abs(candidate.Length - result.Symbols.Count) > 2
            || candidate.Any(c => !char.IsAsciiLetterOrDigit(c) && !"+-*/=.,()[]<>!".Contains(c))) return false;
        const string operators = "+-*/=.,()[]<>!";
        if (!result.Expression.Where(operators.Contains).SequenceEqual(candidate.Where(operators.Contains))) return false;
        try { return MathMarkup.ToMathML(candidate) is not null; }
        catch (FormatException) { return false; }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _autoRecognize.Stop();
        _lifetime.Cancel();
        _controller.Document.Changed -= OnDocumentChanged;
        _controller.SelectionChanged -= OnCorrectionSelectionChanged;
        _surface.Dispose();
        _controller.Dispose();
        _windowsRecognizer = null;
    }
}
