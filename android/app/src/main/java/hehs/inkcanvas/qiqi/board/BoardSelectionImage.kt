package hehs.inkcanvas.qiqi.board

import android.graphics.Bitmap
import android.graphics.Canvas
import kotlin.math.ceil
import kotlin.math.sqrt

/** Renders only the selected objects in document order, independent of the on-screen viewport. */
internal class BoardSelectionImage private constructor(private val page: BoardPage, private val bounds: Box) {
    fun render(): Bitmap {
        val canvasWidth = bounds.width.toDouble() + 10
        val canvasHeight = bounds.height.toDouble() + 10
        val scale = minOf(1.0, 8192.0 / maxOf(canvasWidth, canvasHeight),
            sqrt(16_777_216.0 / (canvasWidth * canvasHeight)))
        fun pixels(size: Double) = ceil(size * scale).toInt().coerceIn(1, 8192)
        var width = pixels(canvasWidth)
        var height = pixels(canvasHeight)
        if (width >= height) width = minOf(width, 16_777_216 / height)
        else height = minOf(height, 16_777_216 / width)
        val fit = minOf(1.0, width / canvasWidth, height / canvasHeight).toFloat()
        val position = Affine.translate(Vec(-bounds.left, -bounds.top)).then(Affine.scale(fit))
        val bitmap = Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888)
        val renderer = BoardRenderer().apply { transparentPaper = true }
        try {
            renderer.draw(Canvas(bitmap), page, position, boardClip = bounds.inflated(10f))
            return bitmap
        } catch (failure: Throwable) {
            bitmap.recycle()
            throw failure
        } finally {
            renderer.clear()
        }
    }

    companion object {
        fun capture(page: BoardPage, ids: Set<String>): BoardSelectionImage? {
            if (ids.isEmpty()) return null
            val selected = page.elements.filter { item ->
                item.id in ids && page.active(item) && when (item) {
                    is Stroke -> item.samples.isNotEmpty() && item.style.displayColor ushr 24 != 0
                    is BoardObject -> item.opacity > 0f && !item.isPageBackground
                }
            }
            val bounds = selected.map(Element::bounds).reduceOrNull(Box::union) ?: return null
            if (!bounds.width.isFinite() || !bounds.height.isFinite() || bounds.width < 0f || bounds.height < 0f) return null
            return BoardSelectionImage(page.copy(elements = selected), bounds)
        }
    }
}
