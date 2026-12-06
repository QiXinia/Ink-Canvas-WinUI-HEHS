using System.Text.RegularExpressions;
using InkCanvas.AnalyticGeometry.Construction;
using InkCanvas.Core.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.System;

namespace InkCanvas.Modules.AnalyticGeometry;

public sealed partial class GeometryWorkbenchWindow
{
    private static readonly Regex CommandPrefix = new(@"(?:^|[=(,;{+\-*/]\s*)([A-Za-z][A-Za-z0-9]{1,39})$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static (string Command, string Hint, int Arguments)[] CommonCommands =>
    [
        ("Point", Loc.T("modules.geometry.completion.hintPoint"), 2), ("Midpoint", Loc.T("modules.geometry.completion.hintMidpoint"), 2), ("Line", Loc.T("modules.geometry.completion.hintLine"), 2),
        ("Segment", Loc.T("modules.geometry.completion.hintSegment"), 2), ("Circle", Loc.T("modules.geometry.completion.hintCircle"), 2), ("Incircle", Loc.T("modules.geometry.completion.hintIncircle"), 3),
        ("Intersect", Loc.T("modules.geometry.completion.hintIntersect"), 2), ("Tangent", Loc.T("modules.geometry.completion.hintTangent"), 2),
        ("IntersectPath", Loc.T("modules.geometry.completion.hintIntersectPath"), 2), ("Union", Loc.T("modules.geometry.completion.hintUnion"), 2),
        ("Difference", Loc.T("modules.geometry.completion.hintDifference"), 2),
        ("ApplyMatrix", Loc.T("modules.geometry.completion.hintApplyMatrix"), 2), ("Shear", Loc.T("modules.geometry.completion.hintShear"), 3),
        ("TriangleCenter", Loc.T("modules.geometry.completion.hintTriangleCenter"), 4), ("Trilinear", Loc.T("modules.geometry.completion.hintTrilinear"), 6),
        ("ConvexHull", Loc.T("modules.geometry.completion.hintPointList"), 1), ("MinimumSpanningTree", Loc.T("modules.geometry.completion.hintPointList"), 1),
        ("DelaunayTriangulation", Loc.T("modules.geometry.completion.hintPointList"), 1), ("Voronoi", Loc.T("modules.geometry.completion.hintPointList"), 1), ("TravelingSalesman", Loc.T("modules.geometry.completion.hintPointList"), 1),
        ("ShortestDistance", Loc.T("modules.geometry.completion.hintShortestDistance"), 4),
        ("Intersection", Loc.T("modules.geometry.completion.hintTwoLists"), 2), ("Normalize", Loc.T("modules.geometry.completion.hintNormalize"), 1),
        ("Polygon", Loc.T("modules.geometry.completion.hintPolygon"), 3), ("ClosestPoint", Loc.T("modules.geometry.completion.hintClosestPoint"), 2),
        ("Derivative", Loc.T("modules.geometry.completion.hintFunction"), 1), ("Integral", Loc.T("modules.geometry.completion.hintIntegral"), 3),
        ("LeftSum", Loc.T("modules.geometry.completion.hintSumInterval"), 4), ("UpperSum", Loc.T("modules.geometry.completion.hintSumInterval"), 4),
        ("LowerSum", Loc.T("modules.geometry.completion.hintSumInterval"), 4), ("TrapezoidalSum", Loc.T("modules.geometry.completion.hintTrapezoidSum"), 4),
        ("RectangleSum", Loc.T("modules.geometry.completion.hintRectangleSum"), 5),
        ("Spline", Loc.T("modules.geometry.completion.hintPointList"), 1), ("ImplicitDerivative", Loc.T("modules.geometry.completion.hintImplicit"), 1),
        ("Locus", Loc.T("modules.geometry.completion.hintLocus"), 2), ("LocusEquation", Loc.T("modules.geometry.completion.hintLocusEquation"), 2),
        ("Relation", Loc.T("modules.geometry.completion.hintRelation"), 2), ("Prove", Loc.T("modules.geometry.completion.hintProposition"), 1), ("ProveDetails", Loc.T("modules.geometry.completion.hintProposition"), 1),
        ("FitPoly", Loc.T("modules.geometry.completion.hintFitPoly"), 2), ("Histogram", Loc.T("modules.geometry.completion.hintHistogram"), 3),
        ("TTest", Loc.T("modules.geometry.completion.hintTTest"), 3), ("ChiSquaredTest", Loc.T("modules.geometry.completion.hintChiSquared"), 1),
        ("Sum", Loc.T("modules.geometry.completion.hintNumericList"), 1), ("Mean", Loc.T("modules.geometry.completion.hintNumericList"), 1), ("CellRange", Loc.T("modules.geometry.completion.hintCellRange"), 2),
        ("Cell", Loc.T("modules.geometry.completion.hintCell"), 2), ("ColumnName", Loc.T("modules.geometry.completion.hintCellAddress"), 1),
        ("FillCells", Loc.T("modules.geometry.completion.hintFillCells"), 2), ("FillRow", Loc.T("modules.geometry.completion.hintFillRow"), 2), ("FillColumn", Loc.T("modules.geometry.completion.hintFillColumn"), 2),
        ("FunctionPoints", Loc.T("modules.geometry.completion.hintFunctionPoints"), 4),
        ("CharacteristicPolynomial", Loc.T("modules.geometry.completion.hintSquareMatrix"), 1), ("MinimalPolynomial", Loc.T("modules.geometry.completion.hintRationalSquareMatrix"), 1),
        ("Eigenvalues", Loc.T("modules.geometry.completion.hintSquareMatrix"), 1), ("Eigenvectors", Loc.T("modules.geometry.completion.hintNumericSquareMatrix"), 1),
        ("LUDecomposition", Loc.T("modules.geometry.completion.hintRealSquareMatrix"), 1), ("QRDecomposition", Loc.T("modules.geometry.completion.hintRealMatrix"), 1), ("SVD", Loc.T("modules.geometry.completion.hintRealMatrix"), 1),
        ("GroebnerLex", Loc.T("modules.geometry.completion.hintPolynomialList"), 1), ("GroebnerLexDeg", Loc.T("modules.geometry.completion.hintPolynomialList"), 1),
        ("GroebnerDegRevLex", Loc.T("modules.geometry.completion.hintPolynomialList"), 1),
        ("Sequence", Loc.T("modules.geometry.completion.hintSequence"), 5),
        ("DefineTool", Loc.T("modules.geometry.completion.hintDefineTool"), 3),
        ("Solve", Loc.T("modules.geometry.completion.hintEquation"), 2), ("Factor", Loc.T("modules.geometry.completion.hintPolynomial"), 1),
        ("Normal", Loc.T("modules.geometry.completion.hintDistribution"), 4),
        ("BinomialDist", Loc.T("modules.geometry.completion.hintBinomial"), 4),
        ("InverseNormal", Loc.T("modules.geometry.completion.hintInverseNormal"), 3),
    ];
    private Flyout _completionFlyout;
    private StackPanel _completionRows;
    private DispatcherTimer _completionRefresh;
    private (string Command, string Hint, int Arguments)[] _completionResults = [];
    private int _completionIndex, _completionStart;

    private void BindCommandCompletion()
    {
        _completionRefresh = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(85) };
        _completionRefresh.Tick += (_, _) => { _completionRefresh.Stop(); RefreshCompletion(); };
        _input.TextEdited += () =>
        {
            _completionRefresh.Stop();
            _completionRefresh.Start();
        };
        _input.LostFocus += (_, _) => CloseCompletion();
        _input.HandleCompletionKey = key =>
        {
            if (_completionFlyout?.IsOpen != true || _completionResults.Length == 0) return false;
            if (key == VirtualKey.Escape) { CloseCompletion(); return true; }
            if (key == VirtualKey.Tab) { ApplyCompletion(_completionIndex); return true; }
            if (key is not (VirtualKey.Down or VirtualKey.Up)) return false;
            _completionIndex = (_completionIndex + (key == VirtualKey.Down ? 1 : _completionResults.Length - 1)) % _completionResults.Length;
            ShowCompletionSelection();
            return true;
        };
    }

