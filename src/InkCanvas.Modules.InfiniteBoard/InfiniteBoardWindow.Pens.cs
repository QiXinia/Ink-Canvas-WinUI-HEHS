using InkCanvas.Controls.Controls;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Settings;
using InkCanvas.Ink;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace InkCanvas.Modules.InfiniteBoard;

internal sealed partial class InfiniteBoardWindow
{
    private CanvasBrush _hostPen, _hostHighlighter;
    private (CanvasBrush Brush, Guid? Id)? _pen, _highlighter;

    private void UpdateHostBrushes()
    {
        var canvas = _host.Settings.Canvas;
        var taper = OriginalMenuCatalog.ToTaperKind(canvas.InkStyle);
        var pen = new CanvasBrush(canvas.PenColor, (float)(taper == TaperKind.InkWash ? canvas.InkWashWidth : canvas.InkWidth),
            canvas.PenNib, taper, 255, 0, canvas.InkWash).Normalize(false);
        var highlighter = new CanvasBrush(canvas.HighlighterColor, (float)(canvas.HighlighterWidth ?? canvas.InkWidth),
            canvas.PenNib, TaperKind.None, (byte)Math.Clamp(canvas.InkAlpha, 0, 255), 0, InkWashBrushOptions.Default).Normalize(true);
        // A change made in the shared palette supersedes the workspace brush for that tool.
        if (_hostPen is not null && _hostPen != pen) _pen = null;
        if (_hostHighlighter is not null && _hostHighlighter != highlighter) _highlighter = null;
        _hostPen = pen;
        _hostHighlighter = highlighter;
    }

    private InkColor DefaultDrawingColor => IsDarkPaper ? InkColor.White : InkColor.Red;

    private void ApplyBrushConfiguration()
    {
        var pen = _pen?.Brush ?? _hostPen;
        var highlighter = _highlighter?.Brush ?? _hostHighlighter;
        var penColor = InkColor.FromPackedArgb(pen.Color ?? DefaultDrawingColor.PackedArgb);
        var highlighterColor = InkColor.FromPackedArgb(highlighter.Color ?? _hostPen.Color ?? DefaultDrawingColor.PackedArgb);
        Controller.ConfigurePenColors(penColor, highlighterColor);
        Controller.ConfigurePenWidths(pen.Taper == TaperKind.InkWash ? (float)Math.Clamp(_host.Settings.Canvas.InkWidth, .5, 60) : pen.Width,
            highlighter.Width);
        ApplyBrushDetails();
    }

    private void ApplyBrushDetails()
    {
        bool highlighter = Controller.Tool == InkTool.Highlighter;
        var brush = highlighter ? _highlighter?.Brush ?? _hostHighlighter : _pen?.Brush ?? _hostPen;
        var current = Controller.CurrentAttributes;
        current.Nib = brush.Nib;
        current.NibRotation = brush.Rotation;
        current.TaperKind = brush.Taper;
        current.InkWash = brush.InkWash;
        current.HighlighterAlpha = highlighter ? brush.Opacity : (_highlighter?.Brush ?? _hostHighlighter).Opacity;
        if (brush.Taper == TaperKind.InkWash) Controller.InkWashWidth = brush.Width;
    }

    private void UsePen(bool highlighter, CanvasBrush brush, Guid? id = null)
    {
        if (highlighter) _highlighter = (brush, id);
        else _pen = (brush, id);
        ApplyBrushConfiguration();
        Controller.Tool = highlighter ? InkTool.Highlighter : InkTool.Pen;
        ControllerChanged?.Invoke();
    }

    private AppBarButton CreatePenCommand()
    {
        var menu = new MenuFlyout();
        menu.Opening += (_, _) =>
        {
            menu.Items.Clear();
            var options = _preferences.Options;
            foreach (var pen in options.Pens)
            {
                var item = MenuItem(pen.Name, () => ChangeDocument(() => UsePen(pen.Highlighter, pen.Brush, pen.Id)));
                item.Icon = Icon(pen.Highlighter ? Glyphs.HighlightWpf : Glyphs.PenWpf);
                menu.Items.Add(item);
            }
            if (options.Pens.Length > 0) menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(MenuItem("编辑当前笔", () => _ = EditPenAsync(save: false)));
            var save = MenuItem("保存当前笔为常用笔", () => _ = EditPenAsync(save: true));
            save.IsEnabled = options.Pens.Length < InfiniteBoardPreferences.MaxPens;
            menu.Items.Add(save);
            var manage = MenuItem("管理常用笔", () => _ = ManagePensAsync());
            manage.IsEnabled = options.Pens.Length > 0;
            menu.Items.Add(manage);
            var reset = MenuItem("恢复全局笔设置", () => ChangeDocument(() =>
            {
                _pen = _highlighter = null;
                ApplyBrushConfiguration();
                ControllerChanged?.Invoke();
            }));
            reset.IsEnabled = _pen.HasValue || _highlighter.HasValue;
            menu.Items.Add(reset);
        };
        return new AppBarButton { Label = "常用笔", Icon = Icon(Glyphs.Pen), Flyout = menu };
    }

