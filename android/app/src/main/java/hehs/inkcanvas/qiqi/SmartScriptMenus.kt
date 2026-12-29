package hehs.inkcanvas.qiqi

import android.text.TextUtils
import android.view.Gravity
import android.widget.LinearLayout
import android.widget.TextView
import hehs.inkcanvas.qiqi.board.SmartScriptMode
import hehs.inkcanvas.qiqi.board.SmartScriptEditResult
import hehs.inkcanvas.qiqi.board.SmartScriptSettings
import hehs.inkcanvas.qiqi.board.SmartScriptStyle
import java.text.NumberFormat
import java.util.Locale
import kotlin.math.roundToInt

internal fun BoardMenus.smartScript(selected: Boolean = false, target: WritingSetting? = null, back: (() -> Unit)? = null) {
    val key = if (selected) "controls.selectionToolbar.smartScript" else "settings.writing.smartScript.title"
    host.sheet(tr(key)) {
        parent(back)
        anchor = if (selected) SheetAnchor.TOOLS else SheetAnchor.CENTER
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
        var refreshSelection: () -> Unit = {}
        val selectedStyles = if (selected) SmartScriptStyleChoices(ui, columns, board.handwritingStyle()) { style, _ ->
            board.refineSelectionStyle(style) { result ->
                if (result.changed) refreshSelection() else completed(result)
            }
        } else null
        val apply = option(applyKey, "Assistant") {
            board.refineHandwriting(selected) { result ->
                if (result.changed) refreshSelection() else completed(result)
            }
        }
        if (selected) {
            primary(apply)
            section(tr("settings.writing.smartScript.style"))
            add(requireNotNull(selectedStyles).view)
            fun adjusted(result: SmartScriptEditResult) {
                if (result.changed) refreshSelection() else completed(result)
            }
            val characterChoices = ScriptSpacingChoices(ui, listOf(
                "controls.selectionToolbar.charTighter" to 85,
                "controls.selectionToolbar.charStandard" to 100,
                "controls.selectionToolbar.charWider" to 120,
            )) { board.adjustHandwritingSpacing(it, null, ::adjusted) }
            val lineChoices = ScriptSpacingChoices(ui, listOf(
                "controls.selectionToolbar.lineTighter" to 88,
                "controls.selectionToolbar.lineStandard" to 100,
                "controls.selectionToolbar.lineWider" to 118,
            )) { board.adjustHandwritingSpacing(null, it, ::adjusted) }
            section(tr("settings.writing.smartScript.characterSpacing"))
            add(characterChoices.view)
            section(tr("settings.writing.smartScript.lineSpacing"))
            add(lineChoices.view)
            refreshSelection = {
                val spacing = board.handwritingSpacing()
                characterChoices.show(spacing.characters)
                lineChoices.show(spacing.lines)
                selectedStyles.show(board.handwritingStyle())
            }
            refreshSelection()
        } else {
            val comparison = SmartScriptComparison(ui, value)
            fun update(settings: SmartScriptSettings) {
                board.smartScriptSettings = settings
                comparison.refresh(settings)
                savePreferences()
            }
            mediaColumns({
                add(comparison)
                choices(SmartScriptMode.entries.map { mode ->
                    option(mode.label, selected = value.mode == mode) {
                        board.smartScriptSettings = board.smartScriptSettings.copy(mode = mode)
                        savePreferences()
                        smartScript(target = target, back = back)
                    }
                }, columns = if (host.layout.tablet) 4 else 2)
                setting(target?.key, WritingSetting.STYLE.key) { label ->
                    section(label)
                    add(SmartScriptStyleChoices(ui, columns, value.style) { style, show ->
                        update(board.smartScriptSettings.copy(style = style))
                        show(style)
                    }.view)
                }
            }, {
                setting(target?.key, WritingSetting.CHARACTER_SPACING.key) { label ->
                    slider(label, (value.characterSpacing * 100f).roundToInt(),
                        60..180, suffix = "%", inline = true) {
                        update(board.smartScriptSettings.copy(characterSpacing = it / 100f))
                    }
                }
                setting(target?.key, WritingSetting.LINE_SPACING.key) { label ->
                    slider(label, (value.lineSpacing * 100f).roundToInt(),
                        80..200, suffix = "%", inline = true) {
                        update(board.smartScriptSettings.copy(lineSpacing = it / 100f))
                    }
                }
                setting(target?.key, WritingSetting.OPTIMIZE_CJK.key) { label ->
                    toggle(label, value.optimizeCjk) {
                        update(board.smartScriptSettings.copy(optimizeCjk = it))
                    }
                }
                setting(target?.key, WritingSetting.STRAIGHTEN.key) { label ->
                    toggle(label, value.straighten) {
                        update(board.smartScriptSettings.copy(straighten = it))
                    }
                }
                setting(target?.key, WritingSetting.ALIGN_LINES.key) { label ->
                    toggle(label, value.alignLines) {
                        update(board.smartScriptSettings.copy(alignLines = it))
                    }
                }
                text(tr("settings.writing.smartScript.note"))
                primary(apply)
            })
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
            val button = view.getChildAt(index) as LinearLayout
            val active = style == selected
            button.isSelected = active
            button.background = ui.clickable(if (active) ui.highlight else ui.card)
            (button.getChildAt(0) as TextView).setTextColor(if (active) ui.accent else ui.text)
        }
    }
}

/** Mirror the board's actual baseline ratios and keep both groups in view while adjusting. */
private class ScriptSpacingChoices(
    private val ui: InkUi,
    private val presets: List<Pair<String, Int>>,
    choose: (Float) -> Unit,
) {
    private val context = ui.context
    val view = InkGrid(context, presets.size, minCellDp = 72, spacingDp = 6, balance = true).apply {
        layoutDirection = ui.strings.direction
        setPadding(context.dp(3), context.dp(3), context.dp(3), context.dp(3))
        val percent = NumberFormat.getPercentInstance(Locale.forLanguageTag(ui.strings.tag))
        for ((key, ratio) in presets) {
            val name = ui.tr(key)
            val value = percent.format(ratio / 100.0)
            val button = ui.action(name, "", caption = false, action = { choose(ratio / 100f) }).apply {
                orientation = LinearLayout.VERTICAL
                minimumHeight = context.dp(56)
                contentDescription = "$name · $value"
                tooltipText = contentDescription
                addView(ui.label(value, 16f, bold = true).apply { gravity = Gravity.CENTER })
                addView(ui.label(name, 12f).apply {
                    gravity = Gravity.CENTER
                    maxLines = 2
                    ellipsize = TextUtils.TruncateAt.END
                })
            }
            addView(button)
        }
    }

    private var lastRatio = -1

    fun show(current: Float?) {
        val active = ((current ?: 1f) * 100).roundToInt()
        if (active == lastRatio) return
        lastRatio = active
        for ((index, item) in presets.withIndex()) {
            val button = view.getChildAt(index) as LinearLayout
            val selected = active == item.second
            button.isSelected = selected
            button.background = ui.clickable(if (selected) ui.highlight else ui.card)
            (button.getChildAt(0) as TextView).setTextColor(if (selected) ui.accent else ui.text)
            (button.getChildAt(1) as TextView).setTextColor(if (selected) ui.accent else ui.secondary)
        }
    }
}
