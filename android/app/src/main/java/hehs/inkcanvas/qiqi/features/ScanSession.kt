package hehs.inkcanvas.qiqi.features

import org.json.JSONArray
import java.io.InputStream
import java.io.SequenceInputStream
import java.util.Base64
import java.util.Enumeration

/** Normalized source coordinates, clockwise from the top left, just like PaperScanModel.ts. */
internal val fullSheet = listOf(0.0, 0.0, 1.0, 0.0, 1.0, 1.0, 0.0, 1.0)

internal fun validSheet(points: List<Double>): Boolean {
    if (points.size != 8 || points.any { !it.isFinite() || it !in 0.0..1.0 }) return false
    return (0..3).all { i ->
        val a = i * 2
        val b = (a + 2) % 8
        val c = (a + 4) % 8
        (points[b] - points[a]) * (points[c+1] - points[b+1]) -
            (points[b+1] - points[a+1]) * (points[c] - points[b]) >= OfficeContract.SCAN_MIN_CROSS
    }
}

internal fun moveCorner(points: List<Double>, corner: Int, x: Double, y: Double, marking: Boolean = false): List<Double> {
    if (corner !in 0..3 || points.size != 8 || !x.isFinite() || !y.isFinite()) return points
    val next = points.toMutableList()
    next[corner * 2] = x.coerceIn(0.0, 1.0)
    next[corner * 2 + 1] = y.coerceIn(0.0, 1.0)
    return if (marking || validSheet(next)) next else points
}

internal data class ScanPage(val encoded: String, val width: Int, val height: Int, val corners: List<Double> = fullSheet) {
    init {
        require(width in 1..OfficeContract.SCAN_EDGE && height in 1..OfficeContract.SCAN_EDGE)
        require(encoded.startsWith("/9j/") && encoded.length in 4..OfficeContract.SCAN_PAGE_CHARS)
        require(encoded.length % 4 == 0 && encoded.all {
            it in 'A'..'Z' || it in 'a'..'z' || it in '0'..'9' || it == '+' || it == '/' || it == '='
        })
        require(validSheet(corners))
    }
    fun bytes(): ByteArray = Base64.getDecoder().decode(encoded)
}

internal data class Correction(
    val corners: List<Double>,
    val filter: Int = 1,
    val turns: Int = 0,
    val mirror: Boolean = false
) {
    init {
        require(validSheet(corners) && filter in OfficeContract.scanFilters.indices && turns in 0..3)
    }
}

internal fun comparisonPages(total: Int, selected: Int, size: Int): List<Int> {
    if (size != 2 && size != 4 || total !in size..OfficeContract.SCAN_PAGE_LIMIT) return emptyList()
    val start = if (selected in 0 until total) selected else 0
    return List(size) { (start + it) % total }
}

internal fun selectComparisonPage(current: List<Int>, slot: Int, index: Int, total: Int): List<Int> {
    if (slot !in current.indices || index !in 0 until total || current[slot] == index) return current
    return current.toMutableList().apply {
        val previous = indexOf(index)
        if (previous >= 0) this[previous] = this[slot]
        this[slot] = index
    }
}

/** Session gallery. New pages are staged and checked as a batch before any existing page changes. */
internal class ScanBook {
    var pages = emptyList<ScanPage>()
        private set
    var selected = -1
        private set

    fun select(index: Int) {
        require(index in pages.indices)
        selected = index
    }

    fun save(page: ScanPage, replace: Int = -1) {
        require(replace == -1 || replace in pages.indices)
        val next = pages.toMutableList()
        if (replace == -1) next.add(page) else next[replace] = page
        checkScanBatch(next)
        pages = next
        selected = if (replace >= 0) replace else next.lastIndex
    }

    fun move(to: Int) {
        require(selected in pages.indices && to in pages.indices)
        if (selected != to) {
            pages = pages.toMutableList().apply { add(to, removeAt(selected)) }
            selected = to
        }
    }

    fun delete() {
        require(selected in pages.indices)
        pages = pages.toMutableList().apply { removeAt(selected) }
        selected = minOf(selected, pages.lastIndex)
    }

    fun clear() {
        pages = emptyList()
        selected = -1
    }
}

private fun checkScanBatch(pages: List<ScanPage>) {
    if (pages.size !in 1..OfficeContract.SCAN_PAGE_LIMIT ||
        pages.sumOf { it.encoded.length } > OfficeContract.SCAN_TEXT_LIMIT) throw OfficeSizeException()
}

/** Reuse the offline WebView's perspective transform, filters and PDF exporter for both mobile hosts. */
internal class ScanSession(
    private val renderer: OfficeTransport,
    private val transfer: (InputStream, Long) -> Unit
) {
    private fun page(data: Any): ScanPage {
        val row = data as JSONArray
        val shape = row.getJSONArray(3)
        require(shape.length() == 8)
        val points = List(8) { shape.getDouble(it) }
        return ScanPage(row.getString(0), row.getInt(1), row.getInt(2), points)
    }

    fun open(original: ByteArray): ScanPage {
        require(original.isNotEmpty() && original.size <= OfficeContract.MAX_DOCUMENT)
        original.inputStream().use { transfer(it, original.size.toLong()) }
        return page(renderer.request("openScan"))
    }

    fun render(correction: Correction): ScanPage = page(renderer.request("renderScan",
        correction.corners.toDoubleArray(), correction.filter, correction.turns, correction.mirror))

    /** Stream the exact JSON byte count without materializing a second copy of the gallery. */
    private fun send(pages: List<ScanPage>) {
        checkScanBatch(pages)
        val total = 1L + pages.sumOf { it.encoded.length + 3 }
        val pieces = sequence {
            for ((index, page) in pages.withIndex()) {
                yield((if (index == 0) "[\"" else ",\"").byteInputStream())
                yield(page.encoded.byteInputStream(Charsets.US_ASCII))
                yield("\"".byteInputStream())
            }
            yield("]".byteInputStream())
        }.iterator()
        val parts = object : Enumeration<InputStream> {
            override fun hasMoreElements() = pieces.hasNext()
            override fun nextElement() = pieces.next()
        }
        SequenceInputStream(parts).buffered(OfficeContract.CHUNK).use { transfer(it, total) }
    }

    fun compare(pages: List<ScanPage>): ScanPage {
        require(pages.size == 2 || pages.size == 4)
        send(pages)
        return page(renderer.request("scanImage", false))
    }

    fun png(pages: List<ScanPage>): ByteArray {
        require(pages.size in listOf(1, 2, 4))
        send(pages)
        val value = renderer.request("scanImage", true, maxChars = 24 * 1024 * 1024) as JSONArray
        return Base64.getDecoder().decode(value.getString(0)).also {
            require(it.size >= 8 && it.copyOfRange(0, 8).contentEquals(
                byteArrayOf(0x89.toByte(), 80, 78, 71, 13, 10, 26, 10)))
        }
    }

    fun pdf(pages: List<ScanPage>): ByteArray {
        send(pages)
        val value = renderer.request("scanPdf", maxChars = OfficeContract.MAX_DOCUMENT) as String
        return Base64.getDecoder().decode(value).also {
            require(it.size > 5 && String(it, 0, 5, Charsets.US_ASCII) == "%PDF-")
        }
    }
}
