package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.board.SmartScriptMode
import kotlin.math.roundToInt

internal fun BoardMenus.smartScript(selected: Boolean = false, back: (() -> Unit)? = null) {
    val key = if (selected) "controls.selectionToolbar.smartScript" else "settings.writing.smartScript.title"
    host.sheet(tr(key)) {
        parent(back)
        anchor = if (selected) SheetAnchor.TOOLS else SheetAnchor.SETTINGS
        val value = board.smartScriptSettings
        fun completed(changed: Boolean) {
            if (!changed) host.message(tr("app.smartScript.noChange"))
        }
        val applyKey = if (selected) "controls.selectionToolbar.smartScriptApply" else "app.smartScript.refinePage"
        primary(option(applyKey, "Assistant") {
            board.refineHandwriting(selected, ::completed)
        })
        if (selected) {
            val spacing = board.handwritingSpacing()
            section(tr("settings.writing.smartScript.characterSpacing"))
            choices(
                option("controls.selectionToolbar.charTighter", "FitWidth", spacing.characters == .85f) {
                    board.adjustHandwritingSpacing(.85f, null, ::completed)
                },
                option("controls.selectionToolbar.charStandard", selected = spacing.characters == null) {
                    board.adjustHandwritingSpacing(1f, null, ::completed)
                },
                option("controls.selectionToolbar.charWider", "ZoomIn", spacing.characters == 1.20f) {
                    board.adjustHandwritingSpacing(1.20f, null, ::completed)
                },
                columns = 3
            )
            section(tr("settings.writing.smartScript.lineSpacing"))
            choices(
                option("controls.selectionToolbar.lineTighter", "FitHeight", spacing.lines == .88f) {
                    board.adjustHandwritingSpacing(null, .88f, ::completed)
                },
                option("controls.selectionToolbar.lineStandard", selected = spacing.lines == null) {
                    board.adjustHandwritingSpacing(null, 1f, ::completed)
                },
                option("controls.selectionToolbar.lineWider", "ZoomIn", spacing.lines == 1.18f) {
                    board.adjustHandwritingSpacing(null, 1.18f, ::completed)
                },
                columns = 3
            )
        } else {
            divider()
            choices(SmartScriptMode.entries.map { mode ->
                option(mode.label, selected = value.mode == mode) {
                    board.smartScriptSettings = board.smartScriptSettings.copy(mode = mode)
                    savePreferences()
                    smartScript(back = back)
                }
            }, columns = 2)
            text(tr("settings.writing.smartScript.note"))
            slider(tr("settings.writing.smartScript.characterSpacing"), (value.characterSpacing * 100f).roundToInt(),
                60..180, suffix = "%") {
                board.smartScriptSettings = board.smartScriptSettings.copy(characterSpacing = it / 100f)
                savePreferences()
            }
            slider(tr("settings.writing.smartScript.lineSpacing"), (value.lineSpacing * 100f).roundToInt(),
                80..200, suffix = "%") {
                board.smartScriptSettings = board.smartScriptSettings.copy(lineSpacing = it / 100f)
                savePreferences()
            }
            toggle(tr("settings.writing.smartScript.straightenStrokes"), value.straighten) {
                board.smartScriptSettings = board.smartScriptSettings.copy(straighten = it)
                savePreferences()
            }
            toggle(tr("settings.writing.smartScript.alignLines"), value.alignLines) {
                board.smartScriptSettings = board.smartScriptSettings.copy(alignLines = it)
                savePreferences()
            }
        }
    }
}