    private async Task ManagePensAsync()
    {
        if (!CanChangeCanvas || _preferences.Options.Pens is not { Length: > 0 } pens) return;
        var options = _preferences.Options;
        var list = new ListView { SelectionMode = ListViewSelectionMode.Single, MaxHeight = 320 };
        AutomationProperties.SetName(list, "常用笔列表");
        foreach (var pen in pens)
        {
            var description = $"{pen.Name} · {(pen.Highlighter ? "荧光笔" : "画笔")}"
                + (options.StartupPen == pen.Id ? " · 启动时使用" : "");
            var swatch = new InkColorBadge { Color = InkColor.FromPackedArgb(pen.Brush.Color ?? 0xff000000),
                VerticalAlignment = VerticalAlignment.Center };
            list.Items.Add(new ListViewItem
            {
                Tag = pen, MinHeight = 44,
                Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children =
                    { swatch, new TextBlock { Text = description, TextTrimming = TextTrimming.CharacterEllipsis } } },
            });
        }
        list.SelectedIndex = 0;
        var dialog = CreateEditor("管理常用笔", list);
        dialog.PrimaryButtonText = "编辑";
        dialog.SecondaryButtonText = "删除";
        dialog.CloseButtonText = "关闭";
        list.SelectionChanged += (_, _) => dialog.IsPrimaryButtonEnabled = dialog.IsSecondaryButtonEnabled = list.SelectedIndex >= 0;
        bool delete = false;
        dialog.SecondaryButtonClick += (_, _) => delete = true;
        bool edit = await ShowEditorAsync(dialog);
        if (_closed || (list.SelectedItem as ListViewItem)?.Tag is not FavoritePen selected) return;
        if (edit) await EditPenAsync(true, selected);
        else if (delete)
            SaveOptions(options with { Pens = pens.Where(pen => pen.Id != selected.Id).ToArray(),
                StartupPen = options.StartupPen == selected.Id ? null : options.StartupPen });
    }

    private async Task EditPenAsync(bool save, FavoritePen existing = null)
    {
        if (!CanChangeCanvas) return;
        var options = _preferences.Options;
        if (save && existing is null && options.Pens.Length >= InfiniteBoardPreferences.MaxPens) return;
        bool highlighter = existing?.Highlighter ?? Controller.Tool == InkTool.Highlighter;
        var attributes = Controller.GetDrawingAttributes(highlighter);
        var brush = existing?.Brush ?? new CanvasBrush(attributes.Color.PackedArgb, attributes.BaseWidth, attributes.Nib,
            attributes.EffectiveTaper, attributes.HighlighterAlpha, attributes.NibRotation, attributes.InkWash).Normalize(highlighter);
        var panel = new StackPanel { Spacing = 8 };
        var name = new TextBox { MaxLength = InfiniteBoardPreferences.MaxPenName, Text = existing?.Name ?? "" };
        if (save) Row("名称", name, 210);
        var color = new ColorSetting("笔迹颜色", brush.Color ?? DefaultDrawingColor.PackedArgb);
        var nib = new ComboBox { ItemsSource = OriginalMenuCatalog.PenNibs, SelectedIndex = (int)brush.Nib };
        var style = new ComboBox { ItemsSource = OriginalMenuCatalog.PenStyles, SelectedIndex = OriginalMenuCatalog.ToPenStyle(brush.Taper) };
        var width = Numeric(brush.Width, .5, CanvasBrush.MaxWidth(highlighter, brush.Taper), .5);
        double opacityPercent = Math.Max(1, Math.Round(brush.Opacity * 100d / 255));
        var opacity = Numeric(opacityPercent, 1, 100);
        Row("笔迹颜色", color.Visual);
        Row("笔尖", nib, 174);
        if (!highlighter) Row("笔锋", style, 174);
        Row("笔宽（DIP）", width, 112);
        if (highlighter) Row("不透明度（%）", opacity, 112);
        var preview = new PenStrokePreview { PreviewHeight = 68 };
        preview.ApplyTheme(DialogTheme);
        panel.Children.Add(preview);
        var startup = new CheckBox { Content = "启动无边画布时使用这支笔",
            IsChecked = existing is not null && existing.Id == options.StartupPen };
        if (save) panel.Children.Add(startup);

        CanvasBrush ReadBrush()
        {
            double percent = FiniteValue(opacity, opacityPercent);
            var taper = highlighter ? TaperKind.None : OriginalMenuCatalog.ToTaperKind(style.SelectedIndex);
            return (brush with
            {
                Color = color.EffectiveValue,
                Nib = nib.SelectedIndex == 1 ? PenNib.Ellipse45 : PenNib.Round,
                Taper = taper,
                Width = (float)FiniteValue(width, brush.Width),
                Opacity = highlighter && percent != opacityPercent ? (byte)Math.Round(percent * 255 / 100) : brush.Opacity,
            }).Normalize(highlighter);
        }
        void RefreshPreview() => preview.Update(ReadBrush().ToAttributes(highlighter), highlighter,
            Controller.UseHardwarePressure, Controller.UsePenTilt);
        color.Changed += RefreshPreview;
        nib.SelectionChanged += (_, _) => RefreshPreview();
        style.SelectionChanged += (_, _) =>
        {
            width.Maximum = CanvasBrush.MaxWidth(highlighter, OriginalMenuCatalog.ToTaperKind(style.SelectedIndex));
            RefreshPreview();
        };
        width.ValueChanged += (_, _) => RefreshPreview();
        opacity.ValueChanged += (_, _) => RefreshPreview();
        RefreshPreview();

        bool UniqueName() => name.Text.Trim() is { Length: > 0 } label
            && !options.Pens.Any(pen => pen.Id != existing?.Id && string.Equals(pen.Name, label, StringComparison.OrdinalIgnoreCase));
        string kind = highlighter ? "荧光笔" : "画笔";
        var dialog = CreateEditor((save ? existing is null ? "保存" : "编辑常用" : "编辑当前") + kind, SettingsScroll(panel));
        dialog.PrimaryButtonText = save ? "保存" : "应用";
        dialog.IsPrimaryButtonEnabled = !save || UniqueName();
        if (save)
        {
            var validation = new TextBlock { Text = "这个名称已用于另一支常用笔。", TextWrapping = TextWrapping.Wrap,
                Visibility = Visibility.Collapsed };
            panel.Children.Insert(1, validation);
            name.TextChanged += (_, _) =>
            {
                dialog.IsPrimaryButtonEnabled = UniqueName();
                validation.Visibility = !string.IsNullOrWhiteSpace(name.Text) && !dialog.IsPrimaryButtonEnabled
                    ? Visibility.Visible : Visibility.Collapsed;
            };
        }
        if (!await ShowEditorAsync(dialog)) return;
        var updatedBrush = ReadBrush();
        if (!save) { UsePen(highlighter, updatedBrush); return; }
        var saved = new FavoritePen(existing?.Id ?? Guid.NewGuid(), name.Text.Trim(), highlighter, updatedBrush);
        var next = options with
        {
            Pens = existing is null ? [.. options.Pens, saved] : options.Pens.Select(pen => pen.Id == saved.Id ? saved : pen).ToArray(),
            StartupPen = startup.IsChecked == true ? saved.Id : options.StartupPen == saved.Id ? null : options.StartupPen,
        };
        if (!SaveOptions(next)) return;
        if (existing is null) UsePen(highlighter, updatedBrush, saved.Id);
        else if (_pen?.Id == saved.Id || _highlighter?.Id == saved.Id)
        {
            if (highlighter) _highlighter = (updatedBrush, saved.Id);
            else _pen = (updatedBrush, saved.Id);
            ApplyBrushConfiguration();
            ControllerChanged?.Invoke();
        }

        void Row(string label, FrameworkElement control, double editorWidth = 0)
        {
            AutomationProperties.SetName(control, label);
            panel.Children.Add(new SettingsRow(label, control, DialogTheme, editorWidth: editorWidth));
        }
    }
}
