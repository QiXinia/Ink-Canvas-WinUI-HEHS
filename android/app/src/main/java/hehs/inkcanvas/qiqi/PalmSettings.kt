package hehs.inkcanvas.qiqi

import android.content.SharedPreferences
import android.os.Build
import android.view.Gravity
import android.view.MotionEvent
import hehs.inkcanvas.qiqi.board.BoardPalmMode
import hehs.inkcanvas.qiqi.board.BoardPalmOptions
import hehs.inkcanvas.qiqi.board.PalmCalibration
import hehs.inkcanvas.qiqi.board.TouchScreenProfile
import hehs.inkcanvas.qiqi.board.touchContact
import org.json.JSONObject

private const val PEN_PRIORITY = "gesture.penPriority"
private const val PALM_MODE = "gesture.palmMode"
private const val CALIBRATION = "gesture.palmCalibration"

internal fun SharedPreferences.boardPalmOptions(): BoardPalmOptions {
    val calibration = getString(CALIBRATION, null)?.let { saved ->
        runCatching {
            val values = JSONObject(saved)
            val screen = TouchScreenProfile(values.getString("input"), values.getInt("display"), values.getInt("short"),
                values.getInt("long"), values.getInt("dpi"))
            val threshold = values.getDouble("threshold").toFloat()
            require(screen.inputDescriptor.isNotBlank() && screen.displayId >= 0 && screen.shortEdge > 0 &&
                screen.longEdge >= screen.shortEdge && screen.densityDpi > 0 && threshold.isFinite() && threshold > 0f)
            PalmCalibration(screen, threshold)
        }.getOrNull()
    }
    val selected = BoardPalmMode.entries.firstOrNull { it.name == getString(PALM_MODE, null) } ?: BoardPalmMode.REJECT
    val mode = if (selected == BoardPalmMode.CALIBRATED_ERASE && calibration == null) BoardPalmMode.REJECT else selected
    return BoardPalmOptions(getBoolean(PEN_PRIORITY, true), mode, calibration)
}

internal fun BoardMenus.palmSettingsRows(back: () -> Unit): List<SettingsRow> = buildList {
    val prefs = host.preferences
    val group = "settings.touch.section.adaptation"
    add(SettingsRow(SettingsPage.TOUCH, "settings.touch.penPriority.title", PEN_PRIORITY, group = group) {
        toggle(tr("settings.touch.penPriority.title"), board.palmOptions.penPriority) {
            prefs.edit().putBoolean(PEN_PRIORITY, it).apply()
            board.palmOptions = prefs.boardPalmOptions()
        }
        text(tr("settings.touch.penPriority.note")).textSize = 12f
    })
    add(SettingsRow(SettingsPage.TOUCH, "settings.touch.palm.title", PALM_MODE, group = group) {
        command(option("settings.touch.palm.title", "EraseTool") { palmModeMenu(back) },
            tr(board.palmOptions.mode.label), opensMenu = true)
    })
    add(SettingsRow(SettingsPage.TOUCH, "settings.touch.calibration.title", CALIBRATION, group = group) {
        command(option("settings.touch.calibration.title", "FitPage") { palmCalibration(back) }, opensMenu = true)
    })
}

private fun BoardMenus.palmModeMenu(back: () -> Unit) {
    host.sheet(tr("settings.touch.palm.title")) {
        parent(back)
        for (mode in BoardPalmMode.entries) command(InkChoice(tr(mode.label), selected = mode == board.palmOptions.mode) {
            if (mode == BoardPalmMode.CALIBRATED_ERASE && board.palmOptions.calibration == null) {
                palmCalibration { palmModeMenu(back) }
            } else {
                host.preferences.edit().putString(PALM_MODE, mode.name).apply()
                board.palmOptions = host.preferences.boardPalmOptions()
                dismiss()
                back()
            }
        }, opensMenu = mode == BoardPalmMode.CALIBRATED_ERASE && board.palmOptions.calibration == null)
        text(tr("settings.touch.palm.mobileHint"))
        command(option("settings.touch.calibration.title", "FitPage") { palmCalibration { palmModeMenu(back) } }, opensMenu = true)
    }
}

