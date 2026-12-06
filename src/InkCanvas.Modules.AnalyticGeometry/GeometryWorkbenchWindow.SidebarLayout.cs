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
    private Grid _workspaceLayout;
    private FrameworkElement _rail, _canvasHost;
    private ContentControl _sidebarDivider;
    private TouchIconButton _collapseSidebar;
    private readonly ColumnDefinition _railTrack = new() { Width = GridLength.Auto };
    private readonly ColumnDefinition _graphTrack = new() { Width = new GridLength(1, GridUnitType.Star) };
    private readonly ColumnDefinition _dividerTrack = new();
    private bool? _sidebarRight;
    private uint? _sidebarPointer;
    private double _sidebarDragStartX, _sidebarDragStartWidth;

    private void BuildSidebarLayout(Grid workspace, FrameworkElement rail, TouchIconButton collapse, FrameworkElement canvas)
    {
        _workspaceLayout = workspace;
        _rail = rail;
        _canvasHost = canvas;
        _collapseSidebar = collapse;
        _sidebarColumn = new ColumnDefinition();
        _sidebarDivider = new ContentControl
        {
            IsTabStop = true,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            Content = new Border
            {
                Width = 2, CornerRadius = new CornerRadius(1), IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 14, 0, 14),
                Background = ThemeBrushes.Resolve(_root, "IcStrokeBrush"),
            },
        };
        AutomationProperties.SetName(_sidebarDivider, Loc.T("modules.geometry.sidebar.resizeSidebar"));
        ToolTipService.SetToolTip(_sidebarDivider, Loc.T("modules.geometry.sidebar.resizeSidebarTooltip"));
        workspace.Children.Add(_sidebarDivider);
        _sidebarDivider.PointerPressed += (_, args) =>
        {
            var point = args.GetCurrentPoint(workspace);
            if (_sidebarPointer is not null
                || args.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Mouse && !point.Properties.IsLeftButtonPressed
                || !_sidebarDivider.CapturePointer(args.Pointer)) return;
            _sidebarPointer = args.Pointer.PointerId;
            _sidebarDragStartX = point.Position.X;
            _sidebarDragStartWidth = _sidebarColumn.ActualWidth;
            _sidebarDivider.Focus(FocusState.Pointer);
            args.Handled = true;
        };
        _sidebarDivider.PointerMoved += (_, args) =>
        {
            if (_sidebarPointer != args.Pointer.PointerId) return;
            double change = args.GetCurrentPoint(workspace).Position.X - _sidebarDragStartX;
            if (Document.State.SidebarOnRight) change = -change;
            _sidebarColumn.Width = new GridLength(ClampSidebarWidth(_sidebarDragStartWidth + change));
            args.Handled = true;
        };
        _sidebarDivider.PointerReleased += (_, args) =>
        {
            if (_sidebarPointer != args.Pointer.PointerId) return;
            _sidebarPointer = null;
            _sidebarDivider.ReleasePointerCapture(args.Pointer);
            if (Math.Abs(_sidebarColumn.Width.Value - _sidebarDragStartWidth) >= 1)
                SetSidebarLayout(Document.State.SidebarOnRight, _sidebarColumn.Width.Value);
            else SyncSidebarLayout();
            args.Handled = true;
        };
        _sidebarDivider.PointerCaptureLost += (_, args) =>
        {
            if (_sidebarPointer != args.Pointer.PointerId) return;
            _sidebarPointer = null;
            SyncSidebarLayout();
        };
        _sidebarDivider.DoubleTapped += (_, args) =>
        {
            SetSidebarLayout(Document.State.SidebarOnRight, 0);
            args.Handled = true;
        };
        _sidebarDivider.KeyDown += (_, args) =>
        {
            if (args.Key is not (VirtualKey.Left or VirtualKey.Right or VirtualKey.Home)) return;
            double change = args.Key == VirtualKey.Left ? -16 : 16;
            if (Document.State.SidebarOnRight) change = -change;
            SetSidebarLayout(Document.State.SidebarOnRight, args.Key == VirtualKey.Home ? 0 : ClampSidebarWidth(_sidebarColumn.ActualWidth + change));
            args.Handled = true;
        };
        SyncSidebarLayout();
    }

    internal void SetSidebarLayout(bool right, double width)
    {
        if (Document.State.SidebarOnRight != right || Document.State.SidebarWidth != width)
            Document.SetView(Document.State with { SidebarOnRight = right, SidebarWidth = width });
    }

    private void SyncSidebarLayout()
    {
        if (_workspaceLayout is null) return;
        var state = Document.State;
        bool right = state.SidebarOnRight;
        if (_sidebarRight != right)
        {
            _sidebarRight = right;
            _workspaceLayout.ColumnDefinitions.Clear();
            var order = right ? new[] { _graphTrack, _dividerTrack, _sidebarColumn, _railTrack }
                : new[] { _railTrack, _sidebarColumn, _dividerTrack, _graphTrack };
            foreach (var column in order) _workspaceLayout.ColumnDefinitions.Add(column);
            Grid.SetColumn(_rail, right ? 3 : 0);
            Grid.SetColumn(_sidebarContainer, right ? 2 : 1);
            Grid.SetColumn(_sidebarDivider, right ? 1 : 2);
            Grid.SetColumn(_canvasHost, right ? 0 : 3);
        }
        _collapseSidebar.Glyph = right != _sidebarCollapsed ? Glyphs.ChevronRight : Glyphs.ChevronLeft;
        _sidebarDivider.Visibility = _sidebarCollapsed ? Visibility.Collapsed : Visibility.Visible;
        _dividerTrack.Width = new GridLength(_sidebarCollapsed ? 0 : 16);
        if (_sidebarPointer is null)
        {
            double width = state.SidebarWidth > 0 ? state.SidebarWidth : Math.Clamp(_root.ActualWidth * .3, 300, 420);
            if (_root.ActualWidth > 0) width = ClampSidebarWidth(width);
            _sidebarColumn.Width = new GridLength(_sidebarCollapsed ? 0 : width);
        }
    }

    private double ClampSidebarWidth(double width) => Math.Clamp(width, 180, Math.Clamp(_root.ActualWidth - 270, 180, 1000));
}
