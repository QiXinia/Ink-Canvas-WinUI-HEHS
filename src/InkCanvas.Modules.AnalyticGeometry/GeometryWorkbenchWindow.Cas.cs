using InkCanvas.AnalyticGeometry.Algebra;
using InkCanvas.AnalyticGeometry.Construction;
using InkCanvas.Controls.Controls;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;

namespace InkCanvas.Modules.AnalyticGeometry;

public sealed partial class GeometryWorkbenchWindow
{
    private readonly DispatcherQueueTimer _casRefresh;
    private CancellationTokenSource _casCalculation;
    private ConstructionSnapshot _displayedCasState;
    private ConstructionEvaluation _displayedCasContext;
    private List<CasWorksheetRow> _editingCasRows;
    private int _editingCasRow = -1;
    private bool _casBusy;

    private bool CasVisible => !_closed && !_sidebarCollapsed && _sidebarTabs?.SelectedIndex == 2;

    private Grid BuildCasPanel()
    {
        var panel = new Grid { RowSpacing = 4 };
        panel.RowDefinitions.Add(new() { Height = GridLength.Auto });
        panel.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        var operations = new MenuFlyout();
        var calculate = new TouchIconButton { Label = "CAS 运算", MinHeight = 40, Flyout = operations, Margin = new Thickness(8, 0, 8, 0) };
        panel.Children.Add(calculate);
        foreach (var (label, command) in new (string, string)[]
        {
            ("精确计算", ""), ("数值近似", "Numeric"), ("化简", "Simplify"),
            ("展开", "Expand"), ("因式分解", "Factor"), ("求导", "Derivative"),
            ("积分", "Integral"), ("解方程", "Solve"), ("数值求解", "NSolve"), ("复数求解", "CSolve"),
        })
        {
            var action = new MenuFlyoutItem { Text = label, MinHeight = 38 };
            action.Click += async (_, _) => await CalculateCasAsync(command);
            operations.Items.Add(action);
        }
        var scroller = new ScrollViewer { Content = _casHistory, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Grid.SetRow(scroller, 1);
        panel.Children.Add(scroller);
        return panel;
    }

    private void ScheduleCasRefresh()
    {
        if (CasVisible && !_casBusy && !_casRefresh.IsRunning) _casRefresh.Start();
    }

    private async Task RefreshCasWorksheetAsync()
    {
        if (!CasVisible || _casBusy || _closed) return;
        var snapshot = Document.State;
        if (snapshot.CasRows.Count == 0)
        {
            ShowEmptyCasWorksheet();
            return;
        }
        if (_renderedRevision != Document.EvaluationRevision) return;
        var context = Evaluation;
        if (ReferenceEquals(snapshot.CasRows, _displayedCasState?.CasRows) && ReferenceEquals(context, _displayedCasContext)
            && (ReferenceEquals(snapshot.Objects, _displayedCasState.Objects) || !snapshot.CasRows.Any(row => row.SharedObjectId.HasValue))) return;
        _casCalculation?.Cancel();
        using var request = NewCasCalculation();
        try
        {
            var results = await Task.Run(() => CasWorksheet.Evaluate(snapshot, context, request.Token), request.Token);
            if (!CasVisible || request.IsCancellationRequested || !ReferenceEquals(Evaluation, context)
                || !ReferenceEquals(Document.State.CasRows, snapshot.CasRows) || !ReferenceEquals(Document.State.Objects, snapshot.Objects)) return;
            RenderCasWorksheet(snapshot.CasRows, context, results);
        }
        catch (OperationCanceledException) { }
        finally { if (ReferenceEquals(request, _casCalculation)) _casCalculation = null; }
    }

    public async Task CalculateCasAsync(string command = "")
    {
        if (_casBusy || string.IsNullOrWhiteSpace(_input.Text)) return;
        _casBusy = true;
        string input = _input.Text;
        _casRefresh.Stop();
        _casCalculation?.Cancel();
        using var request = NewCasCalculation();
        try
        {
            if (_renderedRevision != Document.EvaluationRevision) await CalculateAsync();
            var snapshot = Document.State;
            var evaluation = _renderedRevision == Document.EvaluationRevision ? Evaluation : null;
            int index = ReferenceEquals(_editingCasRows, snapshot.CasRows) ? _editingCasRow : snapshot.CasRows.Count;
            if (index >= CasWorksheet.MaximumRows) throw new FormatException("CAS 工作表最多 100 行。");
            var (rows, results) = await Task.Run(() =>
            {
                bool text = index < snapshot.CasRows.Count && snapshot.CasRows[index].IsText;
                var previous = !text && input.Contains('#') ? CasWorksheet.Evaluate(snapshot, evaluation, request.Token) : [];
                var row = text ? new CasWorksheetRow(input.Trim(), IsText: true) : CasWorksheet.Prepare(input, index, previous, command);
                var rows = snapshot.CasRows.ToList();
                if (index == rows.Count) rows.Add(row);
                else rows[index] = row with { SharedObjectId = rows[index].SharedObjectId, IsText = rows[index].IsText };
                return (rows, CasWorksheet.Evaluate(snapshot with { CasRows = rows }, evaluation, request.Token, useSharedValues: false));
            }, request.Token);
            if (_closed || request.IsCancellationRequested) return;
            if (!ReferenceEquals(snapshot.Objects, Document.State.Objects) || !ReferenceEquals(snapshot.Tools, Document.State.Tools)
                || !ReferenceEquals(snapshot.CasRows, Document.State.CasRows))
            {
                SetStatus("构造在计算期间发生变化，请重新计算此行。");
                return;
            }
            Document.SetCasRows(rows);
            _editingCasRows = null;
            _editingCasRow = -1;
            LastCasResult = results[index].Result;
            if (_renderedRevision == Document.EvaluationRevision)
                RenderCasWorksheet(Document.State.CasRows, evaluation, results);
            SetStatus(results[index].Error ?? (LastCasResult?.Evaluated == false ? "结果保留未求出的符号运算。" : "CAS 行已更新。"));
        }
        catch (OperationCanceledException) { SetStatus("符号计算已取消或超时。"); }
        catch (Exception error) { SetStatus(error.GetBaseException().Message); }
        finally
        {
            if (ReferenceEquals(request, _casCalculation)) _casCalculation = null;
            _casBusy = false;
            ScheduleCasRefresh();
        }
    }

    private CancellationTokenSource NewCasCalculation()
    {
        var request = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        request.CancelAfter(TimeSpan.FromSeconds(8));
        return _casCalculation = request;
    }

    private void ShowEmptyCasWorksheet()
    {
        _displayedCasState = Document.State;
        _displayedCasContext = null;
        _casHistory.Children.Clear();
        _casHistory.Children.Add(new TextBlock
        {
            Text = "在输入栏按 Enter 计算。$ 引用上一行，# 复制上一行的结果。",
            TextWrapping = TextWrapping.Wrap, Opacity = .72,
        });
    }

    private void RenderCasWorksheet(List<CasWorksheetRow> rows, ConstructionEvaluation context, CasWorksheetResult[] results)
    {
        _displayedCasState = Document.State;
        _displayedCasContext = context;
        _casHistory.Children.Clear();
        var sharedObjects = Document.State.Objects.ToDictionary(item => item.Id);
        var add = new TouchIconButton { Label = "新增 CAS 行", MinHeight = 40 };
        add.Click += (_, _) => Guard(() => InsertRow(rows.Count));
        _casHistory.Children.Add(add);
        for (int index = 0; index < rows.Count; index++)
        {
            int rowNumber = index;
            var row = rows[index];
            var output = results[index];
            var panel = new StackPanel { Spacing = 6 };
            var header = new Grid { ColumnSpacing = 6 };
            header.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            var menu = new MenuFlyout();
            var actions = new TouchIconButton { Label = "⋯", MinHeight = 38, MinWidth = 38, Flyout = menu };
            AutomationProperties.SetName(actions, $"CAS 第 {index + 1} 行操作");
            var title = new TextBlock { Text = $"{index + 1}    {row.Input}", TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center };
            header.Children.Add(title);
            Grid.SetColumn(actions, 1);
            header.Children.Add(actions);
            panel.Children.Add(header);
            title.DoubleTapped += (_, _) => BeginCasRowEdit(rows, rowNumber);
            MenuAction("编辑此行", () => BeginCasRowEdit(rows, rowNumber));
            MenuAction("在上方插入行", () => InsertRow(rowNumber));
            MenuAction("在下方插入行", () => InsertRow(rowNumber + 1));
            MenuAction(row.IsText ? "转为公式" : "转为注释", () =>
            {
                if (!CanEditRows()) return;
                var updated = rows.ToList();
                updated[rowNumber] = row with { IsText = !row.IsText };
                Document.SetCasRows(updated);
            });
            MenuAction("删除此行", () =>
            {
                if (CanEditRows())
                    Document.SetCasRows(CasWorksheet.Remove(rows, rowNumber));
            });
            if (row.SharedObjectId is Guid id && sharedObjects.GetValueOrDefault(id) is { } shared)
            {
                var visibility = new ToggleButton
                {
                    Content = "显示在图形区", IsChecked = shared.Visible, MinHeight = 40,
                };
                AutomationProperties.SetName(visibility, $"在图形区显示 {shared.Label}");
                visibility.Click += (_, _) => Guard(() =>
                    Document.Update(shared.Label, item => item with { Visible = visibility.IsChecked == true }));
                panel.Children.Add(visibility);
            }
            if (output.Result is { } result)
            {
                MenuAction("结果送入输入栏", () =>
                {
                    _editingCasRows = null;
                    _input.Text = result.Exact;
                    _input.FocusInput();
                });
                MenuAction("复制 LaTeX", () =>
                {
                    var data = new DataPackage();
                    data.SetText(result.Latex);
                    Clipboard.SetContent(data);
                });
                if (!row.HideOutput)
                {
                    var formatted = new MathFormulaView();
                    if (formatted.SetExpression(result.Exact)) panel.Children.Add(formatted);
                    panel.Children.Add(new TextBox
                    {
                        Text = result.Exact, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
                        FontFamily = new FontFamily("Cambria Math"), FontSize = 18,
                    });
                    if (result.Numeric.Length > 0 && result.Numeric != result.Exact)
                        panel.Children.Add(new TextBlock { Text = result.Numeric, TextWrapping = TextWrapping.Wrap, Opacity = .72 });
                }
            }
            else if (output.Error is { Length: > 0 })
                panel.Children.Add(new TextBlock { Text = output.Error, TextWrapping = TextWrapping.Wrap, Opacity = .72 });
            var card = new Border
            {
                Child = panel, Padding = new Thickness(10), BorderThickness = new Thickness(1),
                BorderBrush = ThemeBrushes.Resolve(_root, "IcStrokeBrush"), CornerRadius = new CornerRadius(8), ContextFlyout = menu,
            };
            _casHistory.Children.Add(card);

            void MenuAction(string text, Action run)
            {
                var item = new MenuFlyoutItem { Text = text };
                item.Click += (_, _) => Guard(run);
                menu.Items.Add(item);
            }
        }

        bool CanEditRows() => ReferenceEquals(rows, Document.State.CasRows) && !_casBusy;
        void InsertRow(int index)
        {
            if (!CanEditRows()) return;
            Document.SetCasRows(CasWorksheet.Insert(rows, index));
            BeginCasRowEdit(Document.State.CasRows, index);
        }
    }

    private void BeginCasRowEdit(List<CasWorksheetRow> rows, int index)
    {
        if (!ReferenceEquals(rows, Document.State.CasRows) || _casBusy) return;
        _editingCasRow = index;
        _editingCasRows = rows;
        var row = rows[index];
        _input.Text = row.Input + (row.HideOutput ? ";" : "");
        _input.FocusInput();
        SetStatus($"正在编辑 CAS 第 {index + 1} 行。");
    }
}
