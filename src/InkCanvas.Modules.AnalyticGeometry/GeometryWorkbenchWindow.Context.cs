using System.Numerics;
using InkCanvas.AnalyticGeometry.Algebra;
using InkCanvas.AnalyticGeometry.Construction;
using InkCanvas.Core.Localization;
using InkCanvas.Controls.Theming;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;

namespace InkCanvas.Modules.AnalyticGeometry;

public sealed partial class GeometryWorkbenchWindow
{
    private MenuFlyout _geometryContextMenu;
    private ContentDialog _renameDialog;
    private const VirtualKey EqualsKey = (VirtualKey)0xBB;
    private const VirtualKey MinusKey = (VirtualKey)0xBD;
    private const string ConstructionClipboardFormat = "InkCanvas.GeometryConstruction";

    private void NewConstruction()
    {
        StopAnimation();
        ClearToolSelection();
        _protocolStep = int.MaxValue;
        SelectAlgebraItem(null);
        Document.Load(new());
        _editing = Array.Empty<Core.Ink.InkStroke>();
        _insert.Content = Loc.T("modules.geometry.contextMenu.insertCanvas");
    }

    private void RegisterGeometryShortcuts()
    {
        Shortcut(VirtualKey.N, VirtualKeyModifiers.Control);
        Shortcut(VirtualKey.O, VirtualKeyModifiers.Control);
        Shortcut(VirtualKey.S, VirtualKeyModifiers.Control);
        Shortcut(VirtualKey.Z, VirtualKeyModifiers.Control);
        Shortcut(VirtualKey.Z, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift);
        Shortcut(VirtualKey.Y, VirtualKeyModifiers.Control);
        Shortcut(VirtualKey.G, VirtualKeyModifiers.Control);
        Shortcut(VirtualKey.G, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift);
        Shortcut(VirtualKey.E, VirtualKeyModifiers.Control);
        Shortcut(VirtualKey.E, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift);
        Shortcut(VirtualKey.C, VirtualKeyModifiers.Control);
        Shortcut(VirtualKey.V, VirtualKeyModifiers.Control);
        Shortcut(VirtualKey.A, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift);
        Shortcut(VirtualKey.K, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift);
        Shortcut(VirtualKey.S, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift);
        Shortcut(VirtualKey.L, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift);
        Shortcut(VirtualKey.P, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift);
        Shortcut(VirtualKey.U, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift);
        Shortcut(VirtualKey.Number2, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift);
        Shortcut(EqualsKey, VirtualKeyModifiers.Control);
        Shortcut(MinusKey, VirtualKeyModifiers.Control);
        Shortcut(VirtualKey.Add, VirtualKeyModifiers.Control);
        Shortcut(VirtualKey.Subtract, VirtualKeyModifiers.Control);
        Shortcut(VirtualKey.F2);
        Shortcut(VirtualKey.F3);
        Shortcut(VirtualKey.F4);
        Shortcut(VirtualKey.F5);
        Shortcut(VirtualKey.F10, VirtualKeyModifiers.Shift);
        Shortcut(VirtualKey.Application);
        Shortcut(VirtualKey.Delete);
        Shortcut(VirtualKey.Back);
        Shortcut(VirtualKey.Escape);

        void Shortcut(VirtualKey key, VirtualKeyModifiers modifiers = VirtualKeyModifiers.None)
        {
            var accelerator = new KeyboardAccelerator { Key = key, Modifiers = modifiers };
            accelerator.Invoked += (_, args) => args.Handled = HandleGeometryShortcut(key, modifiers);
            _root.KeyboardAccelerators.Add(accelerator);
        }
    }

