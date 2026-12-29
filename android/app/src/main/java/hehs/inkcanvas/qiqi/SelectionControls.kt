package hehs.inkcanvas.qiqi

import android.content.Context
import android.graphics.Canvas
import android.graphics.DashPathEffect
import android.graphics.Paint
import android.graphics.Path
import android.graphics.Typeface
import android.view.View
import android.widget.LinearLayout
import android.widget.TextView
import hehs.inkcanvas.qiqi.board.InkTool
import kotlin.math.min

internal fun selectionModeControls(ui: InkUi, rectangle: String, lasso: String, current: InkTool,
                                   select: (InkTool) -> Unit): View {
    val alternatives = listOf(InkTool.SELECT to rectangle, InkTool.LASSO to lasso)
    val container = InkGrid(ui.context, alternatives.size, minCellDp = 100, spacingDp = 4).apply {
        layoutDirection = ui.strings.direction
    }
    fun display(selected: InkTool) {
        for ((index, alternative) in alternatives.withIndex()) {
            val active = selected == alternative.first
            val button = container.getChildAt(index) as LinearLayout
            val tint = if (active) ui.accent else ui.text
            button.isSelected = active
            button.background = ui.clickable(if (active) ui.highlight else ui.card, 8)
            when (val glyph = button.getChildAt(0)) {
                is SelectionOutline -> glyph.color = tint
                is TextView -> glyph.setTextColor(tint)
            }
            (button.getChildAt(1) as TextView).apply {
                setTextColor(tint)
                typeface = if (active) Typeface.create("sans-serif-medium", Typeface.NORMAL) else Typeface.DEFAULT
            }
        }
    }
    for ((mode, label) in alternatives) {
        val button = ui.action(label, "", selected = current == mode) {
            select(mode)
            display(mode)
        }
        val glyph = if (mode == InkTool.LASSO) SelectionOutline(ui.context)
            else ui.icon("SelectWpf", 24f, ui.text)
        button.addView(glyph, 0, LinearLayout.LayoutParams(
            ui.context.dp(31), ui.context.dp(27),
        ))
        container.addView(button)
    }
    display(current)
    return container
}

internal fun selectionActionStrip(ui: InkUi, actions: List<InkChoice>) = InkGrid(
    ui.context, maxColumns = actions.size, minCellDp = 48, spacingDp = 3, balance = true,
).apply {
    layoutDirection = ui.strings.direction
    for (item in actions) {
        val button = ui.action(item.title, item.glyph, caption = false, tinted = true,
            selected = item.selected, enabled = item.enabled, color = item.color, action = item.click)
        addView(button)
    }
}

/** The 30-unit lasso path is shared with the Windows SelectionPalette. */
internal class SelectionOutline(context: Context, private val size: Float = 24f) : View(context) {
    private val outline = Path().apply {
        moveTo(5f, 22f)
        cubicTo(24f, 31f, 34f, 8f, 19f, 4f)
        cubicTo(2f, -1f, -1f, 16f, 10f, 22f)
        cubicTo(15f, 25f, 20f, 20f, 15f, 17f)
    }
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        strokeCap = Paint.Cap.ROUND
        strokeJoin = Paint.Join.ROUND
        strokeWidth = 1.5f
        pathEffect = DashPathEffect(floatArrayOf(3f, 1.5f), 0f)
    }
    var color: Int
        get() = paint.color
        set(value) {
            paint.color = value
            invalidate()
        }

    init { importantForAccessibility = IMPORTANT_FOR_ACCESSIBILITY_NO }

    override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
        val side = context.dp(size.toInt())
        setMeasuredDimension(resolveSize(side, widthMeasureSpec), resolveSize(side, heightMeasureSpec))
    }

    override fun onDraw(canvas: Canvas) {
        val size = min(width, height)
        val saved = canvas.save()
        canvas.translate((width - size) / 2f, (height - size) / 2f)
        canvas.scale(size / 30f, size / 30f)
        canvas.drawPath(outline, paint)
        canvas.restoreToCount(saved)
    }
}
