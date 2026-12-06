using System.Numerics;
using System.Text.Json;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.History;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Localization;
using InkCanvas.Features.Board;
using Microsoft.Graphics.Canvas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Rect = InkCanvas.Core.Ink.Rect;

namespace InkCanvas.Modules.InfiniteBoard;

internal sealed partial class InfiniteBoardWindow
{
    private const string LocationsKey = "inkcanvas.infinite-board.navigation";
    private const int MaxLocations = 256;
    private sealed record Location(Guid Id, string Name, float X, float Y, float Scale, float Angle, Rect? Area);
    private sealed record NavigationFile(int Version, Location[] Locations);

    private readonly SplitView _navigation = new() { OpenPaneLength = 252, DisplayMode = SplitViewDisplayMode.Overlay };
    private readonly CanvasMinimap _minimap = new()
    {
        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
        Margin = new(0, 12, 12, 0), Visibility = Visibility.Collapsed
    };
    private readonly ListView _locationList = new() { IsItemClickEnabled = true };
    private readonly StackPanel _locationActions = new() { Spacing = 4, Visibility = Visibility.Collapsed };
    private Location[] _locations = [];
    private Location SelectedLocation => (_locationList.SelectedItem as ListViewItem)?.Tag as Location;
    private bool _editing;

    private void ConfigureNavigation(Grid viewport)
    {
        viewport.Children.Add(_minimap);
        _navigation.Content = viewport;
        var pane = new Grid { Padding = new(12), RowSpacing = 8 };
        pane.RowDefinitions.Add(new() { Height = GridLength.Auto });
        pane.RowDefinitions.Add(new() { Height = GridLength.Auto });
        pane.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        pane.RowDefinitions.Add(new() { Height = GridLength.Auto });
        var header = new Grid { ColumnDefinitions = { new(), new() { Width = GridLength.Auto } } };
        header.Children.Add(new TextBlock { Text = Loc.T("modules.infinite.navigation.title"), VerticalAlignment = VerticalAlignment.Center, FontSize = 18 });
        var close = ViewButton(Loc.T("modules.infinite.navigation.close"), Glyphs.Close, () => _navigation.IsPaneOpen = false);
        Grid.SetColumn(close, 1);
        header.Children.Add(close);
        pane.Children.Add(header);
        var actions = new StackPanel { Spacing = 4 };
        actions.Children.Add(PaneButton(Loc.T("modules.infinite.command.addBookmark"), () => _ = AddLocationAsync(artboard: false)));
        actions.Children.Add(PaneButton(Loc.T("modules.infinite.navigation.newArtboard"), () => _ = AddLocationAsync(artboard: true)));
        Grid.SetRow(actions, 1);
        pane.Children.Add(actions);
        AutomationProperties.SetName(_locationList, Loc.T("modules.infinite.navigation.listAccessibility"));
        _locationList.ItemClick += (_, args) => JumpTo((args.ClickedItem as ListViewItem)?.Tag as Location);
        var export = PaneButton(Loc.T("modules.infinite.navigation.exportArea"), () =>
        {
            if (SelectedLocation?.Area is { } area) _ = ExportPngAsync(area: area);
        });
        _locationList.SelectionChanged += (_, _) =>
        {
            var current = SelectedLocation;
            export.Visibility = current?.Area is not null ? Visibility.Visible : Visibility.Collapsed;
            _locationActions.Visibility = current is not null ? Visibility.Visible : Visibility.Collapsed;
        };
        Grid.SetRow(_locationList, 2);
        pane.Children.Add(_locationList);
        _locationActions.Children.Add(PaneButton(Loc.T("modules.infinite.navigation.goTo"), () => JumpTo(SelectedLocation)));
        _locationActions.Children.Add(PaneButton(Loc.T("modules.infinite.navigation.renameAction"), () => _ = RenameLocationAsync()));
        _locationActions.Children.Add(export);
        _locationActions.Children.Add(PaneButton(Loc.T("modules.infinite.navigation.delete"), DeleteLocation));
        Grid.SetRow(_locationActions, 3);
        pane.Children.Add(_locationActions);
        _navigation.Pane = pane;
        _navigation.PaneClosed += (_, _) => _navigationButton.IsChecked = false;
        _root.SizeChanged += (_, args) =>
        {
            var mode = args.NewSize.Width >= 760 ? SplitViewDisplayMode.Inline : SplitViewDisplayMode.Overlay;
            if (_navigation.DisplayMode != mode) _navigation.DisplayMode = mode;
        };
    }

    private void ToggleMinimap() => SetMinimap(_minimap.Visibility != Visibility.Visible);