    private void RegisterGraphicsKeys(ConstructionView view)
    {
        view.KeyDown += (_, args) =>
        {
            if (!ReferenceEquals(FocusManager.GetFocusedElement(_root.XamlRoot), _view)) return;
            if (args.Key == VirtualKey.Enter && _finishTool.IsEnabled && _finishTool.Visibility == Visibility.Visible)
            {
                Guard(() => CompleteTool(DrawingTools[_activeToolIndex]));
                args.Handled = true;
            }
            else if (args.Key == VirtualKey.Enter && _activeToolIndex == 0)
            {
                _input.FocusInput();
                args.Handled = true;
            }
            else if (_activeToolIndex == 0)
            {
                if (args.Key is VirtualKey.Left or VirtualKey.Right or VirtualKey.Up or VirtualKey.Down)
                    args.Handled = NudgeSelectedPoint(args.Key);
            }
        };
    }

    internal bool HandleGeometryShortcut(VirtualKey key, VirtualKeyModifiers modifiers)
    {
        if (_closed || _toolDialog is not null || _renameDialog is not null || _geometryContextMenu is not null
            || _root.XamlRoot is null) return false;
        bool control = (modifiers & VirtualKeyModifiers.Control) != 0;
        bool shift = (modifiers & VirtualKeyModifiers.Shift) != 0;
        var focus = FocusManager.GetFocusedElement(_root.XamlRoot) as DependencyObject;
        bool editing = false;
        while (focus is not null)
        {
            if (focus is TextBox or RichEditBox or PasswordBox or NumberBox or MathFormulaEditor)
            {
                editing = true;
                break;
            }
            focus = VisualTreeHelper.GetParent(focus);
        }
        if (control && shift && key is VirtualKey.S or VirtualKey.L or VirtualKey.P or VirtualKey.U)
        {
            ShowSidebarView(key switch { VirtualKey.S => 4, VirtualKey.L => 5, VirtualKey.P => 6, _ => 7 });
            return true;
        }
        if (control && shift && key == VirtualKey.Number2)
        {
            SetSecondaryGraphicsOpen(Document.State.SecondaryGraphics?.Open != true);
            return true;
        }
        if (control && shift && key == VirtualKey.Number3)
        {
            SetSpatialGraphicsOpen(Document.State.SpatialGraphics?.Bounds.Open != true);
            return true;
        }
        if (control && key is VirtualKey.N or VirtualKey.O or VirtualKey.S)
        {
            switch (key)
            {
                case VirtualKey.N: Guard(NewConstruction); break;
                case VirtualKey.O: RunFileAction(OpenAsync); break;
                case VirtualKey.S: RunFileAction(SaveAsync); break;
            }
            return true;
        }
        if (key == VirtualKey.Escape && _completionFlyout?.IsOpen == true) { CloseCompletion(); return true; }
        if (editing && key != VirtualKey.Escape) return false;
        if (!_sidebarCollapsed && _sidebarTabs.SelectedIndex == 4 && _spreadsheet?.HandleShortcut(key, modifiers) == true) return true;

        string label = _selectedObjectLabel;
        if (control)
        {
            switch (key)
            {
                case VirtualKey.Z: StopAnimation(); if (shift) Document.Redo(); else Document.Undo(); return true;
                case VirtualKey.Y: StopAnimation(); Document.Redo(); return true;
                case VirtualKey.G when label is not null:
                    Guard(() => Document.Update(label, item => shift ? item with { ShowLabel = !item.ShowLabel } : item with { Visible = !item.Visible }));
                    return true;
                case VirtualKey.E when label is not null:
                    if (shift && !_sidebarCollapsed && _sidebarTabs.SelectedIndex == 1) _sidebarTabs.SelectedIndex = 0;
                    else ShowObjectProperties(label);
                    return true;
                case VirtualKey.C when label is not null: Guard(() => CopyObjectDefinition(label, includeConstruction: true)); return true;
                case VirtualKey.V: RunFileAction(PasteDefinitionAsync); return true;
                case VirtualKey.A when shift: ToggleSidebar(); return true;
                case VirtualKey.K when shift:
                    if (_sidebarCollapsed) ToggleSidebar();
                    _sidebarTabs.SelectedIndex = _sidebarTabs.SelectedIndex == 2 ? 0 : 2;
                    return true;
                case EqualsKey or VirtualKey.Add: _view.ZoomIn(); return true;
                case MinusKey or VirtualKey.Subtract: _view.ZoomOut(); return true;
            }
            return false;
        }

        switch (key)
        {
            case VirtualKey.Escape when _activeToolIndex != 0:
                if (_toolSelections.Count > 0) ClearToolSelection();
                else SelectTool(0);
                return true;
            case VirtualKey.Escape when label is not null && !editing: SelectAlgebraItem(null); return true;
            case VirtualKey.Delete or VirtualKey.Back when label is not null: DeleteObject(label); return true;
            case VirtualKey.F2 when label is not null: EditObjectDefinition(label); return true;
            case VirtualKey.F3 when label is not null: PutInInput(ObjectDefinition(label)); return true;
            case VirtualKey.F4 when label is not null && Evaluation?.Values.GetValueOrDefault(label) is { Defined: true } value:
                PutInInput(value.Kind switch
                {
                    GeometryKind.Point => Coordinates(value.Origin),
                    GeometryKind.Scalar when double.IsFinite(value.Number) => ComputerAlgebra.Number(value.Number),
                    _ => value.Display,
                });
                return true;
            case VirtualKey.F5 when label is not null: PutInInput(label); return true;
            case VirtualKey.Application:
            case VirtualKey.F10 when shift:
                if (label is null) ShowGraphicsContext(new((float)_view.ActualWidth / 2, (float)_view.ActualHeight / 2), keyboard: true);
                else ShowObjectMenu(_view, label, _view.ContextPosition(label));
                return true;
            default: return false;
        }
    }

