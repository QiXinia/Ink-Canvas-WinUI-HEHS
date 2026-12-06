using System.Text.Json;
using InkCanvas.AnalyticGeometry.Construction;
using InkCanvas.Core.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace InkCanvas.Modules.AnalyticGeometry;

internal sealed class GeometryDisplaySettings
{
    private const int MinimumSize = 8, MaximumSize = 48;
    private readonly string _path;
    internal static string Page => Loc.T("modules.geometry.module.name");
    internal ConstructionTypography Typography { get; private set; } = ConstructionTypography.Default;
    internal event Action Changed;

    internal GeometryDisplaySettings(string directory = null)
    {
        if (directory is null) return;
        _path = Path.Combine(directory, "PluginData", "inkcanvas.analytic-geometry", "display.json");
        try
        {
            if (File.Exists(_path) && JsonSerializer.Deserialize<ConstructionTypography>(File.ReadAllText(_path)) is { } saved)
                Typography = new()
                {
                    LabelSize = Size(saved.LabelSize, ConstructionTypography.Default.LabelSize),
                    TextSize = Size(saved.TextSize, ConstructionTypography.Default.TextSize),
                    AxisSize = Size(saved.AxisSize, ConstructionTypography.Default.AxisSize),
                };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            Core.Diagnostics.FileLog.WriteLogToFile("解析几何显示设置读取失败：" + error.GetBaseException().Message);
        }
    }

    internal FrameworkElement CreateView()
    {
        var controls = new StackPanel { Spacing = 10 };
        var error = new InfoBar { Severity = InfoBarSeverity.Error, IsClosable = true };
        bool syncing = false;
        var label = FontSize(Loc.T("modules.geometry.display.objectLabelSize"), Typography.LabelSize);
        var text = FontSize(Loc.T("modules.geometry.display.textObjectSize"), Typography.TextSize);
        var axis = FontSize(Loc.T("modules.geometry.display.axisTickSize"), Typography.AxisSize);
        Bind(label, () => Typography.LabelSize, size => Typography with { LabelSize = size });
        Bind(text, () => Typography.TextSize, size => Typography with { TextSize = size });
        Bind(axis, () => Typography.AxisSize, size => Typography with { AxisSize = size });

        void Refresh()
        {
            syncing = true;
            try { label.Value = Typography.LabelSize; text.Value = Typography.TextSize; axis.Value = Typography.AxisSize; }
            finally { syncing = false; }
        }
        void Update(ConstructionTypography typography)
        {
            try { Save(typography); error.IsOpen = false; }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                error.Message = Loc.T("modules.geometry.display.saveFailed");
                error.IsOpen = true;
                Refresh();
            }
        }
        NumberBox FontSize(string title, float value)
        {
            var box = new NumberBox
            {
                Header = title, Value = value, Minimum = MinimumSize, Maximum = MaximumSize, SmallChange = 1,
                LargeChange = 4, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline, MaxWidth = 280,
                HorizontalAlignment = HorizontalAlignment.Left,
            };
            AutomationProperties.SetName(box, title);
            controls.Children.Add(box);
            return box;
        }
        void Bind(NumberBox box, Func<float> get, Func<float, ConstructionTypography> update)
        {
            box.ValueChanged += (_, args) =>
            {
                if (syncing || !double.IsFinite(args.NewValue)) return;
                Update(update(Size(args.NewValue, get())));
                Refresh();
            };
        }
        var reset = new Button { Content = Loc.T("modules.geometry.display.resetDefaults"), MinHeight = 40 };
        reset.Click += (_, _) => Update(ConstructionTypography.Default);
        controls.Children.Add(reset);
        controls.Children.Add(error);
        controls.Loaded += (_, _) => { Changed += Refresh; Refresh(); };
        controls.Unloaded += (_, _) => Changed -= Refresh;
        return controls;
    }

    private static float Size(double value, float fallback) => double.IsFinite(value)
        ? (float)Math.Clamp(Math.Round(value), MinimumSize, MaximumSize) : fallback;

    private void Save(ConstructionTypography typography)
    {
        if (Typography == typography) return;
        if (_path is not null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path));
            string pending = _path + ".tmp";
            try
            {
                File.WriteAllText(pending, JsonSerializer.Serialize(typography));
                File.Move(pending, _path, true);
            }
            finally { if (File.Exists(pending)) File.Delete(pending); }
        }
        Typography = typography;
        Changed?.Invoke();
    }
}
