using InkCanvas.App.Services;
using InkCanvas.Controls.Controls;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Localization;
using InkCanvas.Core.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace InkCanvas.App.Views;

public sealed partial class SettingsWindow
{
    private void BuildGeneralSettings()
    {
        AddSection(Loc.T("settings.general.section.startup"));
        _content.Children.Add(ComboRow(Loc.T("settings.general.resume.title"), new[] { Loc.T("settings.general.resume.off"), Loc.T("settings.general.resume.auto"), Loc.T("settings.general.resume.remind") },
            () => (int)S.Resume.Whiteboard, value => S.Resume.Whiteboard = (ResumeBehavior)value));
        _content.Children.Add(InfoRow(Loc.T("settings.general.resume.note")));
        _content.Children.Add(ToggleRow(Loc.T("settings.general.autoStart.title"), () => Platform.System.AutoStartService.IsEnabled(),
            v => Platform.System.AutoStartService.SetEnabled(v, Environment.ProcessPath ?? "InkCanvas.exe")));
        _content.Children.Add(ToggleRow(Loc.T("settings.general.foldAtStartup.title"), () => S.Startup.IsFoldAtStartup,
            v => S.Startup.IsFoldAtStartup = v, note: Loc.T("settings.general.foldAtStartup.note")));
        _content.Children.Add(ToggleRow(Loc.T("settings.general.confirmExit.title"), () => S.Advanced.IsSecondConfimeWhenShutdownApp,
            value => S.Advanced.IsSecondConfimeWhenShutdownApp = value));
        AddSection(Loc.T("settings.general.section.appManagement"));
        _content.Children.Add(BuildTopCard());
    }

