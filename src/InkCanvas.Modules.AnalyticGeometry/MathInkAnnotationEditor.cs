using InkCanvas.AnalyticGeometry.Algebra;
using InkCanvas.Core.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace InkCanvas.Modules.AnalyticGeometry;

internal sealed class MathInkAnnotationEditor
{
    private readonly MathFormulaEditor _formula = new(Loc.T("modules.geometry.annotationEditor.inputFormula"), Loc.T("modules.geometry.annotationEditor.manualLabel"));
    private readonly FormulaKeyboard _keyboard = new();
    private readonly TextBox _source = new()
    {
        IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
        MaxHeight = 120, FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas"),
    };
    private MathFormulaView _preview;
    private readonly Expander _mathMl = new()
    {
        Header = "MathML", HorizontalAlignment = HorizontalAlignment.Stretch,
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
    };
    private string _recognizedLatex, _recognizedMathMl;
    private bool _sourceRefreshQueued;

    public FrameworkElement View { get; }

    public MathInkAnnotationEditor()
    {
        var keyboard = new Expander
        {
            Header = Loc.T("modules.geometry.annotationEditor.mathKeyboard"), Content = _keyboard,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        _keyboard.KeyPressed += _formula.EnterKey;
        _formula.Submitted += () => keyboard.IsExpanded = false;
        _mathMl.Content = _source;
        _mathMl.Expanding += (_, _) => RefreshSource();
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(new TextBlock { Text = Loc.T("modules.geometry.annotationEditor.manualLabelShort") });
        panel.Children.Add(_formula);
        if (!_formula.UsesRichEdit)
        {
            _preview = new MathFormulaView(compact: true) { Visibility = Visibility.Collapsed };
            panel.Children.Add(_preview);
            _formula.TextEdited += RefreshFallbackPreview;
        }
        _formula.TextEdited += QueueSourceRefresh;
        panel.Children.Add(keyboard);
        panel.Children.Add(_mathMl);
        View = panel;
    }

    public void SetFormula(string expression, string mathMl = null, string latex = null)
    {
        _formula.SetExpression(expression, mathMl);
        _recognizedMathMl = CurrentMathMl();
        _recognizedLatex = latex;
        RefreshFallbackPreview();
        if (_mathMl.IsExpanded) RefreshSource();
        _formula.FocusInput();
    }

    public (string Latex, string MathMl) GetAnnotation()
    {
        string mathMl = CurrentMathMl();
        if (string.IsNullOrWhiteSpace(mathMl) || mathMl.Contains('□')) return default;
        string latex = mathMl == _recognizedMathMl && _recognizedLatex is not null
            ? _recognizedLatex : HandwritingLabel.ToLatex(_formula.Text, mathMl);
        return (latex?.Trim(), mathMl);
    }

    private string CurrentMathMl()
    {
        if (_formula.MathML is { } markup) return markup;
        if (_formula.UsesRichEdit || string.IsNullOrWhiteSpace(_formula.Text)) return null;
        try { return MathMarkup.ToMathML(_formula.Text); }
        catch (FormatException) { return null; }
    }

    private void RefreshFallbackPreview()
    {
        if (_preview is not null)
            _preview.Visibility = _preview.SetExpression(_formula.Text) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RefreshSource() => _source.Text = CurrentMathMl() ?? "";

    private void QueueSourceRefresh()
    {
        if (!_mathMl.IsExpanded || _sourceRefreshQueued) return;
        _sourceRefreshQueued = View.DispatcherQueue.TryEnqueue(() =>
        {
            _sourceRefreshQueued = false;
            RefreshSource();
        });
    }
}
