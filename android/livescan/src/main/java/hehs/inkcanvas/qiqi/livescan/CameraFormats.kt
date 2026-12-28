package hehs.inkcanvas.qiqi.livescan

import kotlin.math.abs
import kotlin.math.roundToInt

internal data class FrameSize(val width: Int, val height: Int) {
    val area get() = width.toLong() * height
    private val aspect get() = width.toDouble() / height
    fun matches(other: FrameSize) = abs(aspect - other.aspect) < 0.015

    // SurfaceView rotates the camera buffer. Preserve its full extent in the available space.
    fun fit(availableWidth: Int, availableHeight: Int, degrees: Int): FrameSize {
        val ratio = if (degrees % 180 == 0) aspect else 1 / aspect
        return FrameSize(
            minOf(availableWidth, (availableHeight * ratio).roundToInt()),
            minOf(availableHeight, (availableWidth / ratio).roundToInt())
        )
    }
}

internal data class CameraFormats(val preview: FrameSize, val jpeg: FrameSize, val analysis: FrameSize?) {
    companion object {
        fun choose(previews: List<FrameSize>, photos: List<FrameSize>, luma: List<FrameSize>): CameraFormats? {
            val stills = photos.filter { it.width > 0 && it.height > 0 && it.area <= 16_777_216 }
            val visible = previews.filter { it.width in 1..1920 && it.height in 1..1920 && it.area <= 1920 * 1080 }
            val small = luma.filter { it.width >= 32 && it.height >= 32 && it.area <= 640 * 480 }
            // Favor a matching set over stretching the overlay to fit another crop.
            return visible.mapNotNull { screen ->
                val photo = stills.filter { screen.matches(it) }.maxByOrNull { it.area } ?: return@mapNotNull null
                val analysis = small.filter { screen.matches(it) }.maxByOrNull { it.area }
                CameraFormats(screen, photo, analysis)
            }.maxWithOrNull(compareBy<CameraFormats> { it.analysis != null }
                .thenBy { it.jpeg.area }.thenBy { it.preview.area })
        }

        fun rotation(sensor: Int, displayDegrees: Int, front: Boolean) =
            (sensor + (if (front) displayDegrees else -displayDegrees) + 360) % 360

        fun sensorPoint(point: CameraPoint, clockwise: Int, mirrored: Boolean): CameraPoint {
            val x = if (mirrored) 1f - point.x else point.x
            return when ((clockwise % 360 + 360) % 360) {
                90 -> CameraPoint(point.y, 1f - x)
                180 -> CameraPoint(1f - x, 1f - point.y)
                270 -> CameraPoint(1f - point.y, x)
                else -> CameraPoint(x, point.y)
            }
        }
    }
}
