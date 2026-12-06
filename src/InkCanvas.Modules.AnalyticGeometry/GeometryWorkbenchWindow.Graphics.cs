using InkCanvas.AnalyticGeometry.Construction;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace InkCanvas.Modules.AnalyticGeometry;

public sealed partial class GeometryWorkbenchWindow
{
    private readonly ConstructionView _primaryView = new();
    private ConstructionView _secondaryView;
    private ConstructionView _spatialView;
    private ConstructionView _activeGraphics;
    private Grid _graphicsHost;
    private Border _secondaryFrame, _spatialFrame;
    private int _graphicsPaneCount;
    private bool _graphicsStacked;
    private TouchIconButton _primaryFocus, _secondaryFocus, _spatialFocus;
    private bool _secondaryActive => _view.IsSecondary;
    private ConstructionView _view => _activeGraphics ?? _primaryView;
    private ConstructionSnapshot ActiveGraphics => _view.IsSpatial
        ? Document.State.SpatialGraphics?.ApplyTo(Document.State) ?? Document.State
        : _secondaryActive ? (Document.State.SecondaryGraphics ?? new()).ApplyTo(Document.State) : Document.State;

    private void ConnectGraphics(ConstructionView view)
    {
        view.SetTypography(_display.Typography);
        view.Interacted += () => ActivateGraphics(view);
        view.GestureStarted += Document.BeginGesture;
        view.GestureEnded += EndViewGesture;
        view.ViewChanged += state => SaveGraphics(state, view);
        view.PointMoved += (label, point) => Guard(() => Document.MovePoint(Evaluation, label, point));
        view.ProbeMoved += x => _functionTable?.SetProbe(x);
        view.Clicked += GraphClicked;
        view.GraphicsContextRequested += point =>
        {
            ActivateGraphics(view);
            ShowGraphicsContext(point);
        };
        view.ControlChanged += HandleControlChange;
        view.ControlClicked += label => DispatchObjectEvent(label, "OnClick");
        view.SelectionRequested += SelectAlgebraItem;
        view.ObjectEventTriggered += (label, eventName) =>
        {
            DispatchObjectEvent(label, eventName);
            if (eventName is "OnDragStart" or "OnDragEnd")
                DispatchEvent("", eventName == "OnDragStart" ? "OnMovingGeos" : "OnMovedGeos",
                    System.Text.Json.JsonSerializer.Serialize(new[] { label }));
        };
        view.ClientEventTriggered += (label, name, fields) => DispatchEvent(label, name, fields: fields);
        RegisterGraphicsKeys(view);
    }

    private void BuildGraphicsHost(Grid canvasHost)
    {
        _graphicsHost = new Grid();
        for (int index = 0; index < 3; index++)
        {
            _graphicsHost.ColumnDefinitions.Add(new() { Width = new GridLength(index == 0 ? 1 : 0, GridUnitType.Star) });
            _graphicsHost.RowDefinitions.Add(new() { Height = new GridLength(index == 0 ? 1 : 0, GridUnitType.Star) });
        }
        _graphicsHost.Children.Add(GraphicsFrame(_primaryView, Loc.T("modules.geometry.graphics.graphics1"), out _primaryFocus));
        _graphicsHost.SizeChanged += (_, _) => ArrangeGraphicsPanes();
        canvasHost.Children.Add(_graphicsHost);
        _primaryFocus.Visibility = Visibility.Collapsed;
    }

