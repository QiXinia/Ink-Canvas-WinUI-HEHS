package hehs.inkcanvas.qiqi

import android.content.Context
import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.Path
import android.view.View

internal fun workspaceToolGlyph(context: Context, name: String, color: Int): View? {
    val path = when (name) {
        "LabWave" -> Path().apply {
            addRoundRect(2.5f, 4f, 21.5f, 20f, 3f, 3f, Path.Direction.CW)
            moveTo(5.5f, 12f)
            lineTo(9f, 12f)
            lineTo(11f, 7.5f)
            lineTo(14f, 16.5f)
            lineTo(16f, 12f)
            lineTo(18.5f, 12f)
        }
        "DocumentExchange" -> Path().apply {
            moveTo(3.5f, 19f)
            lineTo(3.5f, 4f)
            quadTo(3.5f, 2.5f, 5f, 2.5f)
            lineTo(12f, 2.5f)
            lineTo(16f, 6.5f)
            lineTo(16f, 10f)
            moveTo(11.5f, 2.5f)
            lineTo(11.5f, 7f)
            lineTo(16f, 7f)
            moveTo(3.5f, 19f)
            quadTo(3.5f, 21f, 5f, 21f)
            lineTo(9f, 21f)
            moveTo(10f, 15f)
            lineTo(21.5f, 15f)
            moveTo(18.5f, 12f)
            lineTo(21.5f, 15f)
            lineTo(18.5f, 18f)
            moveTo(21.5f, 21f)
            lineTo(12f, 21f)
            moveTo(14f, 19f)
            lineTo(12f, 21f)
            lineTo(14f, 23f)
        }
        "BidirectionalInk" -> Path().apply {
            moveTo(3f, 7.5f)
            lineTo(21f, 7.5f)
            moveTo(17f, 3.5f)
            lineTo(21f, 7.5f)
            lineTo(17f, 11.5f)
            moveTo(21f, 16.5f)
            lineTo(3f, 16.5f)
            moveTo(7f, 12.5f)
            lineTo(3f, 16.5f)
            lineTo(7f, 20.5f)
        }
        else -> return null
    }
    return object : View(context) {
        private val brush = Paint(Paint.ANTI_ALIAS_FLAG).apply {
            this.color = color
            style = Paint.Style.STROKE
            strokeWidth = 1.7f
            strokeCap = Paint.Cap.ROUND
            strokeJoin = Paint.Join.ROUND
        }

        init { importantForAccessibility = IMPORTANT_FOR_ACCESSIBILITY_NO }

        override fun onDraw(canvas: Canvas) {
            val saved = canvas.save()
            canvas.scale(width / 24f, height / 24f)
            canvas.drawPath(path, brush)
            canvas.restoreToCount(saved)
        }
    }
}
