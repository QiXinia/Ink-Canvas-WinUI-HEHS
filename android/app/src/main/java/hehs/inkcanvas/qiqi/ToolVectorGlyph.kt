package hehs.inkcanvas.qiqi

import android.content.Context
import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.Path
import android.view.View
import kotlin.math.min

/** Geometry tool marks use the same 26-unit drawing frame as the Harmony construction palette. */
internal fun toolVectorGlyph(context: Context, name: String, size: Float, tint: Int): View? {
    val strokes = Path()
    val fills = Path()
    fun line(vararg xy: Int) {
        strokes.moveTo(xy[0].toFloat(), xy[1].toFloat())
        for (index in 2 until xy.size step 2) strokes.lineTo(xy[index].toFloat(), xy[index + 1].toFloat())
    }
    fun dot(x: Int, y: Int, radius: Float = 2f) = fills.addCircle(x.toFloat(), y.toFloat(), radius, Path.Direction.CW)
    fun circle(radius: Float = 10f) = strokes.addCircle(13f, 13f, radius, Path.Direction.CW)
    when (name) {
        "ConstructionPoint" -> dot(13, 13, 3.4f)
        "ConstructionSegment" -> { line(5, 19, 21, 6); dot(5, 19, 2.4f); dot(21, 6, 2.4f) }
        "ConstructionLine" -> { line(2, 21, 24, 4); dot(8, 16, 1.8f); dot(18, 9, 1.8f) }
        "ConstructionRay" -> { line(4, 20, 23, 5); line(16, 6, 23, 5, 21, 12); dot(4, 20, 2.2f) }
        "ConstructionVector" -> { line(4, 20, 21, 6); line(13, 7, 21, 6, 19, 14) }
        "ConstructionPolygon" -> {
            line(4, 21, 7, 7, 19, 5, 23, 19, 4, 21)
            dot(4, 21, 1.8f); dot(7, 7, 1.8f); dot(19, 5, 1.8f); dot(23, 19, 1.8f)
        }
        "ConstructionPolyline" -> { line(3, 20, 10, 6, 17, 15, 23, 8); dot(3, 20); dot(10, 6); dot(17, 15); dot(23, 8) }
        "ConstructionMidpoint" -> { line(4, 13, 22, 13); dot(4, 13, 1.8f); dot(13, 13, 3.2f); dot(22, 13, 1.8f) }
        "ConstructionCircle" -> { line(13, 13, 20, 6); dot(13, 13); circle() }
        "ConstructionThreePointCircle" -> { dot(13, 3); dot(4, 17); dot(22, 17); circle() }
        "ConstructionIntersection" -> { line(3, 4, 23, 22); line(3, 22, 23, 4); dot(13, 13, 3.2f) }
        "ConstructionPerpendicularBisector" -> {
            line(3, 13, 23, 13); line(13, 3, 13, 23); line(13, 17, 17, 17, 17, 13)
            dot(3, 13, 1.6f); dot(23, 13, 1.6f)
        }
        "ConstructionParallel" -> { line(3, 16, 18, 3); line(8, 23, 23, 10) }
        "ConstructionPerpendicular" -> { line(3, 18, 23, 18); line(13, 4, 13, 22); line(13, 13, 18, 13, 18, 18) }
        "ConstructionAngleBisector" -> { line(4, 21, 4, 5); line(4, 21, 22, 21); line(4, 21, 19, 6); dot(4, 21) }
        "ConstructionClosestPoint" -> { line(3, 19, 23, 19); line(13, 6, 13, 19); dot(13, 6, 2.4f); dot(13, 19, 2.4f) }
        "ConstructionReflectLine" -> { line(13, 3, 13, 23); line(4, 20, 7, 8, 10, 20, 4, 20); line(16, 20, 19, 8, 22, 20, 16, 20) }
        "ConstructionReflectPoint" -> { line(5, 19, 21, 7); dot(5, 19); dot(13, 13, 2.8f); dot(21, 7) }
        "ConstructionTranslate" -> { line(4, 19, 22, 8); line(14, 9, 22, 8, 18, 15); dot(4, 19) }
        "ConstructionRotate" -> { strokes.arcTo(4f, 4f, 22f, 22f, 10f, 260f, true); line(9, 3, 13, 4, 10, 8); dot(13, 13) }
        "ConstructionDilate" -> { line(5, 21, 5, 10, 13, 21, 5, 21); line(5, 21, 5, 4, 22, 21, 5, 21) }
        "CoordinateAxes" -> { line(3, 18, 23, 18, 19, 15); line(23, 18, 19, 21); line(8, 23, 8, 3, 5, 7); line(8, 3, 11, 7) }
        "CoordinateGrid" -> for (index in 4..22 step 6) { line(4, index, 22, index); line(index, 4, index, 22) }
        "ParameterSliders" -> {
            line(4, 7, 22, 7); line(4, 13, 22, 13); line(4, 19, 22, 19)
            dot(8, 7, 2.5f); dot(17, 13, 2.5f); dot(12, 19, 2.5f)
        }
        "ConstructionLabel" -> { line(5, 21, 13, 5, 21, 21); line(8, 16, 18, 16) }
        "ConstructionUnresolved" -> { line(3, 21, 13, 4, 23, 21, 3, 21); line(13, 10, 13, 15); dot(13, 18, 1f) }
        else -> return null
    }
    return object : View(context) {
        private val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
            color = tint
            strokeWidth = 1.7f
            strokeCap = Paint.Cap.ROUND
            strokeJoin = Paint.Join.ROUND
        }

        init { importantForAccessibility = IMPORTANT_FOR_ACCESSIBILITY_NO }

        override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
            val side = context.dp(size.toInt())
            setMeasuredDimension(resolveSize(side, widthMeasureSpec), resolveSize(side, heightMeasureSpec))
        }

        override fun onDraw(canvas: Canvas) {
            val save = canvas.save()
            val side = min(width, height)
            canvas.translate((width - side) / 2f, (height - side) / 2f)
            canvas.scale(side / 26f, side / 26f)
            paint.style = Paint.Style.STROKE
            canvas.drawPath(strokes, paint)
            paint.style = Paint.Style.FILL
            canvas.drawPath(fills, paint)
            canvas.restoreToCount(save)
        }
    }
}
