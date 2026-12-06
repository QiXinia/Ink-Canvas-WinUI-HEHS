using InkCanvas.Core.Localization;
using InkCanvas.Platform.System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace InkCanvas.App.Views;

public sealed partial class SettingsWindow
{
    private void BuildDisplaySettings()
    {
        S.Display ??= new();
        S.Display.EnabledDevices ??= new();
        var screens = ScreenService.All().OrderByDescending(screen => screen.IsPrimary).ThenBy(screen => screen.DeviceName).ToArray();
        var choices = new StackPanel { Spacing = 8 };
        var choiceHost = new UserControl { Content = choices };
        _content.Children.Add(ToggleRow(Loc.T("settings.display.all.title"), () => S.Display.AllDisplays, value =>
        {
            if (!value && S.Display.EnabledDevices.Count == 0)
                S.Display.EnabledDevices.AddRange(screens.Select(screen => screen.DeviceName));
            S.Display.AllDisplays = value;
            choiceHost.IsEnabled = !value;
        }, note: Loc.T("settings.display.all.note"), settingId: "display.all"));
        choiceHost.IsEnabled = !S.Display.AllDisplays;
        foreach (var screen in screens)
        {
            string device = screen.DeviceName;
            string label = device.Replace(@"\\.\", "") + (screen.IsPrimary ? Loc.T("settings.display.primary") : "")
                + $" · {screen.Bounds.Width} × {screen.Bounds.Height} · {screen.DpiScale:P0}";
            choices.Children.Add(Require(ToggleRow(label, () => S.Display.AllDisplays || S.Display.EnabledDevices.Contains(device, StringComparer.OrdinalIgnoreCase), value =>
            {
                S.Display.EnabledDevices.RemoveAll(item => string.Equals(item, device, StringComparison.OrdinalIgnoreCase));
                if (value) S.Display.EnabledDevices.Add(device);
            }), () => S.Display.AllDisplays ? Loc.T("settings.display.requireAllOff") : null));
        }
        _content.Children.Add(choiceHost);
        _content.Children.Add(InfoRow(Loc.T("settings.display.info")));
    }
}
