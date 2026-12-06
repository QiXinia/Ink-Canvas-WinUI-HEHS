using InkCanvas.AnalyticGeometry.Construction;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace InkCanvas.Modules.AnalyticGeometry;

public sealed partial class GeometryWorkbenchWindow
{
    private static string[] AnalysisPanelNames => [Loc.T("modules.geometry.analysisDock.tabTable"), Loc.T("modules.geometry.analysisDock.tabSteps"), Loc.T("modules.geometry.analysisDock.tabProbability"), Loc.T("modules.geometry.analysisDock.tabFunctionTable")];
    private readonly Border[] _analysisSlots = new Border[AnalysisPanelNames.Length];
    private readonly FrameworkElement[] _analysisPanels = new FrameworkElement[AnalysisPanelNames.Length];
    private readonly RowDefinition _analysisRow = new();
    private readonly RowDefinition _analysisDividerRow = new();
    private Grid _analysisLayout;
    private Border _analysisDockBody;
    private ContentControl _analysisDivider;
    private TextBlock _analysisTitle;
    private int _dockedAnalysisIndex = -1;
    private uint? _analysisResizePointer;
    private double _analysisStartHeight;
    private double _analysisStartY;

    private Grid BuildAnalysisDock(FrameworkElement graphics)
    {
        var layout = _analysisLayout = new Grid();
        layout.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(_analysisDividerRow);
        layout.RowDefinitions.Add(_analysisRow);
        layout.Children.Add(graphics);

        _analysisDivider = new ContentControl
        {
            IsTabStop = true, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center,
            Content = new Border
            {
                Height = 2, CornerRadius = new CornerRadius(1), Margin = new Thickness(14, 0, 14, 0),
                Background = ThemeBrushes.Resolve(_root, "IcStrokeBrush"), IsHitTestVisible = false,
            },
        };
        AutomationProperties.SetName(_analysisDivider, Loc.T("modules.geometry.analysisDock.resizeDock"));
        Grid.SetRow(_analysisDivider, 1);
        layout.Children.Add(_analysisDivider);
        _analysisDivider.PointerPressed += (_, args) =>
        {
            var point = args.GetCurrentPoint(layout);
            if (_analysisResizePointer.HasValue || args.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Mouse
                && !point.Properties.IsLeftButtonPressed || !_analysisDivider.CapturePointer(args.Pointer)) return;
            _analysisResizePointer = args.Pointer.PointerId;
            _analysisStartY = point.Position.Y;
            _analysisStartHeight = _analysisRow.ActualHeight;
            _analysisDivider.Focus(FocusState.Pointer);
            args.Handled = true;
        };
        _analysisDivider.PointerMoved += (_, args) =>
        {
            if (_analysisResizePointer != args.Pointer.PointerId) return;
            _analysisRow.Height = new GridLength(ClampAnalysisHeight(_analysisStartHeight + _analysisStartY
                - args.GetCurrentPoint(layout).Position.Y));
            args.Handled = true;
        };
        _analysisDivider.PointerReleased += (_, args) =>
        {
            if (_analysisResizePointer != args.Pointer.PointerId) return;
            _analysisResizePointer = null;
            _analysisDivider.ReleasePointerCapture(args.Pointer);
            if (Math.Abs(_analysisRow.Height.Value - _analysisStartHeight) > 1)
                SetAnalysisDock(Document.State.DockedAnalysisPanel, _analysisRow.Height.Value);
            args.Handled = true;
        };
        _analysisDivider.PointerCaptureLost += (_, args) =>
        {
            if (_analysisResizePointer != args.Pointer.PointerId) return;
            _analysisResizePointer = null;
            SyncAnalysisDock();
        };
        _analysisDivider.DoubleTapped += (_, _) => SetAnalysisDock(Document.State.DockedAnalysisPanel, 0);
        _analysisDivider.KeyDown += (_, args) =>
        {
            if (args.Key is not (VirtualKey.Up or VirtualKey.Down or VirtualKey.Home)) return;
            double height = args.Key == VirtualKey.Home ? 0 : ClampAnalysisHeight(_analysisRow.ActualHeight + (args.Key == VirtualKey.Up ? 16 : -16));
            SetAnalysisDock(Document.State.DockedAnalysisPanel, height);
            args.Handled = true;
        };

        var dock = new Grid { Padding = new Thickness(10, 0, 10, 6) };
        dock.RowDefinitions.Add(new() { Height = GridLength.Auto });
        dock.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        var header = new Grid();
        header.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        _analysisTitle = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
        header.Children.Add(_analysisTitle);
        var close = new TouchIconButton { Label = Loc.T("modules.geometry.analysisDock.undock"), MinHeight = 38 };
        close.Click += (_, _) =>
        {
            int sidebar = _dockedAnalysisIndex + 4;
            SetAnalysisDock(GeometryAnalysisPanel.None, Document.State.DockedAnalysisHeight);
            ShowSidebarView(sidebar);
        };
        Grid.SetColumn(close, 1);
        header.Children.Add(close);
        dock.Children.Add(header);
        _analysisDockBody = new Border();
        Grid.SetRow(_analysisDockBody, 1);
        dock.Children.Add(_analysisDockBody);
        Grid.SetRow(dock, 2);
        layout.Children.Add(dock);
        layout.SizeChanged += (_, _) => SyncAnalysisDock();
        SyncAnalysisDock();
        return layout;
    }

