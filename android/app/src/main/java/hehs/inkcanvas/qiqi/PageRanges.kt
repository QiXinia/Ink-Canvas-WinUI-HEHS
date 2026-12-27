package hehs.inkcanvas.qiqi

import kotlin.math.roundToInt

/** Ranges are entered as one-based page numbers. Keep user order and allow descending ranges. */
internal fun pageRange(text: String, pageCount: Int, capacity: Int): List<Int> {
    require(text.length in 1..4096 && pageCount > 0 && capacity >= 0)
    // NumberFormat can emit Arabic-Indic, Indic and supplementary-plane decimal digits.
    val normalized = buildString(text.length) {
        var offset = 0
        while (offset < text.length) {
            val cp = text.codePointAt(offset)
            offset += Character.charCount(cp)
            val digit = Character.digit(cp, 10)
            if (digit >= 0) append(digit) else appendCodePoint(cp)
        }
    }
    val pages = LinkedHashSet<Int>()
    val range = Regex("([0-9]+)(?:\\s*[-–—−－至]\\s*([0-9]+))?")
    for (chunk in normalized.split(',', '，', '、', ';', '；', '،', '؛')) {
        val match = requireNotNull(range.matchEntire(chunk.trim()))
        val first = match.groupValues[1].toInt()
        val last = match.groupValues[2].ifEmpty { match.groupValues[1] }.toInt()
        require(first in 1..pageCount && last in 1..pageCount)
        val indices = if (first > last) first downTo last else first..last
        for (number in indices) {
            pages += number - 1
            if (pages.size > capacity) throw PageLimitException()
        }
    }
    return pages.toList()
}

internal class PageLimitException : IllegalArgumentException()

internal data class RasterSize(val width: Int, val height: Int)

internal fun rasterSize(ratio: Float, edge: Int): RasterSize {
    require(ratio.isFinite() && ratio > 0 && edge in 1..8192)
    return if (ratio >= 1f) RasterSize(edge, (edge / ratio).roundToInt().coerceAtLeast(1))
        else RasterSize((edge * ratio).roundToInt().coerceAtLeast(1), edge)
}
