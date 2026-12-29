package hehs.inkcanvas.qiqi

import android.widget.TextView
import hehs.inkcanvas.qiqi.board.SmartScriptMode
import hehs.inkcanvas.qiqi.board.SmartScriptEditResult
import hehs.inkcanvas.qiqi.board.SmartScriptSettings
import hehs.inkcanvas.qiqi.board.SmartScriptStyle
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
        val columns = if (host.layout.tablet) 5 else 3
        val selectedStyles = if (selected) SmartScriptStyleChoices(ui, columns, board.handwritingStyle()) { style, show ->
            board.refineSelectionStyle(style) { result ->
                if (result.changed) show(board.handwritingStyle()) else completed(result)
            }
        } else null
        primary(option(applyKey, "Assistant") {
            board.refineHandwriting(selected) { result ->
                if (result.changed) selectedStyles?.show(board.handwritingStyle()) else completed(result)
            }
        })
        if (selected) {
            section(tr("settings.writing.smartScript.style"))
            add(requireNotNull(selectedStyles).view)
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
            section(tr("settings.writing.smartScript.style"))
            add(SmartScriptStyleChoices(ui, columns, value.style) { style, show ->
                update(board.smartScriptSettings.copy(style = style))
                show(style)
            }.view)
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

private class SmartScriptStyleChoices(
    private val ui: InkUi, columns: Int, selected: SmartScriptStyle?,
    choose: (SmartScriptStyle, (SmartScriptStyle?) -> Unit) -> Unit,
) {
    private val context = ui.context
    private val fontScale = context.resources.configuration.fontScale.coerceIn(1f, 2f)
    val view = InkGrid(context, columns, (34 + 48 * fontScale).toInt(), spacingDp = 6, balance = true).apply {
        layoutDirection = ui.strings.direction
        setPadding(context.dp(3), context.dp(3), context.dp(3), context.dp(3))
        for (style in SmartScriptStyle.entries) {
            addView(ui.action(ui.tr(style.label), "", tinted = true, action = { choose(style, ::show) }))
        }
    }

    init { show(selected) }

    fun show(selected: SmartScriptStyle?) {
        for ((index, style) in SmartScriptStyle.entries.withIndex()) {
            val button = view.getChildAt(index) as android.widget.LinearLayout
            val active = style == selected
            button.isSelected = active
            button.background = ui.clickable(if (active) ui.highlight else ui.card)
            (button.getChildAt(0) as TextView).setTextColor(if (active) ui.accent else ui.text)
        }
    }
}