    private void SetMinimap(bool visible)
    {
        _minimap.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        _minimap.Controller = visible ? Controller : null;
    }

    private static Button PaneButton(string text, Action click)
    {
        var button = new Button { Content = text, MinHeight = 34, HorizontalAlignment = HorizontalAlignment.Stretch };
        button.Click += (_, _) => click();
        return button;
    }

    private void LoadLocations()
    {
        _locations = [];
        if (_board.ReadExtension(LocationsKey) is { Length: > 0 and <= 512 * 1024 } data)
        {
            try
            {
                if (JsonSerializer.Deserialize<NavigationFile>(data) is { Version: 1, Locations: { } items })
                    _locations = items.Where(IsValidLocation).DistinctBy(item => item.Id).Take(MaxLocations).ToArray();
            }
            catch (JsonException ex) { Core.Diagnostics.FileLog.WriteLogToFile("无边画布导航读取失败 " + ex.Message); }
        }
        RefreshLocations();
    }

    private static bool IsValidLocation(Location item)
        => item is not null && item.Id != Guid.Empty && !string.IsNullOrWhiteSpace(item.Name) && item.Name.Length <= 80
        && float.IsFinite(item.X) && float.IsFinite(item.Y) && float.IsFinite(item.Angle)
        && item.Scale is >= MinZoom and <= MaxZoom && (item.Area is not { } area || Usable(area));

    private static bool Usable(Rect area) => !area.IsEmpty && float.IsFinite(area.Left) && float.IsFinite(area.Top)
        && float.IsFinite(area.Right) && float.IsFinite(area.Bottom) && float.IsFinite(area.Width) && float.IsFinite(area.Height)
        && float.IsFinite(area.Center.X) && float.IsFinite(area.Center.Y);

