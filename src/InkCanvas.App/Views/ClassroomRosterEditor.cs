using InkCanvas.App.Services;
using InkCanvas.Core.Localization;
using InkCanvas.Features.Tools;
using InkCanvas.Controls.Theming;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;

namespace InkCanvas.App.Views;

/// <summary>Shared roster editor for settings and the standalone classroom window.</summary>
internal sealed class ClassroomRosterEditor : Grid
{
    private readonly Window _owner;
    private readonly string _directory, _path;
    private readonly TextBox _box;
    private readonly TextBlock _status;
    private readonly List<Button> _actions = new();
    private string _origin = "";
    private bool _loaded, _closed, _busy;
    internal string RosterText { get => _box.Text; set => _box.Text = value; }
    internal bool IsBusy => _busy;
    internal bool HasChanges => _box.Text != _origin;
    internal event Action<IReadOnlyList<string>> Saved;

    internal ClassroomRosterEditor(Window owner, string directory)
    {
        _owner = owner; _directory = directory; _path = Path.Combine(directory, "Names.txt");
        RowSpacing = 16;
        RowDefinitions.Add(new() { Height = GridLength.Auto });
        RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new() { Height = GridLength.Auto });
        RowDefinitions.Add(new() { Height = GridLength.Auto });
        Children.Add(new TextBlock { Text = Loc.T("dialogs.roster.hint"),
            FontSize = 14, TextWrapping = TextWrapping.Wrap });
        _box = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, FontSize = 20,
            MinHeight = 220, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch };
        AutomationProperties.SetName(_box, Loc.T("dialogs.roster.accessible"));
        ScrollViewer.SetVerticalScrollBarVisibility(_box, ScrollBarVisibility.Auto);
        ScrollViewer.SetHorizontalScrollBarVisibility(_box, ScrollBarVisibility.Auto);
        Grid.SetRow(_box, 1); Children.Add(_box);
        _status = new TextBlock { FontSize = 14, TextWrapping = TextWrapping.Wrap };
        _box.TextChanged += (_, _) => UpdateStatus();
        Grid.SetRow(_status, 2); Children.Add(_status);
        var actions = new Grid { ColumnSpacing = 8 };
        Add(Loc.T("dialogs.roster.import"), "\uF433", () => _ = ImportAsync());
        Add(Loc.T("dialogs.roster.paste"), "\uF2D6", () => _ = PasteAsync());
        Add(Loc.T("dialogs.roster.save"), "\uF68A", () => _ = SaveAsync(), true);
        Grid.SetRow(actions, 3); Children.Add(actions);
        Loaded += async (_, _) =>
        {
            if (_loaded) return;
            _loaded = true;
            string initial = _box.Text;
            try
            {
                if (File.Exists(_path))
                {
                    string text = await File.ReadAllTextAsync(_path);
                    text = string.Join(Environment.NewLine, text.ReplaceLineEndings("\n").Split('\n').Select(name =>
                        name.Contains(',') || name.Contains('"') ? "\"" + name.Replace("\"", "\"\"") + "\"" : name));
                    if (!_closed && _box.Text == initial && initial.Length == 0) { _box.Text = text; _origin = text; }
                }
                if (!_closed) UpdateStatus();
            }
            catch { if (!_closed) _status.Text = Loc.T("dialogs.roster.readFailed"); }
        };

        void Add(string label, string glyph, Action action, bool primary = false)
        {
            int index = actions.ColumnDefinitions.Count;
            actions.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
            var button = new Button
            {
                FontSize = 16, MinHeight = 48, HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center, Padding = new Thickness(6),
            };
            if (primary) button.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
            AutomationProperties.SetName(button, label);
            ClassroomControls.SetButtonContent(button, label, glyph);
            button.Click += (_, _) => action();
            Grid.SetColumn(button, index); actions.Children.Add(button); _actions.Add(button);
        }
    }

    private void UpdateStatus() => _status.Text = Loc.T("dialogs.roster.count", ClassroomRoster.Parse(_box.Text).Count)
        + (HasChanges ? Loc.T("dialogs.roster.unsaved") : "");

    private void SetBusy(bool value)
    {
        _busy = value;
        _box.IsReadOnly = value;
        foreach (var action in _actions) action.IsEnabled = !value;
    }

    private async Task ImportAsync()
    {
        if (_busy || _closed) return;
        SetBusy(true);
        try
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
            foreach (string extension in new[] { ".txt", ".csv", ".tsv" }) picker.FileTypeFilter.Add(extension);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WindowChrome.GetHwnd(_owner));
            var file = await picker.PickSingleFileAsync();
            if (file is null || _closed) return;
            string text = ClassroomRoster.Decode(await File.ReadAllBytesAsync(file.Path));
            if (!_closed) _box.Text = string.Join(Environment.NewLine, ClassroomRoster.Parse(text));
        }
        catch (Exception ex) { if (!_closed) _status.Text = Loc.T("dialogs.roster.importFailed", ex.Message); }
        finally { if (!_closed) SetBusy(false); }
    }

    private async Task PasteAsync()
    {
        if (_busy || _closed) return;
        SetBusy(true);
        try
        {
            var data = Clipboard.GetContent();
            if (!data.Contains(StandardDataFormats.Text)) return;
            string text = await data.GetTextAsync();
            if (!_closed) _box.Text = string.Join(Environment.NewLine, ClassroomRoster.Parse(text));
        }
        catch { if (!_closed) _status.Text = Loc.T("dialogs.roster.clipboardFailed"); }
        finally { if (!_closed) SetBusy(false); }
    }

    internal async Task<bool> SaveAsync()
    {
        if (_busy || _closed) return false;
        SetBusy(true);
        string original = _box.Text;
        string temporary = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            string normalized = string.Join(Environment.NewLine, ClassroomRoster.Parse(original));
            Directory.CreateDirectory(_directory);
            await File.WriteAllTextAsync(temporary, normalized);
            File.Move(temporary, _path, overwrite: true);
            _origin = original;
            if (!_closed) { UpdateStatus(); _status.Text += Loc.T("dialogs.roster.savedSuffix"); Saved?.Invoke(ClassroomRoster.Load(_directory)); }
            return true;
        }
        catch (Exception ex) { if (!_closed) _status.Text = Loc.T("dialogs.roster.saveFailed", ex.Message); return false; }
        finally
        {
            if (!_closed) SetBusy(false);
            try { if (File.Exists(temporary)) File.Delete(temporary); } catch { }
        }
    }

    internal async Task<bool> ConfirmCloseAsync()
    {
        if (_busy) return false;
        if (!HasChanges) return true;
        var dialog = new ContentDialog { Title = Loc.T("dialogs.roster.confirmClose.title"), Content = Loc.T("dialogs.roster.confirmClose.message"),
            PrimaryButtonText = Loc.T("dialogs.roster.confirmClose.save"), SecondaryButtonText = Loc.T("dialogs.roster.confirmClose.discard"), CloseButtonText = Loc.T("dialogs.roster.confirmClose.cancel"),
            DefaultButton = ContentDialogButton.Primary, XamlRoot = XamlRoot };
        LocalizedTypography.Apply(dialog);
        var result = await dialog.ShowAsync();
        return result == ContentDialogResult.Secondary || result == ContentDialogResult.Primary && await SaveAsync();
    }

    internal void Close() => _closed = true;
}