    private void RefreshCompletion()
    {
        if (_closed || _input.XamlRoot is null || !_input.IsCaretAtEnd || !InputHasFocus())
        { CloseCompletion(); return; }
        var prefix = CommandPrefix.Match(_input.Text);
        if (!prefix.Success) { CloseCompletion(); return; }
        string typed = prefix.Groups[1].Value;
        var common = DrawingTools.Skip(1).Where(tool => tool.Command != AttachDetachTool && tool.Command.Length > 0)
            .Select(tool => (Command: tool.Command, Hint: tool.Name, Arguments: Math.Clamp(tool.Recipes.FirstOrDefault()?.Picks.Length ?? tool.MinimumPoints, 1, 8)));
        var distributions = ProbabilityDistribution.Definitions.Select(definition =>
            (Command: definition.Command, Hint: definition.Label, Arguments: definition.Parameters.Length + (definition.Discrete ? 1 : 2)));
        var custom = Document.State.Tools.Select(tool => (Command: tool.Name, Hint: Loc.T("modules.geometry.completion.customTool"), Arguments: tool.Inputs.Length));
        var candidates = CommonCommands.Concat(custom).Concat(common).Concat(distributions)
            .DistinctBy(item => item.Command, StringComparer.OrdinalIgnoreCase)
            .Where(item => item.Command.StartsWith(typed, StringComparison.OrdinalIgnoreCase)).Take(5).ToArray();
        if (candidates.Length == 0) { CloseCompletion(); return; }
        if (_completionFlyout is null)
        {
            _completionRows = new StackPanel { Spacing = 3, MinWidth = 240, MaxWidth = 380 };
            AutomationProperties.SetName(_completionRows, Loc.T("modules.geometry.completion.candidatesName"));
            _completionFlyout = new Flyout { Content = _completionRows, Placement = FlyoutPlacementMode.TopEdgeAlignedLeft,
                ShowMode = FlyoutShowMode.Transient };
        }
        _completionResults = candidates;
        _completionIndex = 0;
        _completionStart = prefix.Groups[1].Index;
        _completionRows.Children.Clear();
        foreach (var (candidate, index) in candidates.Select((value, index) => (value, index)))
        {
            int choice = index;
            var button = new Button { MinHeight = 44, AllowFocusOnInteraction = false, HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Content = new StackPanel { Children = {
                    new TextBlock { Text = candidate.Command },
                    new TextBlock { Text = candidate.Hint, FontSize = 11, Opacity = .75, TextWrapping = TextWrapping.Wrap },
                } } };
            AutomationProperties.SetName(button, Loc.T("modules.geometry.completion.commandName", candidate.Command));
            button.Click += (_, _) => ApplyCompletion(choice);
            _completionRows.Children.Add(button);
        }
        ShowCompletionSelection();
        if (!_completionFlyout.IsOpen) _completionFlyout.ShowAt(_input);
    }