    private bool NudgeSelectedPoint(VirtualKey key)
    {
        string label = _selectedObjectLabel;
        if (label is null || Evaluation is null || _renderedRevision != Document.EvaluationRevision
            || Evaluation.Values.GetValueOrDefault(label) is not { Kind: GeometryKind.Point, Defined: true } value) return false;
        var obj = Document.State.Objects.FirstOrDefault(item => item.Label == label);
        if (obj is null || obj.Fixed) return false;
        bool Down(VirtualKey modifier) => (InputKeyboardSource.GetKeyStateForCurrentThread(modifier) & CoreVirtualKeyStates.Down) != 0;
        double step = Down(VirtualKey.Shift) ? .01 : Down(VirtualKey.Control) ? 1 : .1;
        var delta = key switch
        {
            VirtualKey.Left => new GeoVector(-step, 0),
            VirtualKey.Right => new GeoVector(step, 0),
            VirtualKey.Down => new GeoVector(0, -step),
            _ => new GeoVector(0, step),
        };
        return Document.MovePoint(Evaluation, label, value.Origin + delta);
    }

    internal void ShowGraphicsContext(Vector2 pixel, bool keyboard = false)
    {
        var candidates = keyboard ? [] : _view.PickObjectsAt(pixel);
        var menu = new MenuFlyout();
        var labels = candidates.Select(candidate => candidate.Label).Distinct(StringComparer.Ordinal).ToArray();
        if (labels.Length > 1)
        {
            foreach (string label in labels)
            {
                var sub = new MenuFlyoutSubItem { Text = label };
                AddObjectActions(sub.Items, label);
                menu.Items.Add(sub);
            }
        }
        else if (labels.Length == 1)
        {
            SelectAlgebraItem(labels[0]);
            AddObjectActions(menu.Items, labels[0]);
        }
        else
        {
            menu.Items.Add(ContextToggle(Loc.T("modules.geometry.contextMenu.showAxes"), ActiveGraphics.Axes, ToggleGraphicsAxes));
            menu.Items.Add(ContextToggle(Loc.T("modules.geometry.contextMenu.showGrid"), ActiveGraphics.Grid, ToggleGraphicsGrid));
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(ContextAction(Loc.T("modules.geometry.contextMenu.zoomIn"), _view.ZoomIn));
            menu.Items.Add(ContextAction(Loc.T("modules.geometry.contextMenu.zoomOut"), _view.ZoomOut));
            menu.Items.Add(ContextAction(Loc.T("modules.geometry.contextMenu.standardView"), _view.ResetView));
            menu.Items.Add(ContextAction(Loc.T("modules.geometry.contextMenu.exportGraphics"), () => RunFileAction(() => ExportAsync("PNG"))));
        }

        if (_activeToolIndex > 0 && candidates.Length > 0)
        {
            var choose = new MenuFlyoutSubItem { Text = Loc.T("modules.geometry.contextMenu.useAsToolInput") };
            foreach (var candidate in candidates.Where(AcceptToolObject))
            {
                string title = candidate.Output == 0 ? candidate.Label : Loc.T("modules.geometry.contextMenu.candidateResult", candidate.Label, candidate.Output);
                choose.Items.Add(ContextAction(title, () =>
                {
                    var current = _view.PickObjectsAt(pixel).FirstOrDefault(item => item.Reference == candidate.Reference);
                    if (current is not null && AcceptToolObject(current)) GraphClicked(_view.PositionAt(pixel, current), current);
                }));
            }
            if (choose.Items.Count > 0) menu.Items.Insert(0, choose);
        }
        ShowGeometryMenu(_view, menu, pixel);
    }

