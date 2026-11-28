namespace InkCanvas.Core.Settings;

public static class AutomationPolicy
{
    public static bool HasForegroundFoldRules(AutomationSettings settings)
        => settings.IsAutoFoldInEasiNote || settings.IsAutoFoldInEasiNote3C || settings.IsAutoFoldInEasiCamera
            || settings.IsAutoFoldInSeewoPincoTeacher || settings.IsAutoFoldInHiteTouchPro || settings.IsAutoFoldInHiteCamera
            || settings.IsAutoFoldInWxBoardMain || settings.IsAutoFoldInOldZyBoard || settings.IsAutoFoldInMSWhiteboard;

    public static bool ShouldFold(AutomationSettings settings, string process, string title, int height, bool slideShow)
    {
        if (slideShow && settings.IsAutoFoldInPPTSlideShow) return true;
        bool Is(string name) => string.Equals(process, name, StringComparison.OrdinalIgnoreCase);
        if (Is("EasiNote"))
            return settings.IsAutoFoldInEasiNote3C || settings.IsAutoFoldInEasiNote
                && !(settings.IsAutoFoldInEasiNoteIgnoreDesktopAnno && string.IsNullOrEmpty(title) && height is >= 0 and < 500);
        if (Is("EasiCamera")) return settings.IsAutoFoldInEasiCamera;
        if (Is("BoardService") || Is("seewoPincoTeacher")) return settings.IsAutoFoldInSeewoPincoTeacher;
        if (Is("HiteTouchPro")) return settings.IsAutoFoldInHiteTouchPro;
        if (Is("HiteCamera")) return settings.IsAutoFoldInHiteCamera;
        if (Is("WxBoardMain")) return settings.IsAutoFoldInWxBoardMain;
        if (Is("MicrosoftWhiteboard")) return settings.IsAutoFoldInMSWhiteboard;
        return settings.IsAutoFoldInOldZyBoard && title is "WhiteBoard - DrawingWindow" or "InstantAnnotationWindow";
    }

    public static bool ShouldClearOnMouseMode(AutomationSettings automation, PowerPointSettings presentation, bool slideShow)
        => automation.IsAutoClearWhenExitingWritingMode && (!slideShow || !presentation.IsNoClearStrokeOnSelectWhenInPowerPoint);

    public static double CalibrationMultiplier(IReadOnlyList<double> samples, double targetWidth)
    {
        if (samples.Count == 0 || !double.IsFinite(targetWidth) || targetWidth <= 0) return 1;
        double sum = 0;
        for (int i = 0; i < samples.Count; i++) sum += samples[i];
        double average = sum / samples.Count;
        return double.IsFinite(average) && average > 0 ? Math.Clamp(targetWidth / average, .1, 5) : 1;
    }
}