    private bool InputHasFocus()
    {
        var focus = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(_input.XamlRoot) as DependencyObject;
        while (focus is not null)
        {
            if (ReferenceEquals(focus, _input)) return true;
            focus = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(focus);
        }
        return false;
    }

    private void ShowCompletionSelection()
    {
        for (int index = 0; index < _completionRows.Children.Count; index++)
        {
            var button = (Button)_completionRows.Children[index];
            button.Background = index == _completionIndex ? InkCanvas.Controls.Controls.ThemeBrushes.Resolve(_root, "IcStrokeBrush") : null;
        }
    }

    private void ApplyCompletion(int index)
    {
        string input = _input.Text;
        if (index >= _completionResults.Length || _completionStart >= input.Length) { CloseCompletion(); return; }
        var command = _completionResults[index];
        if (!command.Command.StartsWith(input[_completionStart..], StringComparison.OrdinalIgnoreCase)) { CloseCompletion(); return; }
        CloseCompletion();
        _input.ApplyCompletion(input[.._completionStart] + command.Command + "(" + string.Join(',', Enumerable.Repeat("□", command.Arguments)) + ")");
    }

    private void CloseCompletion()
    {
        _completionRefresh?.Stop();
        _completionFlyout?.Hide();
        _completionResults = [];
    }
}