    private void RefreshLocations(Guid? selected = null)
    {
        _locationList.Items.Clear();
        foreach (var location in _locations)
        {
            var label = new TextBlock
            {
                Text = Loc.T(location.Area.HasValue ? "modules.infinite.navigation.areaPrefix" : "modules.infinite.navigation.bookmarkPrefix", location.Name),
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            var item = new ListViewItem { Tag = location, Content = label };
            ToolTipService.SetToolTip(item, label.Text);
            _locationList.Items.Add(item);
            if (location.Id == selected) _locationList.SelectedItem = item;
        }
    }

    private async Task AddLocationAsync(bool artboard)
    {
        if (!CanChangeCanvas || !TryViewportBounds(out var viewBounds)
            || !Matrix3x2.Invert(Controller.ViewTransform, out var inverse)) return;
        if (_locations.Length >= MaxLocations)
        {
            Error(Loc.T("modules.infinite.navigation.addFailed"), new InvalidOperationException(Loc.T("modules.infinite.navigation.limit", MaxLocations)));
            return;
        }
        Rect? area = null;
        if (artboard)
        {
            var selection = Controller.SelectionBounds;
            area = Usable(selection) ? selection.Inflate(24) : viewBounds;
        }
        var view = Controller.ViewTransform;
        var center = Vector2.Transform(Controller.ViewCenter, inverse);
        string kind = artboard ? Loc.T("modules.infinite.navigation.artboardKind") : Loc.T("modules.infinite.navigation.bookmarkKind");
        string name = await AskNameAsync(Loc.T("modules.infinite.navigation.newTitle", kind), $"{kind} {_locations.Count(item => item.Area.HasValue == artboard) + 1}");
        if (_closed || name is null) return;
        var item = new Location(Guid.NewGuid(), name, center.X, center.Y, ViewScale(view), MathF.Atan2(view.M12, view.M11), area);
        if (!IsValidLocation(item)) return;
        SaveLocations([.. _locations, item], item.Id, Loc.T("modules.infinite.navigation.addTitle", kind));
    }

    private async Task RenameLocationAsync()
    {
        if (!CanChangeCanvas || SelectedLocation is not { } item) return;
        string name = await AskNameAsync(Loc.T("modules.infinite.navigation.renameTitle"), item.Name);
        if (_closed || name is null || name == item.Name) return;
        SaveLocations(_locations.Select(location => location.Id == item.Id ? location with { Name = name } : location).ToArray(),
            item.Id, Loc.T("modules.infinite.navigation.renameAction"));
    }

    private void DeleteLocation()
    {
        if (CanChangeCanvas && SelectedLocation is { } item)
            SaveLocations(_locations.Where(location => location.Id != item.Id).ToArray(), null, Loc.T("modules.infinite.navigation.deleteAction"));
    }

    private void SaveLocations(Location[] next, Guid? selected, string description)
    {
        var previous = _locations;
        Apply(next);
        Controller.History.Push(new DelegateAction(description, () => Apply(next), () => Apply(previous)));

        void Apply(Location[] items)
        {
            _board.WriteExtension(LocationsKey, items.Length == 0 ? null : JsonSerializer.SerializeToUtf8Bytes(new NavigationFile(1, items)));
            _locations = items;
            RefreshLocations(selected);
            MarkChanged();
            _surface.InvalidateDrawing();
        }
    }

    private async Task<string> AskNameAsync(string title, string initial)
    {
        var name = new TextBox { Header = Loc.T("modules.infinite.navigation.name"), Text = initial, MaxLength = 80 };
        var dialog = CreateEditor(title, name);
        name.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(name.Text);
        return await ShowEditorAsync(dialog) ? name.Text.Trim() : null;
    }

    private void JumpTo(Location location)
    {
        if (location is null || !CanChangeCanvas) return;
        _locationList.SelectedIndex = Array.IndexOf(_locations, location);
        if (_navigation.DisplayMode == SplitViewDisplayMode.Overlay) _navigation.IsPaneOpen = false;
        if (location.Area is { } area) FitBounds(area);
        else
        {
            var view = Matrix3x2.CreateScale(location.Scale) * Matrix3x2.CreateRotation(location.Angle);
            view.Translation = Controller.ViewCenter - Vector2.Transform(new(location.X, location.Y), view);
            Controller.SetView(view);
        }
    }

    private bool TryViewportBounds(out Rect bounds)
    {
        bounds = Rect.Empty;
        var viewport = Controller.ViewCenter * 2;
        if (viewport.X <= 0 || viewport.Y <= 0 || !Matrix3x2.Invert(Controller.ViewTransform, out var inverse)) return false;
        var a = Vector2.Transform(Vector2.Zero, inverse);
        var b = Vector2.Transform(new(viewport.X, 0), inverse);
        var c = Vector2.Transform(viewport, inverse);
        var d = Vector2.Transform(new(0, viewport.Y), inverse);
        var min = Vector2.Min(Vector2.Min(a, b), Vector2.Min(c, d));
        var max = Vector2.Max(Vector2.Max(a, b), Vector2.Max(c, d));
        bounds = new(min.X, min.Y, max.X, max.Y);
        return Usable(bounds);
    }

    private void DrawPaper(CanvasDrawingSession session)
    {
        if (!TryViewportBounds(out var visible)) return;
        var view = Controller.ViewTransform;
        float scale = ViewScale(view);
        if (!float.IsFinite(scale) || scale <= 0) return;
        session.Transform = view;
        try
        {
            DrawPaperPattern(session, visible, scale, _paper, _patternColor);
            foreach (var location in _locations)
            {
                if (location.Area is not { } area || !visible.Intersects(area)) continue;
                session.DrawRectangle(new Windows.Foundation.Rect(area.Left, area.Top, area.Width, area.Height),
                    Windows.UI.Color.FromArgb(180, 71, 111, 191), 1.5f / scale);
            }
        }
        finally { session.Transform = Matrix3x2.Identity; }
    }

    private static void DrawPaperPattern(CanvasDrawingSession session, Rect area, float scale, CanvasPaper paper,
        Windows.UI.Color color)
    {
        if (paper.Background is not (BoardBackground.Grid or BoardBackground.Lined or BoardBackground.Coordinate)) return;
        float step = paper.Spacing;
        while (step * scale < 28) step *= 2;
        double left = Math.Floor(area.Left / step) * step, top = Math.Floor(area.Top / step) * step;
        int columns = (int)Math.Clamp(Math.Ceiling((area.Right - left) / step), 0, 384);
        int rows = (int)Math.Clamp(Math.Ceiling((area.Bottom - top) / step), 0, 384);
        if (paper.Background == BoardBackground.Grid)
        {
            for (int row = 0; row < rows; row++)
            for (int column = 0; column < columns; column++)
                session.FillCircle((float)(left + column * step), (float)(top + row * step), .8f / scale, color);
            return;
        }
        if (paper.Background == BoardBackground.Coordinate)
            for (int column = 0; column < columns; column++)
            {
                float x = (float)(left + column * step);
                session.DrawLine(x, area.Top, x, area.Bottom, color, 1 / scale);
            }
        for (int row = 0; row < rows; row++)
        {
            float y = (float)(top + row * step);
            session.DrawLine(area.Left, y, area.Right, y, color, 1 / scale);
        }
    }
}
