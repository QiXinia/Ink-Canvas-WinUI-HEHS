using InkCanvas.AnalyticGeometry.Construction;
using InkCanvas.Core.Localization;
using InkCanvas.Controls.Theming;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace InkCanvas.Modules.AnalyticGeometry;

public sealed partial class GeometryWorkbenchWindow
{
    private async Task ShowRelationAsync(ConstructionView.ObjectPick a, ConstructionView.ObjectPick b)
    {
        await CalculateAsync();
        if (_closed || Evaluation is null || _renderedRevision != Document.EvaluationRevision || _root.XamlRoot is null) return;
        var state = Document.State;
        var evaluation = Evaluation;
        string first = a.Reference, second = b.Reference;
        var result = ConstructionKernel.EvaluateExpression(state, evaluation, $"Relation({first},{second})", _lifetime.Token);
        bool Linear(GeometryValue value) => value.Kind is GeometryKind.Line or GeometryKind.Segment or GeometryKind.Ray;
        string[] predicates;
        if (Linear(a.Value) && Linear(b.Value)) predicates = [$"AreParallel({first},{second})", $"ArePerpendicular({first},{second})"];
        else if (a.Value.Kind == GeometryKind.Point && b.Value.Kind == GeometryKind.Point) predicates = [$"AreEqual({first},{second})"];
        else if (a.Value.Kind == GeometryKind.Point) predicates = [$"IsOnPath({first},{second})"];
        else if (b.Value.Kind == GeometryKind.Point) predicates = [$"IsOnPath({second},{first})"];
        else predicates = Linear(a.Value) ? [$"IsTangent({first},{second})"] : [$"IsTangent({second},{first})"];

        string summary = string.Join("\n", result.Items.Select(item => item.Display));
        var details = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        var prove = new Button { Content = Loc.T("modules.geometry.relation.symbolicProof"), MinHeight = 40 };
        var panel = new StackPanel { Spacing = 12, Children =
        {
            new TextBlock { Text = first + "、" + second, TextWrapping = TextWrapping.Wrap },
            new TextBlock { Text = summary, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true },
            prove, details,
        } };
        var dialog = new ContentDialog
        {
            Title = Loc.T("modules.geometry.relation.objectRelation"), Content = new ScrollViewer { Content = panel, MaxHeight = 450 }, CloseButtonText = Loc.T("modules.geometry.relation.close"),
            XamlRoot = _root.XamlRoot, RequestedTheme = _root.ActualTheme,
        };
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        prove.Click += async (_, _) =>
        {
            prove.IsEnabled = false;
            details.Text = Loc.T("modules.geometry.relation.calculatingProof");
            cancellation.CancelAfter(TimeSpan.FromSeconds(8));
            try
            {
                var lines = await Task.Run(() => predicates.Select(predicate =>
                {
                    var proof = ConstructionKernel.EvaluateExpression(state, evaluation, $"ProveDetails({predicate})", cancellation.Token);
                    return predicate + "\n" + (proof.Error ?? proof.Display);
                }).ToArray(), cancellation.Token);
                if (!cancellation.IsCancellationRequested) details.Text = string.Join("\n\n", lines);
            }
            catch (OperationCanceledException) { if (!_closed && details.IsLoaded) details.Text = Loc.T("modules.geometry.relation.proofTimeout"); }
            catch (Exception error) { if (!_closed && details.IsLoaded) details.Text = error.GetBaseException().Message; }
        };
        DispatchEvent("", "OnRelationTool", System.Net.WebUtility.HtmlEncode(summary).Replace("\n", "<br>", StringComparison.Ordinal));
        try
        {
            _toolDialog = dialog;
            LocalizedTypography.Apply(dialog);
            await dialog.ShowAsync();
        }
        finally
        {
            cancellation.Cancel();
            _toolDialog = null;
        }
    }
}

