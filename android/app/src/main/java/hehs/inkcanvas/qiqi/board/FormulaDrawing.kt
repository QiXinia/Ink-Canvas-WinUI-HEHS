package hehs.inkcanvas.qiqi.board

import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.RectF
import android.graphics.Typeface
import android.text.StaticLayout
import android.text.TextPaint
import kotlin.math.max
import kotlin.math.min
import kotlin.math.roundToInt

/** The editor, live canvas, image export and PDF background all use this native display list. */
internal class FormulaDrawing(source: String, private val em: Float, private val ink: Int) {
    private val paint = TextPaint(Paint.ANTI_ALIAS_FLAG or Paint.SUBPIXEL_TEXT_FLAG).apply {
        color = ink
        textSize = em
        strokeCap = Paint.Cap.ROUND
        strokeJoin = Paint.Join.ROUND
    }
    private fun select(size: Float, italic: Boolean) {
        paint.typeface = if (italic) ITALIC else Typeface.SERIF
        paint.textSize = size
    }
    val layout = FormulaLayout.create(source, em) { text, size, italic ->
        select(size, italic)
        FormulaMetrics(paint.measureText(text), -paint.ascent(), paint.descent())
    }
    private val raw = if (layout.box != null) null else {
        paint.typeface = Typeface.MONOSPACE
        paint.textSize = em
        val shown = if (source.length > FormulaSource.MAX_EDITABLE) FormulaSource.preview(source) else source
        val width = (paint.measureText(shown).coerceAtMost(28 * em) + em * .25f).roundToInt().coerceAtLeast(1)
        StaticLayout.Builder.obtain(shown, 0, shown.length, paint, width).build()
    }
    private val width = (layout.box?.width ?: checkNotNull(raw).width.toFloat()) + em * .3f
    private val height = (layout.box?.height ?: checkNotNull(raw).height.toFloat()) + em * .3f

    fun frame(center: Vec, maxWidth: Float, maxHeight: Float): Box {
        val factor = minOf(1f, maxWidth / width, maxHeight / height)
        val half = Vec(max(1f, width * factor) / 2, max(1f, height * factor) / 2)
        return Box.between(center - half, center + half)
    }

    fun draw(canvas: Canvas, target: RectF, maxScale: Float = Float.MAX_VALUE, paper: Int? = null) {
        if (target.isEmpty) return
        val factor = min(maxScale, min(target.width() / width, target.height() / height))
        val saved = canvas.save()
        try {
            canvas.clipRect(target)
            canvas.translate(target.centerX(), target.centerY())
            canvas.scale(factor, factor)
            canvas.translate(-width / 2 + .15f * em, -height / 2 + .15f * em)
            // Grid and ruled paper can switch between light and dark across platforms.
            // Keep the document's ink, outlining it only where it would disappear.
            if (paper != null && Color.alpha(ink) != 0) {
                val foreground = Color.luminance(ink)
                val background = Color.luminance(paper)
                if ((max(foreground, background) + .05f) / (min(foreground, background) + .05f) < 1.8f) {
                    val edge = if (background > .3f) Color.BLACK else Color.WHITE
                    drawMarks(canvas, edge, .08f)
                }
            }
            drawMarks(canvas, ink, 0f)
        } finally { canvas.restoreToCount(saved) }
    }

    private fun drawMarks(canvas: Canvas, color: Int, outline: Float) {
        paint.color = color
        paint.style = if (outline == 0f) Paint.Style.FILL else Paint.Style.FILL_AND_STROKE
        paint.strokeWidth = em * outline
        raw?.draw(canvas)
        for (mark in layout.box?.marks.orEmpty()) when (mark) {
            is FormulaMark.Glyph -> {
                select(mark.size, mark.italic)
                paint.strokeWidth = mark.size * outline
                canvas.drawText(mark.text, mark.x, mark.baseline, paint)
            }
            is FormulaMark.Line -> {
                paint.strokeWidth = mark.width + em * outline
                canvas.drawLine(mark.x, mark.y, mark.endX, mark.endY, paint)
            }
        }
    }

    companion object {
        private val ITALIC = Typeface.create(Typeface.SERIF, Typeface.ITALIC)
    }
}
