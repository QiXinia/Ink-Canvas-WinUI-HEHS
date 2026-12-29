package hehs.inkcanvas.qiqi.board

import kotlin.math.exp
import kotlin.math.hypot
import kotlin.math.log2

/** Same response as InkCanvas.Core.Input.EraserSpeed. Keep motion and radius in display units
 * until applying the sweep to a page so a zoom change cannot magnify the eraser. */
internal class AreaEraserMotion(
    private val baseRadius: Float,
    private val density: Float,
    private var last: Vec,
    private var time: Long,
) {
    private var speed = 0f
    var radius = baseRadius
        private set

    fun update(pixel: Vec, timeMs: Long) {
        if (timeMs <= time || !pixel.valid()) return
        val elapsed = (timeMs - time).toFloat()
        val velocity = hypot(pixel.x - last.x, pixel.y - last.y) * 1000f / (elapsed * density)
        if (!velocity.isFinite()) return
        last = pixel
        time = timeMs
        val dt = minOf(100f, elapsed)
        speed += (minOf(velocity, 5000f) - speed) * (1f - exp(-dt / 52f))
        val ramp = (log2(maxOf(1f, speed / 85f)) / 3.8f).coerceIn(0f, 1f)
        val target = (baseRadius * (.75f + 1.05f * ramp)).coerceIn(minOf(baseRadius, 8f), maxOf(baseRadius, 80f))
        val duration = if (target > radius) 38f else 96f
        radius += (target - radius) * (1f - exp(-dt / duration))
    }
}
