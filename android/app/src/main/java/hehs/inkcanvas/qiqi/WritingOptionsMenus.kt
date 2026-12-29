package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.board.InkTool
import hehs.inkcanvas.qiqi.board.PressureCalibration
import hehs.inkcanvas.qiqi.board.PressureCurve
import hehs.inkcanvas.qiqi.board.StrokePathMode
import kotlin.math.roundToInt

internal fun BoardMenus.pathModeSettings(back: () -> Unit) {
    host.sheet(tr("settings.writing.pathMode.title")) {
        parent(back)
        anchor = SheetAnchor.SETTINGS
        val sample = InkSamplePreview(host, ui.dark).apply {
            contentDescription = tr("controls.penStrokePreview.name")
            refresh(board.style(InkTool.PEN))
        }
        add(sample)
        choices(StrokePathMode.entries.map { mode ->
            option(mode.label, selected = board.writingOptions.path == mode) {
                board.writingOptions = board.writingOptions.copy(path = mode)
                savePreferences()
                pathModeSettings(back)
            }
        }, columns = 1)
    }
}

internal fun BoardMenus.pressureSettings(back: () -> Unit, target: WritingSetting? = null) {
    host.sheet(tr("settings.writing.pressureCurve.title")) {
        parent(back)
        val sample = InkSamplePreview(host, ui.dark, devicePressure = board.useHardwarePressure).apply {
            contentDescription = tr("controls.penStrokePreview.name")
            refresh(board.style(InkTool.PEN))
        }
        fun percent(value: Float) = (value * 100f).roundToInt()
        val calibration = board.writingOptions.calibration
        lateinit var showMin: (Int) -> Unit
        lateinit var showMax: (Int) -> Unit
        lateinit var showSensitivity: (Int) -> Unit
        fun update(next: PressureCalibration) {
            val normalized = next.normalized()
            board.writingOptions = board.writingOptions.copy(calibration = normalized)
            showMin(percent(normalized.min))
            showMax(percent(normalized.max))
            showSensitivity(percent(normalized.sensitivity))
            sample.refresh(board.style(InkTool.PEN))
            savePreferences()
        }
        mediaColumns({
            add(sample)
            choices(PressureCurve.entries.map { curve ->
                option(curve.label, selected = board.writingOptions.curve == curve) {
                    board.writingOptions = board.writingOptions.copy(curve = curve)
                    savePreferences()
                    pressureSettings(back, target)
                }
            }, columns = 2)
        }, {
            showSensitivity = setting(target?.key, WritingSetting.SENSITIVITY.key) { label ->
                slider(label, percent(calibration.sensitivity), 40..220, suffix = "%") {
                    update(board.writingOptions.calibration.copy(sensitivity = it / 100f))
                }
            }
            showMin = setting(target?.key, WritingSetting.MINIMUM.key) { label ->
                slider(label, percent(calibration.min), 0..45, suffix = "%") {
                    update(board.writingOptions.calibration.copy(min = it / 100f))
                }
            }
            showMax = setting(target?.key, WritingSetting.MAXIMUM.key) { label ->
                slider(label, percent(calibration.max), 15..100, suffix = "%") {
                    val max = it / 100f
                    val value = board.writingOptions.calibration
                    update(value.copy(min = minOf(value.min, (max - .15f).coerceAtLeast(0f)), max = max))
                }
            }
            command(InkChoice(tr("dialogs.common.reset"), "Undo") { update(PressureCalibration.DEFAULT) })
        })
    }
}