    private Border GraphicsFrame(ConstructionView view, string name, out TouchIconButton focus)
    {
        AutomationProperties.SetName(view, name);
        focus = new TouchIconButton { Label = name, MinHeight = 38, MinWidth = 74, Margin = new Thickness(8),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        AutomationProperties.SetName(focus, Loc.T("modules.geometry.graphics.active") + name);
        focus.Click += (_, _) => { ActivateGraphics(view); view.Focus(FocusState.Programmatic); };
        return new Border
        {
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            BorderBrush = ThemeBrushes.Resolve(_root, "IcStrokeBrush"),
            Child = new Grid { Children = { view, focus } },
        };
    }

    internal void SetSecondaryGraphicsOpen(bool open)
    {
        var state = Document.State;
        var viewport = state.SecondaryGraphics ?? new();
        if (open == (state.SecondaryGraphics?.Open == true)) return;
        Document.SetView(state with { SecondaryGraphics = viewport with { Open = open } });
    }

    internal void SetSpatialGraphicsOpen(bool open)
    {
        var state = Document.State;
        if (open == (state.SpatialGraphics?.Bounds.Open == true)) return;
        var viewport = state.SpatialGraphics ?? (state.ThreeDimensional ? SpatialGraphicsViewport.From(state) : new(new()));
        Document.SetView(state with
        {
            ThreeDimensional = false,
            SpatialGraphics = viewport with { Bounds = viewport.Bounds with { Open = open } },
        });
        if (open) ActivateGraphics(_spatialView);
    }

    private void UpdateSpatialGraphics(Func<ConstructionSnapshot, ConstructionSnapshot> update, bool openLegacyView = false)
    {
        if (Document.State.SpatialGraphics?.Bounds.Open == true)
        {
            ActivateGraphics(_spatialView);
            SaveGraphics(update(ActiveGraphics));
        }
        else
        {
            ActivateGraphics(_primaryView);
            Document.SetView(update(Document.State) with { ThreeDimensional = openLegacyView || Document.State.ThreeDimensional });
        }
    }

    private void SyncGraphicsLayout()
    {
        SyncSidebarLayout();
        SyncAnalysisDock();
        bool open = Document.State.SecondaryGraphics?.Open == true;
        bool spatial = Document.State.SpatialGraphics?.Bounds.Open == true;
        if (open && _secondaryView is null)
        {
            _secondaryView = new ConstructionView { IsSecondary = true };
            _secondaryFrame = AddGraphicsPane(_secondaryView, Loc.T("modules.geometry.graphics.graphics2"), out _secondaryFocus);
        }
        if (spatial && _spatialView is null)
        {
            _spatialView = new ConstructionView { IsSpatial = true };
            _spatialFrame = AddGraphicsPane(_spatialView, Loc.T("modules.geometry.graphics.graphics3D"), out _spatialFocus);
        }
        if (!open && _secondaryActive) ActivateGraphics(_primaryView);
        if (!spatial && _view.IsSpatial) ActivateGraphics(_primaryView);
        if (_secondaryFrame is not null)
            _secondaryFrame.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (_spatialFrame is not null)
            _spatialFrame.Visibility = spatial ? Visibility.Visible : Visibility.Collapsed;
        _primaryFocus.Visibility = open || spatial ? Visibility.Visible : Visibility.Collapsed;
        ArrangeGraphicsPanes();
        UpdateGraphicsFocus();
    }

    private void ArrangeGraphicsPanes()
    {
        if (_graphicsHost is null) return;
        bool secondary = Document.State.SecondaryGraphics?.Open == true && _secondaryFrame is not null;
        bool spatial = Document.State.SpatialGraphics?.Bounds.Open == true && _spatialFrame is not null;
        int panes = 1 + (secondary ? 1 : 0) + (spatial ? 1 : 0);
        bool stacked = Document.State.GraphicsLayout switch
        {
            GeometryGraphicsLayout.Stacked => true,
            GeometryGraphicsLayout.SideBySide => false,
            _ => _graphicsHost.ActualWidth > 0 && _graphicsHost.ActualWidth < 250 * panes
                && _graphicsHost.ActualHeight > 190 * panes,
        };
        if (panes == _graphicsPaneCount && stacked == _graphicsStacked)
        {
            PositionAdditionalPanes();
            return;
        }
        _graphicsPaneCount = panes;
        _graphicsStacked = stacked;
        for (int index = 0; index < 3; index++)
        {
            _graphicsHost.ColumnDefinitions[index].Width = new GridLength(index == 0 || !stacked && index < panes ? 1 : 0, GridUnitType.Star);
            _graphicsHost.RowDefinitions[index].Height = new GridLength(index == 0 || stacked && index < panes ? 1 : 0, GridUnitType.Star);
        }
        PositionAdditionalPanes();

        void PositionAdditionalPanes()
        {
            if (secondary) Position(_secondaryFrame, 1);
            if (spatial) Position(_spatialFrame, secondary ? 2 : 1);
        }

        void Position(Border frame, int index)
        {
            int row = stacked ? index : 0, column = stacked ? 0 : index;
            if (Grid.GetRow(frame) != row) Grid.SetRow(frame, row);
            if (Grid.GetColumn(frame) != column) Grid.SetColumn(frame, column);
            var margin = stacked ? new Thickness(0, 6, 0, 0) : new Thickness(6, 0, 0, 0);
            if (!frame.Margin.Equals(margin)) frame.Margin = margin;
        }
    }

    private Border AddGraphicsPane(ConstructionView view, string name, out TouchIconButton focus)
    {
        ConnectGraphics(view);
        view.SelectedLabel = _selectedObjectLabel;
        view.TrackClientPointer = _primaryView.TrackClientPointer;
        var frame = GraphicsFrame(view, name, out focus);
        _graphicsHost.Children.Add(frame);
        return frame;
    }

    private Button BuildPerspectiveMenu()
    {
        var menu = new MenuFlyout();
        foreach (var (name, panel, spatial) in new[]
        {
            (Loc.T("modules.geometry.graphics.algebra"), 0, false), (Loc.T("modules.geometry.graphics.geometry"), 3, false), (Loc.T("modules.geometry.graphics.spreadsheet"), 4, false),
            ("CAS", 2, false), (Loc.T("modules.geometry.graphics.graphics3D"), 0, true), (Loc.T("modules.geometry.graphics.probabilityStatistics"), 6, false),
        })
        {
            var item = new MenuFlyoutItem { Text = name };
            item.Click += (_, _) => SelectPerspective(panel, spatial);
            menu.Items.Add(item);
        }
        return new TouchIconButton { Label = Loc.T("modules.geometry.graphics.workspaceMenu"), Flyout = menu, MinHeight = 38 };
    }

    internal void SelectPerspective(int panel, bool spatial)
    {
        var state = Document.State;
        if (spatial && state.SpatialGraphics?.Bounds.Open == true) ActivateGraphics(_spatialView);
        else
        {
            ActivateGraphics(_primaryView);
            var next = state with { ThreeDimensional = spatial };
            if (panel == 3) next = next with { Axes = false, Grid = false };
            if (panel == 0) next = next with { Axes = true };
            if (next != state) Document.SetView(next);
        }
        ShowSidebarView(panel);
    }

    internal void SetGraphicsLayout(GeometryGraphicsLayout layout)
    {
        if (Document.State.GraphicsLayout != layout)
            Document.SetView(Document.State with { GraphicsLayout = layout });
    }

    private void ActivateGraphics(ConstructionView view)
    {
        if (view is null || ReferenceEquals(_view, view)
            || view.IsSecondary && Document.State.SecondaryGraphics?.Open != true
            || view.IsSpatial && Document.State.SpatialGraphics?.Bounds.Open != true) return;
        _view.ToolPreview = null;
        _view.ShowToolSelection([], []);
        _view.SetFunctionProbe([], false, false, false);
        _activeGraphics = view;
        _functionTable?.RefreshOverlay();
        SyncToolTarget();
        UpdateGraphicsFocus();
        SyncGraphicsTools();
        ClearToolSelection();
        PreviewCanvas();
    }

    private void UpdateGraphicsFocus()
    {
        _primaryFocus.IsSelected = ReferenceEquals(_view, _primaryView);
        if (_secondaryFocus is not null) _secondaryFocus.IsSelected = _secondaryActive;
        if (_spatialFocus is not null) _spatialFocus.IsSelected = _view.IsSpatial;
    }

    private void SyncGraphicsTools()
    {
        _syncingView = true;
        _mode.SelectedIndex = ActiveGraphics.ThreeDimensional ? 1 : 0;
        _syncingView = false;
        UpdateSpatialTools();
    }

    private void SaveGraphics(ConstructionSnapshot state) => SaveGraphics(state, _view);

    private void SaveGraphics(ConstructionSnapshot state, ConstructionView view)
    {
        if (view.IsSpatial)
        {
            if (Document.State.SpatialGraphics?.Bounds.Open == true)
                Document.SetView(Document.State with { SpatialGraphics = SpatialGraphicsViewport.From(state) });
        }
        else if (!view.IsSecondary) Document.SetView(state);
        else if (Document.State.SecondaryGraphics is { Open: true } viewport)
            Document.SetView(Document.State with { SecondaryGraphics = new GraphicsViewport(
                state.XMin, state.XMax, state.YMin, state.YMax, state.Axes, state.Grid, state.PolarGrid, viewport.Open, state.PointCapture) });
    }

    private void ToggleGraphicsAxes() => SaveGraphics(ActiveGraphics with { Axes = !ActiveGraphics.Axes });
    private void ToggleGraphicsGrid() => SaveGraphics(ActiveGraphics with { Grid = !ActiveGraphics.Grid });

    private string ExecuteInGraphics(string input, Func<ConstructionObject, ConstructionObject> style = null)
    {
        bool secondary = _secondaryActive;
        return Document.Execute(input, item =>
        {
            if (secondary) item = item with { HideInPrimaryGraphics = true, ShowInSecondaryGraphics = true };
            return style?.Invoke(item) ?? item;
        });
    }

    private static ConstructionSnapshot SamplingGraphics(ConstructionSnapshot state)
    {
        var result = Include(state, state.SecondaryGraphics);
        return Include(result, state.SpatialGraphics?.Bounds);

        static ConstructionSnapshot Include(ConstructionSnapshot state, GraphicsViewport viewport)
            => viewport is not { Open: true } ? state : state with
        {
            XMin = Math.Min(state.XMin, viewport.XMin), XMax = Math.Max(state.XMax, viewport.XMax),
            YMin = Math.Min(state.YMin, viewport.YMin), YMax = Math.Max(state.YMax, viewport.YMax),
        };
    }

    private ConstructionSnapshot GraphicsForExport()
    {
        var state = ActiveGraphics;
        return state with
        {
            Objects = state.Objects.Select(item => (_secondaryActive ? item.ShowInSecondaryGraphics
                : state.ThreeDimensional ? !item.HideInSpatialGraphics : !item.HideInPrimaryGraphics)
                ? item : item with { Visible = false }).ToList(),
        };
    }
}
