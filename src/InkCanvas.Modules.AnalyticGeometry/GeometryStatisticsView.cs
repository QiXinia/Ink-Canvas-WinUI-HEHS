using System.Globalization;
using InkCanvas.AnalyticGeometry.Algebra;
using InkCanvas.AnalyticGeometry.Construction;
using InkCanvas.Core.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace InkCanvas.Modules.AnalyticGeometry;

internal sealed class GeometryStatisticsView : UserControl
{
    private sealed record Method(string Name, string Command, string[] Fields, bool Estimate = false, bool Pooled = false,
        bool HasTail = true);
    private static string[] OneMean => [Loc.T("modules.geometry.statistics.sampleMean"), Loc.T("modules.geometry.statistics.standardDeviation"), Loc.T("modules.geometry.statistics.sampleSize")];
    private static string[] TwoMeans => [Loc.T("modules.geometry.statistics.mean1"), Loc.T("modules.geometry.statistics.sd1"), Loc.T("modules.geometry.statistics.sampleSize1"), Loc.T("modules.geometry.statistics.mean2"), Loc.T("modules.geometry.statistics.sd2"), Loc.T("modules.geometry.statistics.sampleSize2")];
    private static string[] TwoProportions => [Loc.T("modules.geometry.statistics.proportion1"), Loc.T("modules.geometry.statistics.sampleSize1"), Loc.T("modules.geometry.statistics.proportion2"), Loc.T("modules.geometry.statistics.sampleSize2")];
    private static Method[] Methods =>
    [
        new(Loc.T("modules.geometry.statistics.oneSampleT"), "TTest", [..OneMean, Loc.T("modules.geometry.statistics.nullMean")]),
        new(Loc.T("modules.geometry.statistics.twoSampleT"), "TTest2", TwoMeans, Pooled: true),
        new(Loc.T("modules.geometry.statistics.pairedT"), "TTestPaired", [Loc.T("modules.geometry.statistics.sampleList1"), Loc.T("modules.geometry.statistics.sampleList2")]),
        new(Loc.T("modules.geometry.statistics.oneSampleZ"), "ZMeanTest", [..OneMean, Loc.T("modules.geometry.statistics.nullMean")]),
        new(Loc.T("modules.geometry.statistics.twoSampleZ"), "ZMean2Test", TwoMeans),
        new(Loc.T("modules.geometry.statistics.oneProportionZ"), "ZProportionTest", [Loc.T("modules.geometry.statistics.sampleProportion"), Loc.T("modules.geometry.statistics.sampleSize"), Loc.T("modules.geometry.statistics.nullProportion")]),
        new(Loc.T("modules.geometry.statistics.twoProportionZ"), "ZProportion2Test", TwoProportions),
        new(Loc.T("modules.geometry.statistics.oneSampleTInterval"), "TMeanEstimate", OneMean, Estimate: true),
        new(Loc.T("modules.geometry.statistics.twoSampleTInterval"), "TMean2Estimate", TwoMeans, Estimate: true, Pooled: true),
        new(Loc.T("modules.geometry.statistics.oneSampleZInterval"), "ZMeanEstimate", OneMean, Estimate: true),
        new(Loc.T("modules.geometry.statistics.twoSampleZInterval"), "ZMean2Estimate", TwoMeans, Estimate: true),
        new(Loc.T("modules.geometry.statistics.oneProportionZInterval"), "ZProportionEstimate", [Loc.T("modules.geometry.statistics.sampleProportion"), Loc.T("modules.geometry.statistics.sampleSize")], Estimate: true),
        new(Loc.T("modules.geometry.statistics.twoProportionZInterval"), "ZProportion2Estimate", TwoProportions, Estimate: true),
        new(Loc.T("modules.geometry.statistics.chiSquareIndependence"), "ChiSquaredTest", [Loc.T("modules.geometry.statistics.observedMatrix")], HasTail: false),
        new(Loc.T("modules.geometry.statistics.chiSquareGoodness"), "ChiSquaredTest", [Loc.T("modules.geometry.statistics.observedList"), Loc.T("modules.geometry.statistics.expectedList")], HasTail: false),
        new(Loc.T("modules.geometry.statistics.anova"), "ANOVA", [Loc.T("modules.geometry.statistics.sampleGroups")], HasTail: false),
    ];

    private readonly ComboBox _method = new() { ItemsSource = Methods, DisplayMemberPath = nameof(Method.Name),
        HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 40 };
    private readonly StackPanel _fields = new() { Spacing = 6 };
    private readonly ComboBox _tail = new() { Header = Loc.T("modules.geometry.statistics.alternative"), ItemsSource = new[] { "≠", "<", ">" }, SelectedIndex = 0, MinHeight = 40 };
    private readonly CheckBox _pooled = new() { Content = Loc.T("modules.geometry.statistics.equalVariance"), MinHeight = 40 };
    private readonly NumberBox _confidence = new() { Header = Loc.T("modules.geometry.statistics.confidenceLevel"), Value = .95, MinHeight = 40 };
    private readonly TextBlock _answer = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _insert = new() { Content = Loc.T("modules.geometry.statistics.insertResult"), MinHeight = 40, IsEnabled = false };
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly Func<string, GeometryValue> _evaluate;
    private string _expression;

