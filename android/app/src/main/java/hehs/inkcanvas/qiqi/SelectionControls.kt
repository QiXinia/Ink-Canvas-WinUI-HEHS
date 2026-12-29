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
            (button.getChildAt(0) as SelectionOutline).color = tint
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
        button.addView(SelectionOutline(ui.context, mode == InkTool.LASSO), 0, LinearLayout.LayoutParams(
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
        val selectAll = item.glyph == "SelectAll"
        val button = ui.action(item.title, if (selectAll) "" else item.glyph, caption = false, tinted = true,
            selected = item.selected, enabled = item.enabled, color = item.color, action = item.click)
        if (selectAll) button.addView(SelectAllGlyph(context, item.color ?: ui.text), context.dp(24), context.dp(24))
        addView(button)
    }
}

private class SelectAllGlyph(context: Context, color: Int) : View(context) {
    private val dash = DashPathEffect(floatArrayOf(2.6f, 2f), 0f)
    private val stroke = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        this.color = color
        style = Paint.Style.STROKE
        strokeWidth = 1.75f
        strokeCap = Paint.Cap.ROUND
    }
    private val check = Path().apply {
        moveTo(7f, 12f)
        lineTo(10.5f, 15.5f)
        lineTo(17f, 8.5f)
    }

    init { importantForAccessibility = IMPORTANT_FOR_ACCESSIBILITY_NO }

    override fun onDraw(canvas: Canvas) {
        val saved = canvas.save()
        canvas.scale(width / 24f, height / 24f)
        stroke.pathEffect = dash
        canvas.drawRoundRect(3f, 3f, 21f, 21f, 2f, 2f, stroke)
        stroke.pathEffect = null
        canvas.drawPath(check, stroke)
        canvas.restoreToCount(saved)
    }
}

/** Geometric outlines stay recognizable at toolbar size in either reading direction. */
internal class SelectionOutline(context: Context, private val lasso: Boolean) : View(context) {
    private val outline = Path()
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        strokeCap = Paint.Cap.ROUND
        strokeJoin = Paint.Join.ROUND
        strokeWidth = context.dp(2).toFloat()
        pathEffect = DashPathEffect(floatArrayOf(context.dp(4).toFloat(), context.dp(3).toFloat()), 0f)
    }
    var color: Int
        get() = paint.color
        set(value) {
            paint.color = value
            invalidate()
        }

    init { importantForAccessibility = IMPORTANT_FOR_ACCESSIBILITY_NO }

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) {
        outline.rewind()
        if (lasso) {
            outline.moveTo(w * .15f, h * .55f)
            outline.cubicTo(w * .14f, h * .20f, w * .53f, h * .12f, w * .73f, h * .29f)
            outline.cubicTo(w * .92f, h * .45f, w * .73f, h * .73f, w * .51f, h * .76f)
            outline.cubicTo(w * .32f, h * .80f, w * .19f, h * .69f, w * .15f, h * .55f)
            outline.close()
            outline.moveTo(w * .51f, h * .76f)
            outline.quadTo(w * .63f, h * .83f, w * .80f, h * .88f)
        } else {
            outline.addRect(w * .15f, h * .23f, w * .81f, h * .76f, Path.Direction.CW)
        }
    }

    override fun onDraw(canvas: Canvas) = canvas.drawPath(outline, paint)
}