    private void ShowObjectMenu(FrameworkElement anchor, string label, Vector2? pixel = null)
    {
        SelectAlgebraItem(label);
        var menu = new MenuFlyout();
        AddObjectActions(menu.Items, label);
        if (menu.Items.Count > 0) ShowGeometryMenu(anchor, menu, pixel);
    }

    private void ShowGeometryMenu(FrameworkElement anchor, MenuFlyout menu, Vector2? pixel)
    {
        _geometryContextMenu?.Hide();
        _geometryContextMenu = menu;
        menu.Closed += (_, _) => { if (ReferenceEquals(_geometryContextMenu, menu)) _geometryContextMenu = null; };
        if (pixel is { } point) menu.ShowAt(anchor, new FlyoutShowOptions { Position = new Point(point.X, point.Y) });
        else menu.ShowAt(anchor);
    }

    private void AddObjectActions(IList<MenuFlyoutItemBase> items, string label)
    {
        var obj = Document.State.Objects.FirstOrDefault(item => item.Label == label);
        if (obj is null) return;
        items.Add(ContextAction(Loc.T("modules.geometry.contextMenu.selected", label), () => SelectAlgebraItem(label)));
        items.Add(ContextToggle(Loc.T("modules.geometry.contextMenu.showObject"), obj.Visible, () => Document.Update(label, item => item with { Visible = !item.Visible }), "Ctrl+G"));
        items.Add(ContextToggle(Loc.T("modules.geometry.contextMenu.showLabel"), obj.ShowLabel, () => Document.Update(label, item => item with { ShowLabel = !item.ShowLabel }), "Ctrl+Shift+G"));
        items.Add(ContextToggle(Loc.T("modules.geometry.contextMenu.pinObject"), obj.Fixed, () => Document.Update(label, item => item with { Fixed = !item.Fixed })));
        if (Document.State.SecondaryGraphics is not null)
        {
            items.Add(ContextToggle(Loc.T("modules.geometry.contextMenu.showInGraphics1"), !obj.HideInPrimaryGraphics,
                () => Document.Update(label, item => item with { HideInPrimaryGraphics = !item.HideInPrimaryGraphics })));
            items.Add(ContextToggle(Loc.T("modules.geometry.contextMenu.showInGraphics2"), obj.ShowInSecondaryGraphics,
                () => Document.Update(label, item => item with { ShowInSecondaryGraphics = !item.ShowInSecondaryGraphics })));
        }
        if (ActiveGraphics.ThreeDimensional || Document.State.SpatialGraphics is not null)
            items.Add(ContextToggle(Loc.T("modules.geometry.contextMenu.showIn3D"), !obj.HideInSpatialGraphics,
                () => Document.Update(label, item => item with { HideInSpatialGraphics = !item.HideInSpatialGraphics })));
        if (Evaluation?.Values.GetValueOrDefault(label)?.Kind == GeometryKind.Point)
            items.Add(ContextToggle(Loc.T("modules.geometry.contextMenu.showTrace"), obj.Trace, () => Document.Update(label, item => item with { Trace = !item.Trace })));
        if (Evaluation?.Values.GetValueOrDefault(label)?.Kind == GeometryKind.Function)
        {
            items.Add(ContextAction(Loc.T("modules.geometry.contextMenu.viewFunctionTable"), () =>
            {
                ShowSidebarView(7);
                _functionTable.Update(Document.State, Evaluation, label);
                _functionTable.OpenTable();
            }));
            items.Add(ContextAction(Loc.T("modules.geometry.contextMenu.inspectFunction"), () =>
            {
                ShowSidebarView(7);
                _functionTable.Update(Document.State, Evaluation, label);
                _functionTable.OpenInspector();
            }));
        }
        items.Add(new MenuFlyoutSeparator());
        items.Add(ContextAction(Loc.T("modules.geometry.contextMenu.createCopy"), () => DuplicateObject(label)));
        items.Add(ContextAction(Loc.T("modules.geometry.contextMenu.copyWithDependencies"), () => CopyObjectDefinition(label, includeConstruction: true), "Ctrl+C"));
        items.Add(ContextAction(Loc.T("modules.geometry.contextMenu.copyDefinitionText"), () => CopyObjectDefinition(label)));
        items.Add(ContextAction(Loc.T("modules.geometry.contextMenu.editDefinition"), () => EditObjectDefinition(label), "F2"));
        items.Add(ContextAction(Loc.T("modules.geometry.contextMenu.rename"), () => RunFileAction(() => RenameObjectAsync(label))));
        items.Add(ContextAction(Loc.T("modules.geometry.contextMenu.objectProperties"), () => ShowObjectProperties(label), "Ctrl+E"));
        items.Add(new MenuFlyoutSeparator());
        items.Add(ContextAction(Loc.T("modules.geometry.contextMenu.delete"), () => DeleteObject(label), "Del"));
    }