    private void BuildWritingSettings()
    {
        AddSection(Loc.T("settings.writing.section.pen"));
        AddStrokePreview(Loc.T("settings.writing.preview.title"), 148, PenPreviewAttributes);
        _content.Children.Add(ToggleRow(Loc.T("settings.writing.hardwarePressure.title"), () => S.Canvas.UseHardwarePressure,
            v => S.Canvas.UseHardwarePressure = v, note: Loc.T("settings.writing.hardwarePressure.note")));
        _content.Children.Add(ToggleRow(Loc.T("settings.writing.penTilt.title"), () => S.Canvas.UsePenTilt,
            v => S.Canvas.UsePenTilt = v));
        _content.Children.Add(ComboRow(Loc.T("settings.writing.inkStyle.title"), OriginalMenuCatalog.PenStyles,
            () => S.Canvas.InkStyle, i => S.Canvas.InkStyle = i, index => new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 12,
                Children = { new PenStyleIcon(index) { Width = 64, Height = 26 },
                    new TextBlock { Text = OriginalMenuCatalog.PenStyles[index],
                        VerticalAlignment = VerticalAlignment.Center } },
            }));
        _content.Children.Add(ComboRow(Loc.T("settings.writing.penNib.title"), OriginalMenuCatalog.PenNibs,
            () => (int)S.Canvas.PenNib, i => S.Canvas.PenNib = (InkCanvas.Core.Ink.PenNib)i));
        _content.Children.Add(ComboRow(Loc.T("settings.writing.pathMode.title"), new[]
            {
                Loc.T("settings.writing.pathMode.simple"),
                Loc.T("settings.writing.pathMode.curved"),
                Loc.T("settings.writing.pathMode.modeled"),
            }, () => (int)S.Canvas.StrokePathMode, i => S.Canvas.StrokePathMode = (StrokePathMode)i));
        _content.Children.Add(ComboRow(Loc.T("settings.writing.pressureCurve.title"), new[]
            {
                Loc.T("settings.writing.pressureCurve.linear"),
                Loc.T("settings.writing.pressureCurve.const"),
                Loc.T("settings.writing.pressureCurve.sqrt"),
                Loc.T("settings.writing.pressureCurve.cbrt"),
                Loc.T("settings.writing.pressureCurve.pow2"),
                Loc.T("settings.writing.pressureCurve.pow3"),
            }, () => (int)S.Canvas.PressureCurve, i => S.Canvas.PressureCurve = (PressureCurve)i));
        _content.Children.Add(SliderRow(Loc.T("settings.writing.pressureSensitivity.title"),
            () => Math.Round((S.Canvas.PressureSensitivity ?? 1.0) * 100), 50, 180,
            v => S.Canvas.PressureSensitivity = Math.Abs(v - 100) < 0.5 ? null : v / 100.0, 5, unit: "%", presets: new[] { 100d }));
        _content.Children.Add(SliderRow(Loc.T("settings.writing.pressureMin.title"),
            () => Math.Round((S.Canvas.PressureMinimum ?? 0.0) * 100), 0, 35,
            v => S.Canvas.PressureMinimum = v <= 0.5 ? null : v / 100.0, 5, unit: "%", presets: new[] { 0d }));
        _content.Children.Add(SliderRow(Loc.T("settings.writing.pressureMax.title"),
            () => Math.Round((S.Canvas.PressureMaximum ?? 1.0) * 100), 60, 100,
            v => S.Canvas.PressureMaximum = v >= 99.5 ? null : v / 100.0, 5, unit: "%", presets: new[] { 100d }));
        _content.Children.Add(ComboRow(Loc.T("settings.writing.smartScript.title"), new[]
            {
                Loc.T("settings.writing.smartScript.off"),
                Loc.T("settings.writing.smartScript.subtle"),
                Loc.T("settings.writing.smartScript.balanced"),
                Loc.T("settings.writing.smartScript.strong"),
            }, () => (int)S.Canvas.SmartScript, i => S.Canvas.SmartScript = (SmartScriptMode)i));
        _content.Children.Add(ComboRow(Loc.T("settings.writing.smartScript.style"), new[]
            {
                Loc.T("settings.writing.smartScript.styleNatural"),
                Loc.T("settings.writing.smartScript.stylePrint"),
                Loc.T("settings.writing.smartScript.styleRunning"),
                Loc.T("settings.writing.smartScript.styleSoftBrush"),
                Loc.T("settings.writing.smartScript.styleRounded"),
            }, () => (int)S.Canvas.SmartScriptStyle, i => S.Canvas.SmartScriptStyle = (SmartScriptStyle)i));
        _content.Children.Add(InfoRow(Loc.T("settings.writing.smartScript.note")));
        _content.Children.Add(SliderRow(Loc.T("settings.writing.smartScript.characterSpacing"),
            () => Math.Round((S.Canvas.SmartScriptCharacterSpacing ?? 1.0) * 100), 60, 180,
            v => S.Canvas.SmartScriptCharacterSpacing = v / 100.0, 5, unit: "%", presets: new[] { 100d }));
        _content.Children.Add(SliderRow(Loc.T("settings.writing.smartScript.lineSpacing"),
            () => Math.Round((S.Canvas.SmartScriptLineSpacing ?? 1.0) * 100), 80, 200,
            v => S.Canvas.SmartScriptLineSpacing = v / 100.0, 5, unit: "%", presets: new[] { 100d }));
        _content.Children.Add(ToggleRow(Loc.T("settings.writing.smartScript.straightenStrokes"),
            () => S.Canvas.SmartScriptStraightenStrokes ?? true, v => S.Canvas.SmartScriptStraightenStrokes = v));
        _content.Children.Add(ToggleRow(Loc.T("settings.writing.smartScript.alignLines"),
            () => S.Canvas.SmartScriptAlignLines ?? true, v => S.Canvas.SmartScriptAlignLines = v));
        _content.Children.Add(SliderRow(Loc.T("settings.writing.penWidth.title"),
            () => S.Canvas.InkWidth, 0.5, 15, v => S.Canvas.InkWidth = v, 0.5));
        _content.Children.Add(ToggleRow(Loc.T("settings.writing.cursor.title"), () => S.Canvas.IsShowCursor, value => S.Canvas.IsShowCursor = value));
        _content.Children.Add(ComboRow(Loc.T("settings.writing.prediction.title"), new[] { Loc.T("settings.writing.prediction.off"), Loc.T("settings.writing.prediction.light"), Loc.T("settings.writing.prediction.standard") },
            () => (int)S.Canvas.InkPrediction, value => S.Canvas.InkPrediction = (Core.Ink.InkPredictionMode)value));
        _content.Children.Add(ToggleRow(Loc.T("settings.writing.repairLift.title"), () => S.Canvas.RepairLiftHook,
            value => S.Canvas.RepairLiftHook = value));
        _content.Children.Add(ToggleRow(Loc.T("settings.writing.customPalette.title"), () => S.Canvas.EnableCustomColorPalette,
            value => S.Canvas.EnableCustomColorPalette = value,
            note: Loc.T("settings.writing.customPalette.note")));
        AddSection(Loc.T("settings.writing.section.highlighter"));
        AddStrokePreview(Loc.T("settings.writing.highlighterPreview.title"), 88, () =>
        {
            var attributes = _services.OverlayInk.GetDrawingAttributes(true);
            attributes.BaseWidth = (float)Math.Clamp(S.Canvas.HighlighterWidth ?? S.Canvas.InkWidth, .5, 60);
            attributes.HighlighterAlpha = (byte)Math.Clamp(S.Canvas.InkAlpha, 0, 255);
            if (S.Canvas.HighlighterColor is uint color) attributes.Color = InkColor.FromPackedArgb(color);
            return attributes;
        }, highlighter: true);
        _content.Children.Add(SliderRow(Loc.T("settings.writing.highlighterOpacity.title"), () => OriginalMenuCatalog.ToHighlighterOpacityPercent(S.Canvas.InkAlpha),
            0, 100, v => S.Canvas.InkAlpha = OriginalMenuCatalog.ToStoredHighlighterAlpha(v), unit: "%"));
        _content.Children.Add(SliderRow(Loc.T("settings.writing.highlighterWidth.title"), () => (S.Canvas.HighlighterWidth ?? S.Canvas.InkWidth) * 2,
            1, OriginalMenuCatalog.HighlighterWidthMaximum, v => S.Canvas.HighlighterWidth = v / 2));
        AddSection(Loc.T("settings.writing.section.inkWash"));
        AddStrokePreview(Loc.T("settings.writing.inkWashPreview.title"), 148, () =>
        {
            var attributes = PenPreviewAttributes();
            attributes.TaperKind = TaperKind.InkWash;
            attributes.BaseWidth = (float)Math.Clamp(S.Canvas.InkWashWidth, 1, 120);
            return attributes;
        });
        _content.Children.Add(SliderRow(Loc.T("settings.writing.inkWashWidth.title"), () => S.Canvas.InkWashWidth,
            1, 120, value => S.Canvas.InkWashWidth = value));
        _content.Children.Add(SliderRow(Loc.T("settings.writing.inkWashDryness.title"), () => Math.Round(S.Canvas.InkWash.Dryness * 100),
            0, 100, value => S.Canvas.InkWash = S.Canvas.InkWash with { Dryness = (float)(value / 100) }));
        _content.Children.Add(SliderRow(Loc.T("settings.writing.inkWashAngle.title"), () => S.Canvas.InkWash.Angle,
            0, 180, value => S.Canvas.InkWash = S.Canvas.InkWash with { Angle = (float)value }));
        _content.Children.Add(SliderRow(Loc.T("settings.writing.inkWashFlatness.title"), () => Math.Round(S.Canvas.InkWash.Flatness * 100),
            0, 90, value => S.Canvas.InkWash = S.Canvas.InkWash with { Flatness = (float)(value / 100) }));
        AddSection(Loc.T("settings.writing.section.eraser"));
        _content.Children.Add(ToggleRow(Loc.T("settings.writing.speedEraser.title"), () => S.Canvas.SpeedEraser,
            value => S.Canvas.SpeedEraser = value, note: Loc.T("settings.writing.speedEraser.note")));
        _content.Children.Add(SliderRow(Loc.T("settings.writing.eraserDiameter.title"), () => OriginalMenuCatalog.GetEraserDiameter(S.Canvas),
            OriginalMenuCatalog.EraserDiameterMinimum, OriginalMenuCatalog.EraserDiameterMaximum,
            value => S.Canvas.EraserDiameter = value, unit: " px"));
        _content.Children.Add(ComboRow(Loc.T("settings.writing.eraserMode.title"), OriginalMenuCatalog.EraserModes,
            () => S.Canvas.EraserType, i => S.Canvas.EraserType = i));
    }

    private StrokeAttributes PenPreviewAttributes()
    {
        var attributes = _services.OverlayInk.GetDrawingAttributes(false);
        attributes.PathMode = Enum.IsDefined(S.Canvas.StrokePathMode) ? S.Canvas.StrokePathMode : StrokePathMode.Simple;
        attributes.PressureCurve = Enum.IsDefined(S.Canvas.PressureCurve) ? S.Canvas.PressureCurve : PressureCurve.Linear;
        attributes.PressureCalibration = S.Canvas.GetPressureCalibration();
        attributes.InkWash = S.Canvas.InkWash.Normalize();
        attributes.BaseWidth = (float)(attributes.EffectiveTaper == TaperKind.InkWash
            ? Math.Clamp(S.Canvas.InkWashWidth, 1, 120)
            : Math.Clamp(S.Canvas.InkWidth, .5, 60));
        attributes.Color = S.Canvas.PenColor is uint color ? InkColor.FromPackedArgb(color) : AppServices.DefaultPenColor(S.Appearance.Theme);
        return attributes;
    }

    private void AddStrokePreview(string name, double height, Func<StrokeAttributes> getAttributes, bool highlighter = false)
    {
        if (_indexingSearch) return;
        var preview = new PenStrokePreview { PreviewHeight = height, HorizontalAlignment = HorizontalAlignment.Stretch };
        Accessible(preview, name);
        preview.ApplyTheme(BrushTheme);
        void Refresh() => preview.Update(getAttributes(), highlighter, S.Canvas.UseHardwarePressure, S.Canvas.UsePenTilt);
        Refresh();
        _refreshStrokePreviews.Add(Refresh);
        _refreshControls.Add(Refresh);
        _content.Children.Add(preview);
    }

    private void BuildCanvasSettings()
    {
        AddSection(Loc.T("settings.canvas.section.image"));
        _content.Children.Add(ToggleRow(Loc.T("settings.canvas.compress.title"), () => S.Canvas.IsCompressPicturesUploaded,
            v => S.Canvas.IsCompressPicturesUploaded = v));
        _content.Children.Add(ToggleRow(Loc.T("settings.canvas.hideInk.title"), () => S.Canvas.HideStrokeWhenSelecting,
            v => S.Canvas.HideStrokeWhenSelecting = v,
            note: Loc.T("settings.canvas.hideInk.note")));
        _content.Children.Add(ToggleRow(Loc.T("settings.canvas.whiteboard.title"), () => S.Canvas.UsingWhiteboard,
            v =>
            {
                S.Canvas.UsingWhiteboard = v;
                _services.Board.SetBackground(v ? InkCanvas.Features.Board.BoardBackground.White : InkCanvas.Features.Board.BoardBackground.Black);
            }));
        _content.Children.Add(ToggleRow(Loc.T("settings.canvas.autoClear.title"), () => S.Automation.IsAutoClearWhenExitingWritingMode,
            value => S.Automation.IsAutoClearWhenExitingWritingMode = value, note: Loc.T("settings.canvas.autoClear.note")));
        AddSection(Loc.T("settings.canvas.section.selection"));
        _content.Children.Add(ToggleRow(Loc.T("settings.canvas.fullRegion.title"), () => S.Canvas.RequireFullRegionSelection,
            v => S.Canvas.RequireFullRegionSelection = v,
            note: Loc.T("settings.canvas.fullRegion.note")));
        AddSection(Loc.T("settings.canvas.section.hold"));
        _content.Children.Add(ToggleRow(Loc.T("settings.canvas.inkToShape.title"), () => S.InkToShape.IsInkToShapeEnabled,
            v => S.InkToShape.IsInkToShapeEnabled = v));
        _content.Children.Add(SliderRow(Loc.T("settings.canvas.holdDelay.title"), () => S.InkToShape.HoldMilliseconds,
            300, 1500, v => S.InkToShape.HoldMilliseconds = (int)v, 50, settingId: "canvas.holdMilliseconds"));
        _content.Children.Add(ToggleRow(Loc.T("settings.canvas.roundShapes.title"), () => S.InkToShape.RecognizeRoundShapes,
            v => S.InkToShape.RecognizeRoundShapes = v, settingId: "canvas.recognizeRoundShapes"));
        _content.Children.Add(ToggleRow(Loc.T("settings.canvas.polygons.title"), () => S.InkToShape.RecognizePolygons,
            v => S.InkToShape.RecognizePolygons = v, note: Loc.T("settings.canvas.polygons.note"), settingId: "canvas.recognizePolygons"));
        _content.Children.Add(ToggleRow(Loc.T("settings.canvas.cube.title"), () => S.InkToShape.RecognizeCube,
            v => S.InkToShape.RecognizeCube = v, settingId: "canvas.recognizeCube"));
        _content.Children.Add(ToggleRow(Loc.T("settings.canvas.axes.title"), () => S.InkToShape.RecognizeAxes,
            v => S.InkToShape.RecognizeAxes = v, settingId: "canvas.recognizeAxes"));
        AddSection(Loc.T("settings.canvas.section.autoAlign"));
        _content.Children.Add(ToggleRow(Loc.T("settings.canvas.autoAlign.title"), () => S.InkToShape.AutoAlign,
            v => S.InkToShape.AutoAlign = v, note: Loc.T("settings.canvas.autoAlign.note"), settingId: "canvas.autoAlign"));
        _content.Children.Add(SliderRow(Loc.T("settings.canvas.alignAngle.title"), () => S.InkToShape.AlignmentAngle,
            1, 12, v => S.InkToShape.AlignmentAngle = v, 1, settingId: "canvas.alignmentAngle"));
    }

    private void BuildTouchSettings()
    {
        AddSection(Loc.T("settings.touch.section.transform"));
        _content.Children.Add(ToggleRow(Loc.T("settings.touch.penPriority.title"), () => S.Gesture.PenHasPriority,
            v => S.Gesture.PenHasPriority = v, note: Loc.T("settings.touch.penPriority.note")));
        _content.Children.Add(ComboRow(Loc.T("settings.touch.palm.title"), new[] { Loc.T("settings.touch.palm.eraseWhileWriting"), Loc.T("settings.touch.palm.globalLock"), Loc.T("settings.touch.palm.rejectOnly"), Loc.T("settings.touch.palm.off") },
            () => (int)(S.Gesture.PalmTouchMode ?? (S.Gesture.PalmErases ? Core.Input.PalmTouchMode.ExclusiveErase : Core.Input.PalmTouchMode.Reject)),
            value => S.Gesture.PalmTouchMode = (Core.Input.PalmTouchMode)value));
        _content.Children.Add(ComboRow(Loc.T("settings.touch.transformCenter.title"), new[]
            {
                Loc.T("settings.touch.transformCenter.canvas"), Loc.T("settings.touch.transformCenter.content"), Loc.T("settings.touch.transformCenter.gesture"),
            }, () => (int)S.Gesture.MatrixTransformCenterPoint,
            i => S.Gesture.MatrixTransformCenterPoint = (MatrixTransformCenterPointOptions)i, settingId: "gesture.transformCenter"));
        _content.Children.Add(Require(ToggleRow(Loc.T("settings.touch.autoTwoFinger.title"), () => S.Gesture.AutoSwitchTwoFingerGesture,
            value => S.Gesture.AutoSwitchTwoFingerGesture = value,
            note: Loc.T("settings.touch.autoTwoFinger.note")), TouchRequirement));
        _content.Children.Add(ToggleRow(Loc.T("settings.touch.twoFingerRotateSelection.title"), () => S.Gesture.IsEnableTwoFingerRotationOnSelection,
            v => S.Gesture.IsEnableTwoFingerRotationOnSelection = v,
            note: Loc.T("settings.touch.twoFingerRotateSelection.note"), settingId: "gesture.twoFingerRotateSelection"));
        _content.Children.Add(ToggleRow(Loc.T("settings.touch.multiTouch.title"), () => S.Gesture.IsEnableMultiTouchMode,
            v => S.Gesture.IsEnableMultiTouchMode = v, settingId: "gesture.multiTouch"));
        AddSection(Loc.T("settings.touch.section.twoFinger"));
        _content.Children.Add(ToggleRow(Loc.T("settings.touch.twoFingerZoom.title"), () => S.Gesture.IsEnableTwoFingerZoom,
            v => S.Gesture.IsEnableTwoFingerZoom = v, settingId: "gesture.twoFingerZoom"));
        _content.Children.Add(ToggleRow(Loc.T("settings.touch.twoFingerTranslate.title"), () => S.Gesture.IsEnableTwoFingerTranslate,
            v => S.Gesture.IsEnableTwoFingerTranslate = v, settingId: "gesture.twoFingerTranslate"));
        _content.Children.Add(ToggleRow(Loc.T("settings.touch.twoFingerRotate.title"), () => S.Gesture.IsEnableTwoFingerRotation,
            v => S.Gesture.IsEnableTwoFingerRotation = v, settingId: "gesture.twoFingerRotate"));
        AddSection(Loc.T("settings.touch.section.adaptation"));
        _content.Children.Add(ToggleRow(Loc.T("settings.touch.reconnect.title"), () => S.Gesture.ReconnectTouch,
            value => S.Gesture.ReconnectTouch = value, note: Loc.T("settings.touch.reconnect.note")));
        _content.Children.Add(ToggleRow(Loc.T("settings.touch.nibMode.title"), () => S.Startup.IsEnableNibMode,
            v => S.Startup.IsEnableNibMode = v, settingId: "startup.nibMode"));
        _content.Children.Add(InfoRow(Loc.T("settings.touch.specialScreen.info")));
        _content.Children.Add(ToggleRow(Loc.T("settings.touch.specialScreen.title"), () => S.Advanced.IsSpecialScreen,
            v => S.Advanced.IsSpecialScreen = v, settingId: "advanced.specialScreen"));
        _content.Children.Add(SliderRow(Loc.T("settings.touch.touchMultiplier.title"), () => S.Advanced.TouchMultiplier,
            0, 5, v => S.Advanced.TouchMultiplier = v, 0.01, settingId: "advanced.touchMultiplier"));
        _content.Children.Add(Require(ButtonRow(Loc.T("settings.touch.calibration.title"), Loc.T("settings.touch.calibration.note"),
            async () => await CalibrateTouchAsync(), Loc.T("settings.touch.calibration.start")), () => TouchRequirement()
                ?? (S.Advanced.IsSpecialScreen ? null : Loc.T("settings.require.specialScreen"))));
        AddSection(Loc.T("settings.touch.section.touchParams"));
        _content.Children.Add(SliderRow(Loc.T("settings.touch.nibBounds.title"), () => S.Advanced.NibModeBoundsWidth,
            1, 50, v => S.Advanced.NibModeBoundsWidth = (int)v));
        _content.Children.Add(SliderRow(Loc.T("settings.touch.fingerBounds.title"), () => S.Advanced.FingerModeBoundsWidth,
            1, 50, v => S.Advanced.FingerModeBoundsWidth = (int)v));
        _content.Children.Add(SliderRow(Loc.T("settings.touch.nibThreshold.title"), () => S.Advanced.NibModeBoundsWidthThresholdValue,
            0, 10, v => S.Advanced.NibModeBoundsWidthThresholdValue = v, 0.01));
        _content.Children.Add(SliderRow(Loc.T("settings.touch.fingerThreshold.title"), () => S.Advanced.FingerModeBoundsWidthThresholdValue,
            0, 10, v => S.Advanced.FingerModeBoundsWidthThresholdValue = v, 0.01));
        _content.Children.Add(SliderRow(Loc.T("settings.touch.nibEraserSize.title"), () => S.Advanced.NibModeBoundsWidthEraserSize,
            0.01, 10, v => S.Advanced.NibModeBoundsWidthEraserSize = v, 0.01));
        _content.Children.Add(SliderRow(Loc.T("settings.touch.fingerEraserSize.title"), () => S.Advanced.FingerModeBoundsWidthEraserSize,
            0.01, 10, v => S.Advanced.FingerModeBoundsWidthEraserSize = v, 0.01));
        _content.Children.Add(ToggleRow(Loc.T("settings.touch.quadIr.title"), () => S.Advanced.IsQuadIR,
            v => S.Advanced.IsQuadIR = v, note: Loc.T("settings.touch.quadIr.note"), settingId: "advanced.quadIr"));
        _content.Children.Add(ToggleRow(Loc.T("settings.touch.edgeGesture.title"), () => S.Advanced.IsEnableEdgeGestureUtil,
            v => S.Advanced.IsEnableEdgeGestureUtil = v));
        _content.Children.Add(InfoRow(Loc.T("settings.touch.paramsInfo")));
        AddSection(Loc.T("settings.touch.section.multiDisplay"));
        BuildDisplaySettings();
    }

    private void BuildAppearanceSettings()
    {
        _content.Children.Add(LanguageRow());
        AddSection(Loc.T("settings.appearance.section.theme"));
        int[] themeMap = { 1, 2, 0 };
        _content.Children.Add(ComboRow(Loc.T("settings.appearance.colorTheme.title"), OriginalMenuCatalog.ThemeOptions,
            () => Array.IndexOf(themeMap, S.Appearance.Theme), i => S.Appearance.Theme = themeMap[i]));
        _content.Children.Add(ToggleRow(Loc.T("settings.appearance.floatBarText.title"), () => S.Appearance.IsEnableDisPlayFloatBarText,
            v => S.Appearance.IsEnableDisPlayFloatBarText = v));
        _content.Children.Add(ToggleRow(Loc.T("settings.appearance.floatBarColor.title"), () => S.Appearance.IsColorfulViewboxFloatingBar,
            v => S.Appearance.IsColorfulViewboxFloatingBar = v));
        _content.Children.Add(ToggleRow(Loc.T("settings.appearance.autoDismiss.title"), () => S.Appearance.AutoDismissAnnotationToolPanels,
            v => S.Appearance.AutoDismissAnnotationToolPanels = v,
            note: Loc.T("settings.appearance.autoDismiss.note")));
        AddSection(Loc.T("settings.appearance.section.size"));
        _content.Children.Add(SliderRow(Loc.T("settings.appearance.bottomMargin.title"), () => S.Appearance.FloatingBarBottomMargin,
            0, 200, v => S.Appearance.FloatingBarBottomMargin = v, presets: new[] { 100d },
            presetsLabel: Loc.T("settings.appearance.bottomMarginPresets.title"), formatPreset: v => Loc.T("settings.appearance.bottomMarginReset", v.ToString("0"))));
        _content.Children.Add(SliderRow(Loc.T("settings.appearance.floatBarScale.title"), () => S.Appearance.FloatingBarScale,
            50, 150, v => S.Appearance.FloatingBarScale = v, presets: new[] { 80d, 90d, 100d, 110d, 125d }, presetsLabel: Loc.T("settings.appearance.floatBarScalePresets.title")));
        _content.Children.Add(SliderRow(Loc.T("settings.appearance.boardScale.title"), () => S.Appearance.BlackboardScale,
            50, 150, v => S.Appearance.BlackboardScale = v, presets: new[] { 80d, 90d, 100d, 110d, 125d }, presetsLabel: Loc.T("settings.appearance.boardScalePresets.title")));
        AddSection(Loc.T("settings.appearance.section.buttons"));
        _content.Children.Add(ToggleRow(Loc.T("settings.appearance.transparentBackground.title"), () => S.Appearance.IsTransparentButtonBackground,
            v => S.Appearance.IsTransparentButtonBackground = v));
        _content.Children.Add(ToggleRow(Loc.T("settings.appearance.regularIcons.title"), () => S.Appearance.IsIconRegularStyle,
            v => S.Appearance.IsIconRegularStyle = v));
        _content.Children.Add(ToggleRow(Loc.T("settings.appearance.exitButton.title"), () => S.Appearance.IsShowExitButton,
            v => S.Appearance.IsShowExitButton = v));
        _content.Children.Add(ToggleRow(Loc.T("settings.appearance.eraserButton.title"), () => S.Appearance.IsShowEraserButton,
            v => S.Appearance.IsShowEraserButton = v));
        _content.Children.Add(ToggleRow(Loc.T("settings.appearance.hideButton.title"), () => S.Appearance.IsShowHideControlButton,
            v => S.Appearance.IsShowHideControlButton = v));
        _content.Children.Add(ToggleRow(Loc.T("settings.appearance.lrSwitch.title"), () => S.Appearance.IsShowLRSwitchButton,
            v => S.Appearance.IsShowLRSwitchButton = v));
        _content.Children.Add(ToggleRow(Loc.T("settings.appearance.fingerModeButton.title"), () => S.Appearance.IsShowModeFingerToggleSwitch,
            v => S.Appearance.IsShowModeFingerToggleSwitch = v));
        _content.Children.Add(ToggleRow(Loc.T("settings.appearance.nibModeToggler.title"), () => S.Appearance.IsEnableDisPlayNibModeToggler,
            value => S.Appearance.IsEnableDisPlayNibModeToggler = value));
        AddSection(Loc.T("settings.appearance.section.autoFold"));
        _content.Children.Add(ToggleRow(Loc.T("settings.appearance.autoFold.easiNote"), () => S.Automation.IsAutoFoldInEasiNote,
            v => S.Automation.IsAutoFoldInEasiNote = v));
        _content.Children.Add(Require(ToggleRow(Loc.T("settings.appearance.autoFold.easiNoteIgnore"), () => S.Automation.IsAutoFoldInEasiNoteIgnoreDesktopAnno,
            value => S.Automation.IsAutoFoldInEasiNoteIgnoreDesktopAnno = value,
            note: Loc.T("settings.appearance.autoFold.easiNoteIgnore.note")), () =>
                S.Automation.IsAutoFoldInEasiNote ? null : Loc.T("settings.require.easiNoteFold")));
        _content.Children.Add(ToggleRow(Loc.T("settings.appearance.autoFold.easiCamera"), () => S.Automation.IsAutoFoldInEasiCamera,
            v => S.Automation.IsAutoFoldInEasiCamera = v));
        _content.Children.Add(ToggleRow(Loc.T("settings.appearance.autoFold.easiNote3C"), () => S.Automation.IsAutoFoldInEasiNote3C,
            value => S.Automation.IsAutoFoldInEasiNote3C = value));
        _content.Children.Add(ToggleRow(Loc.T("settings.appearance.autoFold.seewoPinco"), () => S.Automation.IsAutoFoldInSeewoPincoTeacher,
            v => S.Automation.IsAutoFoldInSeewoPincoTeacher = v));
        _content.Children.Add(ToggleRow(Loc.T("settings.appearance.autoFold.hiteTouch"), () => S.Automation.IsAutoFoldInHiteTouchPro,
            v => S.Automation.IsAutoFoldInHiteTouchPro = v));
        _content.Children.Add(ToggleRow(Loc.T("settings.appearance.autoFold.hiteCamera"), () => S.Automation.IsAutoFoldInHiteCamera, value => S.Automation.IsAutoFoldInHiteCamera = value));
        _content.Children.Add(ToggleRow(Loc.T("settings.appearance.autoFold.wxBoard"), () => S.Automation.IsAutoFoldInWxBoardMain, value => S.Automation.IsAutoFoldInWxBoardMain = value));
        _content.Children.Add(ToggleRow(Loc.T("settings.appearance.autoFold.zyBoard"), () => S.Automation.IsAutoFoldInOldZyBoard, value => S.Automation.IsAutoFoldInOldZyBoard = value));
        _content.Children.Add(ToggleRow(Loc.T("settings.appearance.autoFold.msWhiteboard"), () => S.Automation.IsAutoFoldInMSWhiteboard,
            v => S.Automation.IsAutoFoldInMSWhiteboard = v));
    }

    private void BuildPresentationSettings()
    {
        AddSection(Loc.T("settings.presentation.section.navigation"));
        _content.Children.Add(ToggleRow(Loc.T("settings.presentation.bottomArrows.title"), () => S.PowerPoint.IsShowBottomPPTNavigationPanel,
            v => S.PowerPoint.IsShowBottomPPTNavigationPanel = v, settingId: "powerpoint.bottomArrows"));
        _content.Children.Add(ToggleRow(Loc.T("settings.presentation.bottomPage.title"), () => S.PowerPoint.IsShowPPTNavigationBottom,
            v => S.PowerPoint.IsShowPPTNavigationBottom = v, settingId: "powerpoint.bottomPage"));
        _content.Children.Add(ToggleRow(Loc.T("settings.presentation.sideArrows.title"), () => S.PowerPoint.IsShowSidePPTNavigationPanel,
            v => S.PowerPoint.IsShowSidePPTNavigationPanel = v, settingId: "powerpoint.sideArrows"));
        _content.Children.Add(ToggleRow(Loc.T("settings.presentation.sidePage.title"), () => S.PowerPoint.IsShowPPTNavigationSides,
            v => S.PowerPoint.IsShowPPTNavigationSides = v, settingId: "powerpoint.sidePage"));
        AddSection(Loc.T("settings.presentation.section.presentation"));
        _content.Children.Add(ToggleRow(Loc.T("settings.presentation.powerPointSupport.title"), () => S.PowerPoint.PowerPointSupport,
            v => S.PowerPoint.PowerPointSupport = v, settingId: "powerpoint.support"));
        _content.Children.Add(ToggleRow(Loc.T("settings.presentation.wpsSupport.title"), () => S.PowerPoint.IsSupportWPS,
            v => { S.PowerPoint.IsSupportWPS = v; _services.Ppt.AllowWps = v; }, settingId: "powerpoint.wpsSupport"));
        _content.Children.Add(ToggleRow(Loc.T("settings.presentation.autoAnnotate.title"), () => S.PowerPoint.IsShowCanvasAtNewSlideShow,
            v => S.PowerPoint.IsShowCanvasAtNewSlideShow = v, settingId: "powerpoint.autoAnnotate"));
        _content.Children.Add(ToggleRow(Loc.T("settings.presentation.videoClick.title"), () => S.PowerPoint.VideoClickThrough,
            value => S.PowerPoint.VideoClickThrough = value, note: Loc.T("settings.presentation.videoClick.note")));
        UIElement hideInkInMouseMode = ToggleRow(Loc.T("settings.presentation.hideInkAfterAnnotation.title"), () => S.PowerPoint.HideStrokesAfterLeavingAnnotation,
            v => S.PowerPoint.HideStrokesAfterLeavingAnnotation = v,
            note: Loc.T("settings.presentation.hideInkAfterAnnotation.note"));
        if (hideInkInMouseMode is FrameworkElement row) row.Margin = new Thickness(24, 0, 0, 0);
        _content.Children.Add(hideInkInMouseMode);
        _content.Children.Add(Require(ToggleRow(Loc.T("settings.presentation.twoFingerInShow.title"), () => S.PowerPoint.IsEnableTwoFingerGestureInPresentationMode,
            value => S.PowerPoint.IsEnableTwoFingerGestureInPresentationMode = value), () => PresentationRequirement() ?? TouchRequirement()));
        _content.Children.Add(ToggleRow(Loc.T("settings.presentation.fingerSlideNav.title"), () => S.PowerPoint.IsEnableFingerGestureSlideShowControl,
            v => S.PowerPoint.IsEnableFingerGestureSlideShowControl = v, settingId: "powerpoint.fingerSlideNav"));
        _content.Children.Add(ToggleRow(Loc.T("settings.presentation.autoFoldOnShow.title"), () => S.Automation.IsAutoFoldInPPTSlideShow,
            v => S.Automation.IsAutoFoldInPPTSlideShow = v, settingId: "presentation.autoFoldOnShow"));
        AddSection(Loc.T("settings.presentation.section.save"));
        _content.Children.Add(ToggleRow(Loc.T("settings.presentation.screenshot.title"), () => S.PowerPoint.IsAutoSaveScreenShotInPowerPoint,
            v => S.PowerPoint.IsAutoSaveScreenShotInPowerPoint = v, settingId: "powerpoint.screenshot"));
        _content.Children.Add(ToggleRow(Loc.T("settings.presentation.saveInk.title"), () => S.PowerPoint.IsAutoSaveStrokesInPowerPoint,
            v => S.PowerPoint.IsAutoSaveStrokesInPowerPoint = v, settingId: "powerpoint.saveInk"));
        _content.Children.Add(ToggleRow(Loc.T("settings.presentation.rememberPosition.title"), () => S.PowerPoint.IsNotifyPreviousPage,
            v => S.PowerPoint.IsNotifyPreviousPage = v, settingId: "powerpoint.rememberPosition"));
        _content.Children.Add(ToggleRow(Loc.T("settings.presentation.hiddenSlides.title"), () => S.PowerPoint.IsNotifyHiddenPage,
            v => S.PowerPoint.IsNotifyHiddenPage = v, settingId: "powerpoint.hiddenSlides"));
        _content.Children.Add(ToggleRow(Loc.T("settings.presentation.autoPlay.title"), () => S.PowerPoint.IsNotifyAutoPlayPresentation,
            v => S.PowerPoint.IsNotifyAutoPlayPresentation = v, settingId: "powerpoint.autoPlay"));
        _content.Children.Add(Require(ToggleRow(Loc.T("settings.presentation.noClearOnSelect.title"), () => S.PowerPoint.IsNoClearStrokeOnSelectWhenInPowerPoint,
            value => S.PowerPoint.IsNoClearStrokeOnSelectWhenInPowerPoint = value,
            note: Loc.T("settings.presentation.noClearOnSelect.note")), () => PresentationRequirement()
                ?? (S.Automation.IsAutoClearWhenExitingWritingMode ? null : Loc.T("settings.require.autoClear"))));
    }

    private void BuildAboutSettings()
    {
        AddSection(Loc.T("settings.about.section.version"));
        _content.Children.Add(InfoRow(_updater is null
            ? Loc.T("settings.about.versionFallback")
            : Loc.T("settings.about.currentVersion", _updater.CurrentVersion)));
        _content.Children.Add(ButtonRow(Loc.T("settings.about.checkUpdate.title"), Loc.T("settings.about.checkUpdate.note"), async () =>
        {
            if (_updater is not null) await _updater.CheckAsync(interactive: true);
        }, settingId: "update.check"));
        _content.Children.Add(ButtonRow(Loc.T("settings.about.versions.title"), Loc.T("settings.about.versions.note"), async () =>
        { if (_updater is not null) await _updater.ShowVersionsAsync(); }, settingId: "update.versions"));
        _updateStatus = new TextBlock { Text = _updater?.Status ?? Loc.T("settings.update.notStarted"), TextWrapping = TextWrapping.Wrap };
        _content.Children.Add(Card(_updateStatus));
        AddSection(Loc.T("settings.about.section.autoUpdate"));
        _content.Children.Add(ToggleRow(Loc.T("settings.about.autoCheck.title"), () => S.Startup.IsAutoUpdate,
            v => S.Startup.IsAutoUpdate = v));
        _content.Children.Add(ToggleRow(Loc.T("settings.about.silent.title"), () => S.Startup.IsAutoUpdateWithSilence,
            v => S.Startup.IsAutoUpdateWithSilence = v,
            note: Loc.T("settings.about.silent.note"), settingId: "startup.autoUpdateWithSilence"));
        _content.Children.Add(ComboRow(Loc.T("settings.about.silentStart.title"), SilenceTimes,
            () => Array.IndexOf(SilenceTimes, S.Startup.AutoUpdateWithSilenceStartTime),
            i => S.Startup.AutoUpdateWithSilenceStartTime = SilenceTimes[i], settingId: "startup.autoUpdateWithSilenceStart"));
        _content.Children.Add(ComboRow(Loc.T("settings.about.silentEnd.title"), SilenceTimes,
            () => Array.IndexOf(SilenceTimes, S.Startup.AutoUpdateWithSilenceEndTime),
            i => S.Startup.AutoUpdateWithSilenceEndTime = SilenceTimes[i], settingId: "startup.autoUpdateWithSilenceEnd"));
        _content.Children.Add(InfoRow(Loc.T("settings.about.silent.info")));
        var extensions = _services.ExtensionUpdates;
        _content.Children.Add(ToggleRow(Loc.T("settings.about.extensionAutoUpdate.title"), () => S.Startup.IsAutoUpdateExtensions,
            enabled => S.Startup.IsAutoUpdateExtensions = enabled,
            note: Loc.T("settings.about.extensionAutoUpdate.note")));
        var pluginStatus = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var restartPlugins = new Button { Content = Loc.T("settings.about.restartPlugins"), MinHeight = 40 };
        restartPlugins.Click += (_, _) => RestartApp();
        var pluginActions = new StackPanel { Spacing = 8, Children = { pluginStatus, restartPlugins } };
        _content.Children.Add(Card(pluginActions));
        void RefreshPlugins()
        {
            pluginStatus.Text = extensions.Status;
            restartPlugins.Visibility = extensions.HasReadyInstall ? Visibility.Visible : Visibility.Collapsed;
            restartPlugins.IsEnabled = !extensions.IsBusy && _updater?.IsBusy != true;
        }
        RefreshPlugins();
        _refreshControls.Add(RefreshPlugins);
        AddSection(Loc.T("settings.about.section.appManagement"));
        _content.Children.Add(ButtonRow(Loc.T("settings.about.reset.title"), null, ResetSettings, Loc.T("settings.about.reset.action")));
        AddSection(Loc.T("settings.about.section.diagnostics"));
        _content.Children.Add(ToggleRow(Loc.T("settings.about.log.title"), () => S.Advanced.IsLogEnabled,
            v => S.Advanced.IsLogEnabled = v));
        AddSection(Loc.T("settings.about.section.help"));
        _content.Children.Add(ButtonRow(Loc.T("settings.about.guide.title"), Loc.T("settings.about.guide.note"), () => _workspace.SelectPage(Loc.T("settings.about.guide.title"))));
        _content.Children.Add(ButtonRow(Loc.T("settings.about.changelog.title"), Loc.T("settings.about.changelog.note"), () =>
        {
            var w = InfoWindow.OpenChangeLog(S.Appearance.Theme);
            w.Activate();
        }));

        AddSection(Loc.T("settings.about.section.license"));
        _content.Children.Add(InfoRow(Loc.T("settings.about.license.text")));
        _content.Children.Add(LinkRow("https://github.com/InkCanvas/Ink-Canvas-Artistry", Loc.T("settings.about.developer")));
        _content.Children.Add(LinkRow("https://github.com/WXRIW/Ink-Canvas", Loc.T("settings.about.originalDeveloper")));
        _content.Children.Add(InfoRow(Loc.T("settings.about.contributors")));
    }
}
