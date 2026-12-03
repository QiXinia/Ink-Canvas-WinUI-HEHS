using System.Text.Json;
using InkCanvas.Controls.Controls;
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
    private const string Page = "工具方案";
    private string _path;
    private Entry[] _entries = [];
    private IToolProfilesHost _host;

    public void Start(IModuleContext context)
    {
        _host = context.GetService<IToolProfilesHost>();
        context.RegisterCommand(new("open", Page, "保存和热切换书写配置", "\uF6B3"), () => { context.GetService<ICanvasToolsHost>().OpenSettingsPage(Page); return Task.CompletedTask; });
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
            "inkcanvas.tool-profiles.settings", Page, "\uE8B7", "教师 学科 配置 方案 切换 书写 画笔 手势",
            builder =>
            {
                builder.AddInfo("将当前画笔、橡皮、画布、手势和识别参数保存为方案。切换立即应用到可编辑画布，当前文档内容保留。");
                builder.AddView("管理与切换方案", CreateView, "新建 载入 更新 删除");
            })).Dispose);
    }

    private FrameworkElement CreateView()
    {
        var names = new ComboBox { MinWidth = 220, HorizontalAlignment = HorizontalAlignment.Stretch };
        var name = new TextBox { PlaceholderText = "输入新方案名称", MaxLength = 40 };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetName(names, "已有工具方案");
        AutomationProperties.SetName(name, "新方案名称");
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
                { status.Text = "操作失败 " + ex.Message; }
            };
            actions.Children.Add(button);
            return button;
        }
        var apply = ActionButton("应用", () =>
        {
            if (Selected() is not { } selected) return;
            status.Text = _host.Apply(selected.Tools) ? "已应用 " + selected.Name : "请先结束当前画布操作。";
        });
        ActionButton("另存当前", () =>
        {
            string title = name.Text.Trim();
            if (title.Length == 0 || _entries.Any(entry => string.Equals(entry.Name, title, StringComparison.CurrentCultureIgnoreCase)))
            { status.Text = "请输入不同的方案名称。"; return; }
            if (_entries.Length >= MaximumProfiles) { status.Text = $"最多保存 {MaximumProfiles} 套方案。"; return; }
            var item = new Entry(Guid.NewGuid(), title, _host.Capture());
            Save([.. _entries, item]);
            name.Text = "";
            RefreshItems(item.Id);
            status.Text = "已保存 " + title;
        });
        var replace = ActionButton("用当前更新", () =>
        {
            if (Selected() is not { } selected) return;
            var profile = _host.Capture();
            Save(_entries.Select(entry => entry.Id == selected.Id ? entry with { Tools = profile } : entry).ToArray());
            RefreshItems(selected.Id);
            status.Text = "已更新 " + selected.Name;
        });
        var delete = ActionButton("删除", () =>
        {
            if (Selected() is not { } selected) return;
            Save(_entries.Where(entry => entry.Id != selected.Id).ToArray());
            RefreshItems(null);
            status.Text = "已删除 " + selected.Name;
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