    private MenuFlyoutItem ContextAction(string text, Action action, string shortcut = "")
    {
        var item = new MenuFlyoutItem { Text = text, KeyboardAcceleratorTextOverride = shortcut };
        item.Click += (_, _) => Guard(action);
        return item;
    }

    private ToggleMenuFlyoutItem ContextToggle(string text, bool value, Action action, string shortcut = "")
    {
        var item = new ToggleMenuFlyoutItem { Text = text, IsChecked = value, KeyboardAcceleratorTextOverride = shortcut };
        item.Click += (_, _) => Guard(action);
        return item;
    }

    private void ShowObjectProperties(string label)
    {
        SelectAlgebraItem(label);
        if (_sidebarCollapsed) ToggleSidebar();
        _sidebarTabs.SelectedIndex = 1;
    }

    private void DeleteObject(string label)
    {
        Guard(() =>
        {
            ClearToolSelection();
            Document.DeleteWithDependents(label);
            SelectAlgebraItem(null);
        });
    }

    private string ObjectDefinition(string label)
    {
        var item = Document.State.Objects.FirstOrDefault(candidate => candidate.Label == label);
        if (item is null) return "";
        return item.Label + "=" + item.Definition;
    }

    private void EditObjectDefinition(string label)
        => PutInInput(ObjectDefinition(label));

    private void PutInInput(string text)
    {
        _input.Text = text;
        _input.FocusInput();
    }

