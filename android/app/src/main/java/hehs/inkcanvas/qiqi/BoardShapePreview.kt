package hehs.inkcanvas.qiqi

import android.content.Context
import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.Path
import android.view.View
import hehs.inkcanvas.qiqi.board.Box
import hehs.inkcanvas.qiqi.board.DEFAULT_POLYGON_SIDES
import hehs.inkcanvas.qiqi.board.InkTool
import hehs.inkcanvas.qiqi.board.previewShape
import kotlin.math.min

/** The picker renders the same disjoint paths that become ink on the board. */
internal class BoardShapePreview(context: Context, tool: InkTool, color: Int, polygonSides: Int = DEFAULT_POLYGON_SIDES) : View(context) {
    private val paths = previewShape(tool, polygonSides)
    private val bounds = paths.flatten().map(Box::at).reduceOrNull(Box::union)
    private val outline = Path().apply {
        for (points in paths) {
            if (points.size < 2) continue
            moveTo(points.first().x, points.first().y)
            for (point in points.drop(1)) lineTo(point.x, point.y)
        }
    }
    private val dots = paths.mapNotNull { it.singleOrNull() }
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        this.color = color
        strokeCap = Paint.Cap.ROUND
        strokeJoin = Paint.Join.ROUND
    }

    init { importantForAccessibility = IMPORTANT_FOR_ACCESSIBILITY_NO }

    override fun onDraw(canvas: Canvas) {
        val box = bounds ?: return
        val inset = context.dp(3)
        val available = min(width, height) - inset * 2
        if (available <= 0) return
        val scale = min((width - inset * 2) / box.width.coerceAtLeast(1f),
            (height - inset * 2) / box.height.coerceAtLeast(1f))
        val saved = canvas.save()
        canvas.translate(width / 2f, height / 2f)
        canvas.scale(scale, scale)
        canvas.translate(-box.center.x, -box.center.y)
        paint.strokeWidth = resources.displayMetrics.density * 1.7f / scale
        paint.style = Paint.Style.STROKE
        canvas.drawPath(outline, paint)
        paint.style = Paint.Style.FILL
        val radius = paint.strokeWidth * .72f
        for ((x, y) in dots) canvas.drawCircle(x, y, radius, paint)
        canvas.restoreToCount(saved)
    }
}