private fun BoardMenus.palmCalibration(back: () -> Unit) {
    val prefs = host.preferences
    host.sheet(tr("settings.touch.calibration.title")) {
        parent(back)
        val count = PalmCalibration.SAMPLES_PER_CONTACT
        val fingers = mutableListOf<Float>()
        val palms = mutableListOf<Float>()
        var screen: TouchScreenProfile? = null
        var ready: PalmCalibration? = null
        val heading = text(tr("dialogs.calibration.fingerInstruction", count))
        val pad = ui.label(tr("dialogs.calibration.area"), 15f, ui.accent, true).apply {
            contentDescription = tr("dialogs.calibration.area")
            gravity = Gravity.CENTER
            minimumHeight = host.dp(if (host.layout.height < 400) 96 else 148)
            background = ui.round(ui.card, 10, ui.border)
            isClickable = true
        }
        add(pad)
        val status = text(tr("dialogs.calibration.waiting"))
        val apply = ui.action(tr("dialogs.calibration.apply"), "CheckMark", enabled = false, tinted = true) {
            val result = ready ?: return@action
            val data = result.screen
            val values = JSONObject().put("input", data.inputDescriptor).put("display", data.displayId)
                .put("short", data.shortEdge).put("long", data.longEdge).put("dpi", data.densityDpi)
                .put("threshold", result.threshold.toDouble())
            prefs.edit().putString(CALIBRATION, values.toString()).apply()
            board.palmOptions = prefs.boardPalmOptions()
            dismiss()
            back()
        }
        add(apply)
        fun resetSamples() {
            fingers.clear()
            palms.clear()
            ready = null
            apply.isEnabled = false
            apply.alpha = .38f
            heading.text = tr("dialogs.calibration.fingerInstruction", count)
        }
        if (board.palmOptions.calibration != null) command(option("dialogs.common.reset", "Undo") {
            prefs.edit().remove(CALIBRATION).putString(PALM_MODE, BoardPalmMode.REJECT.name).apply()
            board.palmOptions = prefs.boardPalmOptions()
            dismiss()
            back()
        })
        var contactScreen: TouchScreenProfile? = null
        var peak = 0f
        var multiple = false
        var pointer = -1
        fun sample(event: MotionEvent, index: Int) {
            val contact = event.touchContact(pad, index) ?: return
            val value = contact.size ?: return
            if (contactScreen != null && contactScreen != contact.screen) {
                multiple = true
                return
            }
            contactScreen = contact.screen
            peak = maxOf(peak, value)
        }
        pad.setOnTouchListener { _, event ->
            if (ready != null) return@setOnTouchListener true
            when (event.actionMasked) {
                MotionEvent.ACTION_DOWN -> {
                    pad.parent?.requestDisallowInterceptTouchEvent(true)
                    multiple = event.getToolType(0) != MotionEvent.TOOL_TYPE_FINGER
                    peak = 0f
                    contactScreen = null
                    pointer = event.getPointerId(0)
                    if (!multiple) sample(event, 0)
                }
                MotionEvent.ACTION_POINTER_DOWN, MotionEvent.ACTION_CANCEL -> {
                    multiple = true
                    pad.parent?.requestDisallowInterceptTouchEvent(false)
                }
                MotionEvent.ACTION_MOVE -> if (!multiple) {
                    val index = event.findPointerIndex(pointer)
                    if (index >= 0) sample(event, index)
                }
                MotionEvent.ACTION_UP -> {
                    pad.parent?.requestDisallowInterceptTouchEvent(false)
                    pad.performClick()
                    val source = contactScreen
                    val cancelled = Build.VERSION.SDK_INT >= 33 && event.flags and MotionEvent.FLAG_CANCELED != 0
                    when {
                        cancelled || multiple || event.getPointerId(0) != pointer -> status.text = tr("dialogs.calibration.invalid")
                        source == null || peak <= 0f -> status.text = tr("settings.touch.palm.mobileUnavailable")
                        screen != null && screen != source -> {
                            screen = null
                            resetSamples()
                            status.text = tr("dialogs.calibration.invalid")
                        }
                        else -> {
                            screen = source
                            if (fingers.size < count) fingers += peak else palms += peak
                            if (fingers.size < count) status.text = tr("dialogs.calibration.writingProgress", fingers.size, count, "")
                            else if (palms.size < count) {
                                heading.text = tr("dialogs.calibration.palmProgress", palms.size, count)
                                status.text = tr("dialogs.calibration.waiting")
                            } else {
                                val threshold = PalmCalibration.threshold(fingers, palms)
                                if (threshold == null) {
                                    resetSamples()
                                    status.text = tr("dialogs.calibration.tooClose", "")
                                } else {
                                    ready = PalmCalibration(source, threshold)
                                    apply.isEnabled = true
                                    apply.alpha = 1f
                                    status.text = tr("dialogs.calibration.complete", "%.1f".format(threshold))
                                }
                            }
                        }
                    }
                }
            }
            true
        }
    }
}