    private void CopyObjectDefinition(string label, bool includeConstruction = false)
    {
        var data = new DataPackage();
        data.SetText(ObjectDefinition(label));
        if (includeConstruction)
            data.SetData(ConstructionClipboardFormat, System.Text.Json.JsonSerializer.Serialize(Document.CopyConstruction(label)));
        Clipboard.SetContent(data);
    }

    private async Task PasteDefinitionAsync()
    {
        var data = Clipboard.GetContent();
        if (data.Contains(ConstructionClipboardFormat)
            && await data.GetDataAsync(ConstructionClipboardFormat) is string serialized)
        {
            if (_closed) return;
            if (serialized.Length > 8 * 1024 * 1024) throw new FormatException(Loc.T("modules.geometry.contextMenu.clipboardTooLarge"));
            var copied = System.Text.Json.JsonSerializer.Deserialize<ConstructionClipboard>(serialized);
            string label = Document.PasteConstruction(copied, _secondaryActive);
            await CalculateAsync();
            if (!_closed)
            {
                SelectAlgebraItem(label);
                SetStatus(Loc.T("modules.geometry.contextMenu.pastedConstruction") + label);
            }
            return;
        }
        if (!data.Contains(StandardDataFormats.Text)) return;
        string expression = await data.GetTextAsync();
        if (_closed) return;
        PutInInput(expression);
    }

    private void DuplicateObject(string label)
    {
        var item = Document.State.Objects.FirstOrDefault(candidate => candidate.Label == label);
        if (item is null) return;
        string copy = Evaluation?.Values.GetValueOrDefault(label)?.Kind == GeometryKind.Point
            ? ConstructionDocument.NextPointLabel(Document.State.Objects)
            : ConstructionDocument.NextLabel(Document.State.Objects, label.Length <= 32 ? label + "_" : "g");
        ExecuteInGraphics($"{copy}={item.Definition}", created => created with
        {
            Color = item.Color, LineWidth = item.LineWidth, Opacity = item.Opacity, ShowLabel = item.ShowLabel,
            LineStyle = item.LineStyle, PointStyle = item.PointStyle, PointSize = item.PointSize, LabelMode = item.LabelMode, Caption = item.Caption,
            Image = item.Image,
        });
        SetStatus(Loc.T("modules.geometry.contextMenu.createdObject", copy));
    }

    private async Task RenameObjectAsync(string label)
    {
        var item = Document.State.Objects.FirstOrDefault(candidate => candidate.Label == label);
        if (item is null || _root.XamlRoot is null) return;
        var name = new TextBox { Header = Loc.T("modules.geometry.contextMenu.newName"), Text = item.Label, MaxLength = 40, MinWidth = 220 };
        var dialog = new ContentDialog
        {
            XamlRoot = _root.XamlRoot, Title = Loc.T("modules.geometry.contextMenu.renameTitle"), Content = name, RequestedTheme = _root.ActualTheme,
            PrimaryButtonText = Loc.T("modules.geometry.contextMenu.renameAction"), CloseButtonText = Loc.T("modules.geometry.contextMenu.cancel"), DefaultButton = ContentDialogButton.Primary,
        };
        void UpdateName() => dialog.IsPrimaryButtonEnabled = MathSyntax.Identifier(name.Text.Trim())
            && name.Text.Trim() is not ("x" or "y" or "z")
            && !Document.State.Objects.Any(candidate => candidate.Label == name.Text.Trim());
        name.TextChanged += (_, _) => UpdateName();
        name.Loaded += (_, _) => { name.Focus(FocusState.Programmatic); name.SelectAll(); };
        UpdateName();
        _renameDialog = dialog;
        try
        {
            LocalizedTypography.Apply(dialog);
            if (await dialog.ShowAsync() == ContentDialogResult.Primary && !_closed)
            {
                var current = Document.State.Objects.FirstOrDefault(candidate => candidate.Id == item.Id);
                if (current is not null) Document.Execute($"Rename({current.Label},{name.Text.Trim()})");
            }
        }
        finally { _renameDialog = null; }
    }
}

