using System.Text.Json;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Localization;
using InkCanvas.Extensibility;
using InkCanvas.Host.Contracts;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace InkCanvas.Modules.ToolProfiles;

public sealed class ToolProfilesModule : IApplicationModule
{
    private sealed record Entry(Guid Id, string Name, ToolProfile Tools);
    private const int MaximumProfiles = 24;
    private static string Page => Loc.T("modules.other.toolProfiles.module.name");
    private string _path;
    private Entry[] _entries = [];
    private IToolProfilesHost _host;

    public void Start(IModuleContext context)
    {
        _host = context.GetService<IToolProfilesHost>();
        context.RegisterCommand(new("open", Page, Loc.T("modules.other.toolProfiles.command.description"), "\uF6B3"), () => { context.GetService<ICanvasToolsHost>().OpenSettingsPage(Page); return Task.CompletedTask; });
        _path = Path.Combine(context.GetService<ICanvasToolsHost>().DataDirectory, "PluginData", "inkcanvas.tool-profiles", "profiles.json");
        try
        {
            if (File.Exists(_path) && new FileInfo(_path).Length <= 512 * 1024)
                _entries = (JsonSerializer.Deserialize<Entry[]>(File.ReadAllBytes(_path)) ?? []).Where(entry => entry?.Tools is
                    { Canvas: not null, Gesture: not null, Recognition: not null } && entry.Id != Guid.Empty
                    && entry.Name is { Length: > 0 and <= 40 }).DistinctBy(entry => entry.Id).Take(MaximumProfiles).ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        context.RegisterCleanup(context.GetService<IModuleSettingsRegistry>().Register(new(
            "inkcanvas.tool-profiles.settings", Page, "\uE8B7", Loc.T("modules.other.toolProfiles.settings.keywords"),
            builder =>
            {
                builder.AddInfo(Loc.T("modules.other.toolProfiles.settings.info"));
                builder.AddView(Loc.T("modules.other.toolProfiles.settings.manage"), CreateView, Loc.T("modules.other.toolProfiles.settings.manageAliases"));
            })).Dispose);
    }

    private FrameworkElement CreateView()
    {
        var names = new ComboBox { MinWidth = 220, HorizontalAlignment = HorizontalAlignment.Stretch };
        var name = new TextBox { PlaceholderText = Loc.T("modules.other.toolProfiles.view.namePlaceholder"), MaxLength = 40 };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetName(names, Loc.T("modules.other.toolProfiles.view.existing"));
        AutomationProperties.SetName(name, Loc.T("modules.other.toolProfiles.view.newName"));
        var actions = new WrapPanel();
        var panel = new StackPanel { Spacing = 8, Children = { names, name, actions, status } };
        Entry Selected() => names.SelectedIndex is int index && index >= 0 && index < _entries.Length ? _entries[index] : null;

        Button ActionButton(string label, Action action)
        {
            var button = new Button { Content = label, MinHeight = 40 };
            button.Click += (_, _) =>
            {
                try { action(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                { status.Text = Loc.T("modules.other.toolProfiles.view.statusFailed", ex.Message); }
            };
            actions.Children.Add(button);
            return button;
        }
        var apply = ActionButton(Loc.T("modules.other.toolProfiles.view.apply"), () =>
        {
            if (Selected() is not { } selected) return;
            status.Text = _host.Apply(selected.Tools) ? Loc.T("modules.other.toolProfiles.view.applied", selected.Name) : Loc.T("modules.other.toolProfiles.view.finishFirst");
        });
        ActionButton(Loc.T("modules.other.toolProfiles.view.saveCurrent"), () =>
        {
            string title = name.Text.Trim();
            if (title.Length == 0 || _entries.Any(entry => string.Equals(entry.Name, title, StringComparison.CurrentCultureIgnoreCase)))
            { status.Text = Loc.T("modules.other.toolProfiles.view.duplicateName"); return; }
            if (_entries.Length >= MaximumProfiles) { status.Text = Loc.T("modules.other.toolProfiles.view.limit", MaximumProfiles); return; }
            var item = new Entry(Guid.NewGuid(), title, _host.Capture());
            Save([.. _entries, item]);
            name.Text = "";
            RefreshItems(item.Id);
            status.Text = Loc.T("modules.other.toolProfiles.view.saved", title);
        });
        var replace = ActionButton(Loc.T("modules.other.toolProfiles.view.updateCurrent"), () =>
        {
            if (Selected() is not { } selected) return;
            var profile = _host.Capture();
            Save(_entries.Select(entry => entry.Id == selected.Id ? entry with { Tools = profile } : entry).ToArray());
            RefreshItems(selected.Id);
            status.Text = Loc.T("modules.other.toolProfiles.view.updated", selected.Name);
        });
        var delete = ActionButton(Loc.T("modules.other.toolProfiles.view.delete"), () =>
        {
            if (Selected() is not { } selected) return;
            Save(_entries.Where(entry => entry.Id != selected.Id).ToArray());
            RefreshItems(null);
            status.Text = Loc.T("modules.other.toolProfiles.view.deleted", selected.Name);
        });
        names.SelectionChanged += (_, _) => apply.IsEnabled = replace.IsEnabled = delete.IsEnabled = Selected() is not null;
        RefreshItems(null);
        apply.IsEnabled = replace.IsEnabled = delete.IsEnabled = Selected() is not null;
        return panel;

        void RefreshItems(Guid? selected)
        {
            names.ItemsSource = _entries.Select(entry => entry.Name).ToArray();
            names.SelectedIndex = selected.HasValue ? Array.FindIndex(_entries, entry => entry.Id == selected) : _entries.Length > 0 ? 0 : -1;
        }
    }

    private void Save(Entry[] entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        string temporary = _path + ".tmp";
        File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(entries));
        File.Move(temporary, _path, overwrite: true);
        _entries = entries;
    }

    public void Stop() { }
}
