package hehs.inkcanvas.qiqi

import java.text.Normalizer
import java.util.Locale
import kotlin.math.abs
import kotlin.math.max
import kotlin.math.min

/** Match the browser benchmark using 36 by 36 density cells and a one-cell tolerance. */
internal object OfficeDeviceMetrics {
    private const val CELLS = 36
    const val EDGE = CELLS * 8

    data class Frame(
        val width: Int, val height: Int, val printed: Int,
        val colors: IntArray, val density: DoubleArray
    )

    data class Score(
        val textRecall: Double, val layout: Double, val aspectError: Double, val colorOverlap: Double,
        val printed: Int
    ) {
        val passed get() = printed > 0 && textRecall >= .90 && layout >= .65 &&
            aspectError <= .05 && colorOverlap >= .20
    }

    private fun normalize(text: String): String {
        val value = Normalizer.normalize(text, Normalizer.Form.NFKC).lowercase(Locale.ROOT)
        return buildString {
            var at = 0
            while (at < value.length) {
                val point = value.codePointAt(at)
                if (Character.isLetterOrDigit(point) || Character.getType(point) == Character.OTHER_NUMBER.toInt() ||
                    Character.getType(point) == Character.LETTER_NUMBER.toInt()) appendCodePoint(point)
                at += Character.charCount(point)
            }
        }
    }

    /** Count repeated adjacent characters independently, including text split across runs. */
    fun textRecall(expected: String, actual: String): Double {
        val a = normalize(expected)
        val b = normalize(actual)
        if (a.length < 2) return if (b.contains(a)) 1.0 else 0.0
        fun pair(s: String, i: Int) = (s[i - 1].code shl 16) or s[i].code
        val available = mutableMapOf<Int, Int>()
        for (i in 1 until b.length) {
            val key = pair(b, i)
            available[key] = (available[key] ?: 0) + 1
        }
        var matches = 0
        for (i in 1 until a.length) {
            val key = pair(a, i)
            val left = available[key] ?: 0
            if (left > 0) {
                available[key] = left - 1
                matches++
            }
        }
        return matches.toDouble() / (a.length - 1)
    }

    fun frame(width: Int, height: Int, pixels: IntArray): Frame {
        require(width in 1..8192 && height in 1..8192 && pixels.size == EDGE * EDGE)
        val cells = DoubleArray(CELLS * CELLS)
        val colors = IntArray(3)
        for ((i, color) in pixels.withIndex()) {
            val r = color ushr 16 and 255
            val g = color ushr 8 and 255
            val b = color and 255
            val low = min(r, min(g, b))
            val high = max(r, max(g, b))
            if (255 - low > 18) {
                val index = ((i / EDGE) shr 3) * CELLS + ((i % EDGE) shr 3)
                cells[index] += (255 - low) / (255.0 * 64)
            }
            if (high - low > 36) colors[when (high) { r -> 0; g -> 1; else -> 2 }]++
        }
        return Frame(width, height, cells.count { it > .005 }, colors, cells)
    }

    private fun coverage(a: DoubleArray, b: DoubleArray): Double {
        val total = a.sum()
        if (total <= 0) return 0.0
        var matching = 0.0
        for ((i, density) in a.withIndex()) {
            if (density == 0.0) continue
            val x = i % CELLS
            val y = i / CELLS
            var best = 0.0
            for (row in max(y - 1, 0)..min(y + 1, CELLS - 1)) {
                for (col in max(x - 1, 0)..min(x + 1, CELLS - 1)) best = max(best, b[row * CELLS + col])
            }
            matching += min(density, best)
        }
        return matching / total
    }

    fun compare(reference: Frame, actual: Frame, expectedText: String, actualText: String, aspect: Double): Score {
        require(aspect.isFinite() && aspect > 0.0)
        val recall = coverage(reference.density, actual.density)
        val precision = coverage(actual.density, reference.density)
        val layout = 2 * recall * precision / max(.00001, recall + precision)
        val colored = reference.colors.sum()
        // Near-grayscale pages have too few colored pixels for a stable estimate.
        val color = if (colored < 150) 1.0 else reference.colors.indices.sumOf {
            min(reference.colors[it], actual.colors[it])
        }.toDouble() / colored
        return Score(textRecall(expectedText, actualText), layout,
            abs(1 - actual.width.toDouble() / actual.height / aspect), color, actual.printed)
    }
}
