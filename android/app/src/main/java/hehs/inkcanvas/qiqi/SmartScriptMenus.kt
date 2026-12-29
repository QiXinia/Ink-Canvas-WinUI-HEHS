package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.board.SmartScriptMode
import hehs.inkcanvas.qiqi.board.SmartScriptEditResult
import hehs.inkcanvas.qiqi.board.SmartScriptSettings
import kotlin.math.roundToInt

internal fun BoardMenus.smartScript(selected: Boolean = false, back: (() -> Unit)? = null) {
    val key = if (selected) "controls.selectionToolbar.smartScript" else "settings.writing.smartScript.title"
    host.sheet(tr(key)) {
        parent(back)
        anchor = if (selected) SheetAnchor.TOOLS else SheetAnchor.SETTINGS
        val value = board.smartScriptSettings
        fun completed(result: SmartScriptEditResult) {
            val message = when (result) {
                SmartScriptEditResult.NO_CHANGE -> "app.smartScript.noChange"
                SmartScriptEditResult.WORK_LIMIT -> "app.smartScript.workLimit"
                SmartScriptEditResult.FAILED -> "app.smartScript.workFailed"
                SmartScriptEditResult.APPLIED, SmartScriptEditResult.CANCELLED -> return
            }
            host.message(tr(message))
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
            val comparison = SmartScriptComparison(ui, value)
            add(comparison)
            fun update(settings: SmartScriptSettings) {
                board.smartScriptSettings = settings
                comparison.refresh(settings)
                savePreferences()
            }
            choices(SmartScriptMode.entries.map { mode ->
                option(mode.label, selected = value.mode == mode) {
                    board.smartScriptSettings = board.smartScriptSettings.copy(mode = mode)
                    savePreferences()
                    smartScript(back = back)
                }
            }, columns = if (host.layout.tablet) 4 else 2)
            slider(tr("settings.writing.smartScript.characterSpacing"), (value.characterSpacing * 100f).roundToInt(),
                60..180, suffix = "%", inline = true) {
                update(board.smartScriptSettings.copy(characterSpacing = it / 100f))
            }
            slider(tr("settings.writing.smartScript.lineSpacing"), (value.lineSpacing * 100f).roundToInt(),
                80..200, suffix = "%", inline = true) {
                update(board.smartScriptSettings.copy(lineSpacing = it / 100f))
            }
            toggle(tr("settings.writing.smartScript.optimizeCjk"), value.optimizeCjk) {
                update(board.smartScriptSettings.copy(optimizeCjk = it))
            }
            toggle(tr("settings.writing.smartScript.straightenStrokes"), value.straighten) {
                update(board.smartScriptSettings.copy(straighten = it))
            }
            toggle(tr("settings.writing.smartScript.alignLines"), value.alignLines) {
                update(board.smartScriptSettings.copy(alignLines = it))
            }
            text(tr("settings.writing.smartScript.note"))
        }
    }
}
