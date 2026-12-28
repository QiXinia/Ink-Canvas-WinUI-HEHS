package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.board.MAX_ELEMENTS
import hehs.inkcanvas.qiqi.board.MAX_POINTS
import hehs.inkcanvas.qiqi.board.Sample
import hehs.inkcanvas.qiqi.board.Vec
import hehs.inkcanvas.qiqi.features.OfficeContract
import kotlin.math.max
import kotlin.math.min
import kotlin.math.roundToLong

internal enum class PdfReadingMode(val label: String) {
    SINGLE("app.courseware.pdfMode.single"),
    CONTINUOUS("app.courseware.pdfMode.singleContinuous"),
    SPREAD("app.courseware.pdfMode.spreadContinuous")
}

internal data class PdfReadingOptions(
    val mode: PdfReadingMode = PdfReadingMode.SINGLE, val cover: Boolean = true, val wideGutter: Boolean = false
)

internal data class PdfInkPart(val page: Int, val samples: List<Sample>)

/**
 * Coordinates match Harmony's PdfReadingLayout. Retain double precision for the whole
 * document and translate to the current page before passing a position to the ink engine.
 */
internal class PdfReadingLayout(
    heights: FloatArray, spread: Boolean, cover: Boolean, gutter: Float
) {
    constructor(heights: FloatArray, options: PdfReadingOptions) : this(heights,
        options.mode == PdfReadingMode.SPREAD, options.cover, if (options.wideGutter) 160f else 36f)

    data class Page(val left: Float, val top: Double, val height: Float, val row: Int) {
        val right get() = left + INK_PAGE_WIDTH
        val bottom get() = top + height
        val centerX get() = left + INK_PAGE_WIDTH / 2
        val centerY get() = top + height / 2
        fun contains(x: Float, y: Double) = x in left..right && y in top..bottom
        fun offsetFrom(origin: Page) = Vec(left - origin.left, (top - origin.top).toFloat())
    }

    private data class Row(val first: Int, val last: Int, val top: Double, val bottom: Double)
    private val rows = ArrayList<Row>()
    val pages: List<Page>
    val width: Float
    val height: Double

    init {
        require(heights.isNotEmpty() && heights.size <= MAX_READING_PAGES)
        require(gutter in 0f..INK_PAGE_WIDTH && heights.all { it in 10f..100_000f })
        val gap = 28f
        val pair = spread && heights.size > (if (cover) 2 else 1)
        width = 2 * gap + INK_PAGE_WIDTH + if (pair) INK_PAGE_WIDTH + gutter else 0f
        val result = ArrayList<Page>(heights.size)
        var y = gap.toDouble()
        while (result.size < heights.size) {
            val first = result.size
            val both = spread && (first != 0 || !cover) && first < heights.lastIndex
            val x = if (both) gap else (width - INK_PAGE_WIDTH) / 2f
            result += Page(x, y, heights[first], rows.size)
            var h = heights[first]
            if (both) {
                result += Page(x + INK_PAGE_WIDTH + gutter, y, heights[first + 1], rows.size)
                h = max(h, heights[first + 1])
            }
            rows += Row(first, result.lastIndex, y, y + h)
            y += h.toDouble() + gap
        }
        height = y
        pages = result
    }

    private fun seam(row: Int) = (rows[row].bottom + rows[row + 1].top) * .5

    private fun nearestRow(y: Double): Int {
        var low = 0
        var high = rows.lastIndex
        while (low < high) {
            val mid = (low + high) / 2
            if (y > seam(mid)) low = mid + 1 else high = mid
        }
        return low
    }

    fun nearest(x: Float, y: Double): Int {
        val row = rows[nearestRow(y)]
        return if (x <= width / 2f) row.first else row.last
    }

    /** Keep the selected side of a spread when the viewport center lies in the gutter. */
    fun readingPage(x: Float, y: Double, selected: Int): Int {
        val row = rows[nearestRow(y)]
        if (row.first != row.last && x in pages[row.first].right..pages[row.last].left) {
            val before = rows[pages[selected].row]
            return if (before.first != selected) row.last else row.first
        }
        return if (x <= width / 2f) row.first else row.last
    }

    fun rowHeight(index: Int): Float {
        val row = rows[pages[index].row]
        return (row.bottom - row.top).toFloat()
    }

    fun visible(top: Double, bottom: Double): IntRange {
        if (top > bottom || bottom < rows.first().top || top > rows.last().bottom) return IntRange.EMPTY
        val first = nearestRow(top).let { if (rows[it].bottom < top) it + 1 else it }
        val last = nearestRow(bottom).let { if (rows[it].top > bottom) it - 1 else it }
        if (first > last) return IntRange.EMPTY
        return rows[first].first..rows[last].last
    }

    /**
     * Clip a pen gesture at row and gutter midlines, including rows skipped between two
     * hardware samples. Both neighboring fragments share each interpolated sample.
     */
    fun split(originIndex: Int, samples: List<Sample>): List<PdfInkPart> {
        if (samples.isEmpty()) return emptyList()
        val origin = pages[originIndex]
        val parts = ArrayList<PdfInkPart>()
        var owner = originIndex
        var group = ArrayList<Sample>()
        var size = 0
        fun add(sample: Sample) {
            if (++size > MAX_POINTS) throw MediaLimitException()
            val point = if (owner == originIndex) sample
                else sample.copy(pos = sample.pos + origin.offsetFrom(pages[owner]))
            group.add(point)
        }
        fun finish() {
            if (parts.size >= MAX_ELEMENTS) throw MediaLimitException()
            parts.add(PdfInkPart(owner, group))
            group = ArrayList()
        }
        // Use the same precision as the seam intersection. At 972 px a sample exactly
        // in the gutter can be stored as 1018.00006f in local coordinates. Rounding it
        // to an absolute Float first would assign the next fragment to the wrong page.
        fun page(pos: Vec): Int {
            val row = rows[nearestRow(pos.y + origin.top)]
            return if (pos.x <= width / 2.0 - origin.left) row.first else row.last
        }
        var previous = samples.first()
        owner = page(previous.pos)
        add(previous)
        for (index in 1 until samples.size) {
            val next = samples[index]
            val destination = page(next.pos)
            if (destination != owner) {
                val startRow = pages[owner].row
                val endRow = pages[destination].row
                val dx = next.pos.x.toDouble() - previous.pos.x
                val dy = next.pos.y.toDouble() - previous.pos.y
                val cuts = ArrayList<Double>()
                if (dy != 0.0) for (row in min(startRow, endRow) until max(startRow, endRow)) {
                    cuts += (seam(row) - origin.top - previous.pos.y) / dy
                }
                if (dx != 0.0) {
                    val x = (width / 2.0 - origin.left - previous.pos.x) / dx
                    if (x in 0.0..1.0) cuts += x
                }
                cuts.sort()
                for (i in cuts.indices) {
                    val t = cuts[i].coerceIn(0.0, 1.0)
                    val following = cuts.getOrNull(i + 1) ?: 1.0
                    if (i + 1 < cuts.size && following == t) continue
                    val mid = (t + following) / 2
                    val row = rows[nearestRow(origin.top + previous.pos.y + dy * mid)]
                    val after = if (i == cuts.lastIndex) destination
                        else if (previous.pos.x + dx * mid <= width / 2.0 - origin.left) row.first else row.last
                    if (after == owner) continue
                    val boundary = intermediate(previous, next, t)
                    if (t != 0.0) add(boundary)
                    finish()
                    owner = after
                    if (t != 1.0) add(boundary)
                }
            }
            add(next)
            previous = next
        }
        finish()
        return parts
    }

    private fun intermediate(a: Sample, b: Sample, t: Double): Sample {
        fun lerp(from: Float, to: Float) = from + (to - from) * t.toFloat()
        val sample = Sample(a.pos + (b.pos - a.pos) * t.toFloat(), lerp(a.pressure, b.pressure),
            lerp(a.width, b.width), (a.time + (b.time - a.time) * t).roundToLong(),
            lerp(a.tiltX, b.tiltX), lerp(a.tiltY, b.tiltY), a.hasPressure || b.hasPressure)
        if (a.subMillisecond == 0f && b.subMillisecond == 0f) return sample
        val time = (a.preciseTime + (b.preciseTime - a.preciseTime) * t).toFloat()
        return sample.atTime(time.toDouble())
    }

    companion object {
        const val MAX_READING_PAGES = OfficeContract.MAX_PDF_PAGES
    }
}