    public GeometryStatisticsView(Func<string, GeometryValue> evaluate, Action<string> insert)
    {
        _evaluate = evaluate;
        AutomationProperties.SetName(_method, Loc.T("modules.geometry.statistics.method"));
        AutomationProperties.SetName(_answer, Loc.T("modules.geometry.statistics.result"));
        Content = new ScrollViewer { Content = new StackPanel { Spacing = 8, Children =
            { _method, _fields, _tail, _confidence, _pooled, _answer, _insert } } };
        _method.SelectionChanged += (_, _) => BuildFields();
        _tail.SelectionChanged += (_, _) => Schedule();
        _confidence.ValueChanged += (_, _) => Schedule();
        _pooled.Checked += (_, _) => Schedule();
        _pooled.Unchecked += (_, _) => Schedule();
        _refresh.Tick += (_, _) => { _refresh.Stop(); Calculate(); };
        Unloaded += (_, _) => _refresh.Stop();
        _insert.Click += (_, _) => { if (_expression is not null) insert(_expression); };
        _method.SelectedIndex = 0;
    }

    internal void UpdateValues()
    {
        if (IsLoaded) Schedule();
    }

    private void BuildFields()
    {
        if (_method.SelectedItem is not Method method) return;
        _fields.Children.Clear();
        foreach (string field in method.Fields)
        {
            var box = new TextBox { Header = field, MaxLength = 4096, MinHeight = 40,
                InputScope = field.Contains(Loc.T("modules.geometry.statistics.list")) || field.Contains(Loc.T("modules.geometry.statistics.matrix")) ? null : new InputScope { Names = { new() { NameValue = InputScopeNameValue.Number } } } };
            if (field == Loc.T("modules.geometry.statistics.sampleGroups")) box.PlaceholderText = "{1,2,3}, {3,4,5}";
            else if (field.Contains(Loc.T("modules.geometry.statistics.list"))) box.PlaceholderText = Loc.T("modules.geometry.statistics.listPlaceholder");
            else if (field.Contains(Loc.T("modules.geometry.statistics.matrix"))) box.PlaceholderText = "{{3,4},{5,6}}";
            box.TextChanged += (_, _) => Schedule();
            _fields.Children.Add(box);
        }
        _tail.Visibility = !method.Estimate && method.HasTail ? Visibility.Visible : Visibility.Collapsed;
        _confidence.Visibility = method.Estimate ? Visibility.Visible : Visibility.Collapsed;
        _pooled.Visibility = method.Pooled ? Visibility.Visible : Visibility.Collapsed;
        Schedule();
    }

    private void Schedule()
    {
        _insert.IsEnabled = false;
        _refresh.Stop();
        _refresh.Start();
    }

    private void Calculate()
    {
        _expression = null;
        if (_method.SelectedItem is not Method method) return;
        var arguments = _fields.Children.OfType<TextBox>().Select(box => box.Text.Trim()).ToList();
        if (arguments.Any(string.IsNullOrWhiteSpace))
        {
            _answer.Text = "";
            return;
        }
        if (method.Estimate)
        {
            if (!double.IsFinite(_confidence.Value)) { _answer.Text = Loc.T("modules.geometry.statistics.invalidConfidence"); return; }
            arguments.Add(ComputerAlgebra.Number(_confidence.Value));
        }
        else if (method.HasTail) arguments.Add($"\"{_tail.SelectedItem}\"");
        if (method.Pooled) arguments.Add(_pooled.IsChecked == true ? "true" : "false");
        string expression = method.Command + "(" + string.Join(',', arguments) + ")";
        try
        {
            var result = _evaluate(expression);
            if (result is not { Defined: true, Items.Count: 2 })
            {
                _answer.Text = result?.Error ?? Loc.T("modules.geometry.statistics.waitingRecalc");
                return;
            }
            string first = result.Items[0].Number.ToString("G9", CultureInfo.CurrentCulture);
            string second = result.Items[1].Number.ToString("G9", CultureInfo.CurrentCulture);
            _answer.Text = method.Estimate ? Loc.T("modules.geometry.statistics.intervalResult", first, second) : Loc.T("modules.geometry.statistics.testResult", first, second);
            _expression = expression;
            _insert.IsEnabled = true;
        }
        catch (Exception error) { _answer.Text = error.GetBaseException().Message; }
    }
}