    private void AddAnalysisDockMenu(MenuFlyout viewMenu)
    {
        var menu = new MenuFlyoutSubItem { Text = Loc.T("modules.geometry.analysisDock.dockBelow") };
        for (int index = 0; index <= AnalysisPanelNames.Length; index++)
        {
            var panel = (GeometryAnalysisPanel)index;
            var item = new RadioMenuFlyoutItem
            {
                Text = index == 0 ? Loc.T("modules.geometry.analysisDock.undock") : AnalysisPanelNames[index - 1],
                GroupName = "geometry-analysis-dock",
            };
            viewMenu.Opening += (_, _) => item.IsChecked = Document.State.DockedAnalysisPanel == panel;
            item.Click += (_, _) =>
            {
                if ((int)panel > 0 && _sidebarTabs.SelectedIndex == (int)panel + 3) ShowSidebarView(0);
                SetAnalysisDock(panel, Document.State.DockedAnalysisHeight);
            };
            menu.Items.Add(item);
        }
        viewMenu.Items.Add(menu);
    }

    internal void SetAnalysisDock(GeometryAnalysisPanel panel, double height)
    {
        var state = Document.State;
        if (state.DockedAnalysisPanel != panel || state.DockedAnalysisHeight != height)
            Document.SetView(state with { DockedAnalysisPanel = panel, DockedAnalysisHeight = height });
    }

    private void SyncAnalysisDock()
    {
        if (_analysisDockBody is null) return;
        var state = Document.State;
        int index = (int)state.DockedAnalysisPanel - 1;
        bool open = index >= 0;
        if (index != _dockedAnalysisIndex)
        {
            if (_dockedAnalysisIndex >= 0)
            {
                _analysisDockBody.Child = null;
                _analysisSlots[_dockedAnalysisIndex].Child = _analysisPanels[_dockedAnalysisIndex];
            }
            _dockedAnalysisIndex = index;
            if (open)
            {
                _analysisSlots[index].Child = null;
                _analysisDockBody.Child = EnsureAnalysisPanel(index);
                _analysisTitle.Text = AnalysisPanelNames[index];
            }
            UpdateAnalysisPanels();
        }
        _analysisDivider.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        _analysisDividerRow.Height = new GridLength(open ? 16 : 0);
        if (!_analysisResizePointer.HasValue)
            _analysisRow.Height = new GridLength(open ? ClampAnalysisHeight(state.DockedAnalysisHeight > 0 ? state.DockedAnalysisHeight : 268) : 0);
    }

    private double ClampAnalysisHeight(double height) => Math.Clamp(height, 136, Math.Clamp(_analysisLayout.ActualHeight - 190, 136, 640));

    private bool AnalysisPanelVisible(int index)
        => index == _dockedAnalysisIndex || !_sidebarCollapsed && _sidebarTabs.SelectedIndex == index + 4;

    private void UpdateAnalysisPanels()
    {
        for (int index = 0; index < _analysisSlots.Length; index++)
        {
            bool show = !_sidebarCollapsed && _sidebarTabs.SelectedIndex == index + 4 && index != _dockedAnalysisIndex;
            _analysisSlots[index].Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show) _analysisSlots[index].Child ??= EnsureAnalysisPanel(index);
        }
        if (!AnalysisPanelVisible(0) && _spreadsheet is not null) Guard(_spreadsheet.CommitCell);
        if (!AnalysisPanelVisible(1)) _protocol?.Stop();
        if (AnalysisPanelVisible(3)) _functionTable?.Resume(); else _functionTable?.Stop();
        RefreshAnalysisData();
    }

    private void RefreshAnalysisData()
    {
        if (AnalysisPanelVisible(0)) _spreadsheet?.Update(Document.State, Evaluation);
        if (AnalysisPanelVisible(1)) _protocol?.Update(Document.State, Evaluation, _protocolStep);
        if (AnalysisPanelVisible(2)) _probability?.UpdateValues();
        if (AnalysisPanelVisible(3)) _functionTable?.Update(Document.State, Evaluation);
    }

    private FrameworkElement EnsureAnalysisPanel(int index) => _analysisPanels[index] ??= index switch
    {
        0 => _spreadsheet = new GeometrySpreadsheetView(Document, SetStatus,
            label => { ShowSidebarView(0); SelectAlgebraItem(label); }, Execute, InitializePicker),
        1 => _protocol = new GeometryProtocolView(DispatcherQueue, Document, ShowObjectProperties,
            step => { _protocolStep = step; RenderView(); }, Guard, () => RunFileAction(ExportProtocolAsync)),
        2 => _probability = new GeometryProbabilityView(expression => Guard(() =>
        {
            string label = ExecuteInGraphics(expression);
            ShowSidebarView(0);
            SetStatus(Loc.T("modules.geometry.analysisDock.resultInserted") + label);
        }), expression => Evaluation is null || _renderedRevision != Document.EvaluationRevision
            ? null : ConstructionKernel.EvaluateExpression(Document.State, Evaluation, expression, _lifetime.Token)),
        3 => _functionTable = new GeometryFunctionTable(SetStatus, expression =>
            Guard(() => SetStatus(Loc.T("modules.geometry.analysisDock.pointListGenerated") + ExecuteInGraphics(expression))),
            (samples, projections, tangent, circle) => _view.SetFunctionProbe(samples, projections, tangent, circle)),
        _ => throw new ArgumentOutOfRangeException(nameof(index)),
    };
}
