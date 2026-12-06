using System.Runtime.InteropServices;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Localization;
using InkCanvas.Host.Contracts;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace InkCanvas.App.Views;

public sealed partial class SettingsWindow
{
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    private static bool HasTouch => (GetSystemMetrics(94 /* SM_DIGITIZER */) & 0x80) != 0 && (GetSystemMetrics(94) & 3) != 0;
    private static bool HasComClass(string name)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(name + "\\CLSID");
            return key?.GetValue(null) is string;
        }
        catch { return false; }
    }
    private string TouchRequirement() => HasTouch ? null : Loc.T("settings.require.touch");
    private string PresentationRequirement() => !S.PowerPoint.PowerPointSupport ? Loc.T("settings.require.powerPoint")
        : HasComClass("PowerPoint.Application") || S.PowerPoint.IsSupportWPS && HasComClass("KWPP.Application")
            ? null : Loc.T("settings.require.powerPointCom");

    private string SaveDirectoryRequirement()
    {
        string path = S.Automation.AutoSavedStrokesLocation;
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) return Loc.T("settings.require.saveDir");
            if (!Directory.Exists(path)) return Loc.T("settings.require.saveDirMissing");
            if (Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar) == Path.GetPathRoot(path)?.TrimEnd(Path.DirectorySeparatorChar))
                return Loc.T("settings.require.saveDirRoot");
            return null;
        }
        catch { return Loc.T("settings.require.saveDirInvalid"); }
    }

    private UIElement RequireSetting(string settingId, UIElement element)
    {
        Func<string> requirement = settingId switch
        {
            "canvas.holdMilliseconds" or "canvas.recognizeRoundShapes" or "canvas.recognizePolygons"
                or "canvas.recognizeCube" or "canvas.recognizeAxes" or "canvas.autoAlign"
                => () => S.InkToShape.IsInkToShapeEnabled ? null : Loc.T("settings.require.inkToShape"),
            "canvas.alignmentAngle" => () => !S.InkToShape.IsInkToShapeEnabled ? Loc.T("settings.require.inkToShape")
                : !S.InkToShape.AutoAlign ? Loc.T("settings.require.autoAlign") : null,
            "startup.autoUpdateWithSilence" => () => _updater is null ? Loc.T("settings.require.updateService") : !S.Startup.IsAutoUpdate ? Loc.T("settings.require.autoUpdate") : null,
            "startup.autoUpdateWithSilenceStart" or "startup.autoUpdateWithSilenceEnd" => () => _updater is null ? Loc.T("settings.require.updateService")
                : !S.Startup.IsAutoUpdate || !S.Startup.IsAutoUpdateWithSilence ? Loc.T("settings.require.silentUpdate") : null,
            "update.check" or "update.versions" => () => _updater is null ? Loc.T("settings.require.updateServiceMain")
                : _updater.IsBusy ? Loc.T("settings.require.updateBusy") : null,
            "advanced.touchMultiplier" => () => !S.Advanced.IsSpecialScreen ? Loc.T("settings.require.specialScreen") : null,
            "gesture.multiTouch" or "startup.nibMode" or "advanced.quadIr" or "advanced.specialScreen" or "gesture.twoFingerRotateSelection" => TouchRequirement,
            "gesture.twoFingerZoom" or "gesture.twoFingerTranslate" or "gesture.twoFingerRotate" or "gesture.transformCenter" => () => TouchRequirement()
                ?? (S.Gesture.IsEnableMultiTouchMode && !S.Gesture.AutoSwitchTwoFingerGesture
                    ? Loc.T("settings.require.closeMultiTouch") : null),
            "powerpoint.support" => () => HasComClass("PowerPoint.Application") || HasComClass("KWPP.Application") ? null
                : Loc.T("settings.require.powerPointDesktop"),
            "powerpoint.wpsSupport" => () => HasComClass("KWPP.Application") ? null : Loc.T("settings.require.wpsDesktop"),
            "powerpoint.bottomArrows" or "powerpoint.bottomPage" or "powerpoint.sideArrows" or "powerpoint.sidePage"
                or "powerpoint.autoAnnotate" or "powerpoint.screenshot" or "powerpoint.saveInk" or "powerpoint.rememberPosition"
                or "powerpoint.hiddenSlides" or "powerpoint.autoPlay" or "powerpoint.hideInkInMouseMode" or "presentation.autoFoldOnShow" => PresentationRequirement,
            "powerpoint.fingerSlideNav" => () => PresentationRequirement() ?? TouchRequirement(),
            _ => null,
        };
        return requirement is null ? element : Require(element, requirement);
    }

    private UIElement Require(UIElement element, Func<string> reason)
    {
        if (element is not Border { Child: SettingsRow row }) return element;
        string description = row.Description;
        string originalHelp = AutomationProperties.GetHelpText(row.Editor);
        void Refresh()
        {
            string missing = reason();
            SetEnabled(row.Editor, missing is null);
            row.Description = missing is null ? description
                : string.IsNullOrEmpty(description) ? missing : description + "\n" + missing;
            AutomationProperties.SetHelpText(row.Editor, missing ?? originalHelp);
            ToolTipService.SetToolTip(row.Editor, missing);
        }
        Refresh();
        _refreshControls.Add(Refresh);
        return element;
    }

    private static void SetEnabled(FrameworkElement element, bool enabled)
    {
        if (element is Control control) control.IsEnabled = enabled;
        else if (element is Panel panel)
            foreach (var child in panel.Children.OfType<FrameworkElement>()) SetEnabled(child, enabled);
        else if (element is Border { Child: FrameworkElement child }) SetEnabled(child, enabled);
    }
}
