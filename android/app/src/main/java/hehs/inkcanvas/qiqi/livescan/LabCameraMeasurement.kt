package hehs.inkcanvas.qiqi.livescan

import kotlin.math.PI
import kotlin.math.atan2
import kotlin.math.ceil
import kotlin.math.cos
import kotlin.math.hypot
import kotlin.math.pow
import kotlin.math.sin

/** Numeric analysis in the camera APK. Pixels never enter the host IPC. */
internal object LabCameraMeasurement {
    const val MAX_PIXELS = 1280 * 720
    private const val MAX_BUCKETS = 256
    private const val MAX_SPECTRUM_SAMPLES = 4096
    private val linear = DoubleArray(256) { index ->
        val value = index / 255.0
        if (value <= 0.04045) value / 12.92 else ((value + 0.055) / 1.055).pow(2.4)
    }

    data class Photo(val values: DoubleArray, val linearMean: DoubleArray)
    data class Spectrum(val positions: DoubleArray, val red: DoubleArray, val green: DoubleArray, val blue: DoubleArray)
    private data class Region(val left: Int, val top: Int, val width: Int, val height: Int)

    fun photo(width: Int, height: Int, pixel: (Int, Int) -> Int): Photo? {
        val region = region(width, height) ?: return null
        val columns = minOf(16, region.width)
        val rows = minOf(16, region.height)
        var count = 0
        var red = 0.0
        var green = 0.0
        var blue = 0.0
        var saturation = 0.0
        var value = 0.0
        var hueX = 0.0
        var hueY = 0.0
        val rgb = DoubleArray(3)
        for (row in 0 until rows) for (column in 0 until columns) {
            val x = region.left + center(column, columns, region.width)
            val y = region.top + center(row, rows, region.height)
            val argb = pixel(x, y)
            if (argb ushr 24 != 255) continue
            val ri = argb ushr 16 and 255
            val gi = argb ushr 8 and 255
            val bi = argb and 255
            val r = ri / 255.0
            val g = gi / 255.0
            val b = bi / 255.0
            val peak = maxOf(r, g, b)
            val delta = peak - minOf(r, g, b)
            val sat = if (peak > 0.0) delta / peak else 0.0
            count++
            red += r
            green += g
            blue += b
            value += peak
            saturation += sat
            rgb[0] += linear[ri]
            rgb[1] += linear[gi]
            rgb[2] += linear[bi]
            if (sat >= 1.0 / 255) {
                val sector = when (peak) {
                    r -> (g - b) / delta
                    g -> 2 + (b - r) / delta
                    else -> 4 + (r - g) / delta
                }
                hueX += cos(sector * PI / 3)
                hueY += sin(sector * PI / 3)
            }
        }
        if (count == 0) return null
        val r = red / count
        val g = green / count
        val b = blue / count
        val sat = saturation / count
        val hue = if (sat >= 1.0 / 255 && hypot(hueX, hueY) > 1e-8)
            (Math.toDegrees(atan2(hueY, hueX)) + 360) % 360 else 0.0
        return Photo(doubleArrayOf(.2126 * r + .7152 * g + .0722 * b, r, g, b, hue, sat, value / count),
            DoubleArray(3) { rgb[it] / count })
    }

    fun spectrum(width: Int, height: Int, pixel: (Int, Int) -> Int): Spectrum? {
        val region = region(width, height) ?: return null
        if (region.width < 2 || region.height < 4 || region.width * 4L > MAX_SPECTRUM_SAMPLES) return null
        val buckets = minOf(region.width, MAX_BUCKETS)
        val rows = minOf(region.height, 16, MAX_SPECTRUM_SAMPLES / region.width)
        val result = Spectrum(DoubleArray(buckets), DoubleArray(buckets), DoubleArray(buckets), DoubleArray(buckets))
        for (bucket in 0 until buckets) {
            val left = region.left + bucket * region.width / buckets
            val right = region.left + (bucket + 1) * region.width / buckets
            result.positions[bucket] = (left + (right - left - 1) / 2).toDouble()
            for (x in left until right) {
                var valid = 0
                var red = 0.0
                var green = 0.0
                var blue = 0.0
                for (row in 0 until rows) {
                    val argb = pixel(x, region.top + center(row, rows, region.height))
                    if (argb ushr 24 != 255) continue
                    valid++
                    red += linear[argb ushr 16 and 255]
                    green += linear[argb ushr 8 and 255]
                    blue += linear[argb and 255]
                }
                if (valid < 4) return null
                result.red[bucket] += red / valid / (right - left)
                result.green[bucket] += green / valid / (right - left)
                result.blue[bucket] += blue / valid / (right - left)
            }
        }
        return result
    }

    private fun center(index: Int, count: Int, extent: Int): Int = (2 * index + 1) * extent / (2 * count)

    private fun region(width: Int, height: Int): Region? {
        if (width < 1 || height < 1 || width.toLong() * height > MAX_PIXELS) return null
        val left = minOf(width - 1, ceil(width * .4).toInt())
        val top = minOf(height - 1, ceil(height * .4).toInt())
        return Region(left, top, maxOf(1, ceil(width * .6).toInt() - left), maxOf(1, ceil(height * .6).toInt() - top))
    }
}
