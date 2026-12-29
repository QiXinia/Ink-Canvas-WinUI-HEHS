package hehs.inkcanvas.qiqi

import android.graphics.Point
import android.graphics.Rect
import kotlin.math.roundToInt

/** Preserve the relative dock location when moving between a bubble and a toolbar or rotating. */
internal class ScreenInkDock {
    private var x = 1f
    private var y = .67f

    fun place(area: Rect, width: Int, height: Int): Point = Point(
        area.left + ((area.width() - width).coerceAtLeast(0) * x).roundToInt(),
        area.top + ((area.height() - height).coerceAtLeast(0) * y).roundToInt()
    )

    fun drag(area: Rect, width: Int, height: Int, left: Int, top: Int) {
        if (area.width() > width) x = ((left - area.left).toFloat() / (area.width() - width)).coerceIn(0f, 1f)
        if (area.height() > height) y = ((top - area.top).toFloat() / (area.height() - height)).coerceIn(0f, 1f)
    }
}
