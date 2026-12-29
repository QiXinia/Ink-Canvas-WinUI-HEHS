package hehs.inkcanvas.qiqi.classroom

import android.util.TypedValue
import android.view.Gravity
import android.view.KeyEvent
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.LinearLayout
import android.widget.TextView
import hehs.inkcanvas.qiqi.FeatureHost

internal class CalculatorPanel(host: FeatureHost) : ClassroomPage(host) {
    override val title get() = tr("app.classroom.calculator")
    private var formula = ""
    private var answer: String? = null
    private var submitted = false
    private var refresh: (() -> Unit)? = null

    fun open() = present()

    override fun render(panel: LinearLayout) {
        val insert = icon("app.construction.insertBoard", "Import") {
            answer?.let { insert("$formula = $it") }
        }
        panel.addView(header(insert), MATCH_PARENT, WRAP_CONTENT)
        val split = layout.side || layout.tablet
        val area = ui.row(vertical = !split)
        val display = ui.row(vertical = true).apply {
            layoutDirection = View.LAYOUT_DIRECTION_LTR
            background = ui.round(ui.card, 16, ui.border)
            setPadding(dp(12), dp(10), dp(12), dp(10))
        }
        val expression = displayLine(if (layout.tablet) 42 else 30)
        val result = displayLine(if (layout.tablet) 84 else 48)
        result.accessibilityLiveRegion = View.ACCESSIBILITY_LIVE_REGION_POLITE
        display.addView(expression, down())
        display.addView(result, down())
        area.addView(display, if (split) across(inset = 4, height = MATCH_PARENT) else down())

        val keys = ui.row(vertical = true)
        val keyMargin = if (layout.side && layout.height <= 340) 1 else 2
        for (line in listOf("C()⌫", "789÷", "456×", "123−", "%0.+")) {
            val row = ui.row().apply { layoutDirection = View.LAYOUT_DIRECTION_LTR }
            for (key in line) {
                val button = if (key == '⌫') {
                    ui.action(tr("dialogs.common.delete"), "Backspace", caption = false, tinted = true) { press(key) }
                } else {
                    ui.action(key.toString(), "", selected = key in "÷×−+", tinted = true) { press(key) }.apply {
                        if (key == 'C') contentDescription = tr("dialogs.common.reset")
                        (getChildAt(0) as TextView).textSize = if (layout.tablet) 28f else if (layout.side) 18f else 22f
                    }
                }
                row.addView(button, across(inset = keyMargin, height = MATCH_PARENT))
            }
            keys.addView(row, down())
        }
        val equals = ui.action("=", "", selected = true) { press('=') }
        (equals.getChildAt(0) as TextView).textSize = 22f
        if (split) display.addView(equals, MATCH_PARENT, dp(52))
        else keys.addView(equals, MATCH_PARENT, dp(52))
        val padHeight = (48 + keyMargin * 2) * 5 + if (split) 0 else 52
        keys.minimumHeight = dp(padHeight)
        val keyboard = scroll(keys)
        val available = layout.height - 72
        area.addView(keyboard, if (split) across(height = MATCH_PARENT)
            else LinearLayout.LayoutParams(MATCH_PARENT, dp((available * .65f).toInt().coerceIn(
                minOf(padHeight, maxOf(52, available - 96)), 440))))
        panel.addView(area, down())

        refresh = {
            expression.text = formula.ifEmpty { "0" }
            result.text = answer ?: if (submitted) tr("app.classroom.invalidCalculation") else ""
            result.setTextColor(when {
                submitted && answer == null -> ui.danger
                submitted -> ui.accent
                else -> ui.secondary
            })
            insert.isEnabled = answer != null
            insert.alpha = if (insert.isEnabled) 1f else .38f
        }
        refresh?.invoke()
    }

    private fun displayLine(maxSize: Int) = ui.label("", 22f).apply {
        setAutoSizeTextTypeUniformWithConfiguration(11, maxSize, 1, TypedValue.COMPLEX_UNIT_SP)
        gravity = Gravity.CENTER_VERTICAL or Gravity.END
        textDirection = View.TEXT_DIRECTION_LTR
        maxLines = 5
    }

    private fun press(key: Char) {
        when (key) {
            'C' -> formula = ""
            '⌫' -> formula = formula.dropLast(1)
            '=' -> Unit
            else -> {
                val start = when {
                    !submitted || answer == null -> formula
                    key in "+−×÷%" -> answer.orEmpty()
                    else -> ""
                }
                if (start.length >= ClassroomCalculator.MAX_LENGTH) {
                    host.message(tr("app.classroom.invalidCalculation"))
                    return
                }
                formula = start + key
            }
        }
        submitted = key == '='
        answer = ClassroomCalculator.evaluate(formula)
        refresh?.invoke()
    }

    override fun shortcut(key: Int, event: KeyEvent): Boolean {
        val input = when (key) {
            KeyEvent.KEYCODE_DEL -> '⌫'
            KeyEvent.KEYCODE_ENTER, KeyEvent.KEYCODE_NUMPAD_ENTER -> '='
            else -> when (val value = event.unicodeChar.toChar()) {
                '*' -> '×'
                '/' -> '÷'
                '-' -> '−'
                in "0123456789.()+%=" -> value
                else -> return false
            }
        }
        if (event.action == KeyEvent.ACTION_DOWN) press(input)
        return true
    }

    override fun dismiss() {
        refresh = null
        super.dismiss()
    }
}
