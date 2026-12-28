package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.board.Affine
import hehs.inkcanvas.qiqi.board.MAX_ELEMENTS
import hehs.inkcanvas.qiqi.board.MAX_POINTS
import hehs.inkcanvas.qiqi.board.Stroke
import hehs.inkcanvas.qiqi.features.OfficeContract
import hehs.inkcanvas.qiqi.features.OfficeTransport
import org.json.JSONArray
import java.io.File
import java.util.Base64

/** Decode four-character-aligned blocks to avoid allocating another complete copy of a classroom PDF. */
internal fun writePdfFrame(encoded: String, output: File, limit: Int) {
    val decoder = Base64.getDecoder()
    require(encoded.isNotEmpty())
    var remaining = limit
    output.outputStream().buffered(64 * 1024).use { stream ->
        for (offset in encoded.indices step 65536) {
            if (Thread.currentThread().isInterrupted) throw InterruptedException()
            val end = minOf(offset + 65536, encoded.length)
            val chunk = encoded.substring(offset, end)
            if (end != encoded.length) require('=' !in chunk)
            val bytes = decoder.decode(chunk)
            if (offset == 0) require(bytes.size >= 5 && bytes.copyOfRange(0, 5).contentEquals("%PDF-".toByteArray()))
            remaining -= bytes.size
            if (remaining < 0) throw MediaLimitException()
            stream.write(bytes)
        }
    }
}

/** The original content URI is read-only. All parsing and stamp removal operate on cache files. */
internal data class PdfInput(
    val file: File, val pageCount: Int, val mayHaveInk: Boolean, val recoverySource: PageInkSource? = null,
    val requiresSecurityCheck: Boolean = false
) {
    val canExtract get() = mayHaveInk && file.length() <= OfficeContract.MAX_DOCUMENT

    companion object {
        fun inspect(file: File): PdfInput {
            val (hasInk, source) = PageInkSource.pdf(file)
            // Let the isolated viewer authenticate and request the password when needed.
            if (source == null) return PdfInput(file, 0, hasInk, requiresSecurityCheck = true)
            val count = try { file.readPdf { it.pageCount.also { n -> require(n in 1..OfficeContract.MAX_PDF_PAGES) } } }
            catch (_: SecurityException) { return PdfInput(file, 0, hasInk, requiresSecurityCheck = true) }
            return PdfInput(file, count, hasInk, source)
        }
    }
}

/** Windows, Harmony and Android write the annotation dictionary outside compressed object streams. */
internal fun File.hasInkMarker(): Boolean = PageInkSource.pdf(this).first

/** We strip only the records that fully decoded on selected pages. Other PDF annotations stay intact. */
internal data class PdfEdits(
    val indices: IntArray, val strokes: Map<Int, List<Stroke>>, val hasLegacy: Boolean
) {
    fun writeBackground(transport: OfficeTransport, output: File) {
        check(indices.isNotEmpty())
        val encoded = transport.request("stripPdfInk", indices, maxChars = 88 * 1024 * 1024) as String
        writePdfFrame(encoded, output, 66 * 1024 * 1024)
    }

    companion object {
        fun read(transport: OfficeTransport, selectedPages: List<Int>? = null, normalized: Boolean = false): PdfEdits {
            val mode = if (normalized) "readPages" else "read"
            val records = transport.request("pdfInk", mode, maxChars = 68 * 1024 * 1024) as JSONArray
            val selected = selectedPages?.toSet()
            if (records.length() > MAX_ELEMENTS) throw MediaLimitException()
            val accepted = mutableListOf<Int>()
            val byPage = mutableMapOf<Int, MutableList<List<Stroke>>>()
            var points = MAX_POINTS
            var elements = MAX_ELEMENTS - (selected?.size ?: 0)
            var legacy = records.length() == 0
            for (i in 0 until records.length()) {
                if (Thread.currentThread().isInterrupted) throw InterruptedException()
                val row = records.getJSONObject(i)
                val page = row.getInt("page")
                if (page < 0 || (selected != null && page !in selected)) continue
                val decoded = try {
                    fun bytes(key: String) = Base64.getDecoder().decode(row.optString(key))
                    val ink = PdfInkBinary.decode(PdfPayload(bytes("data"), bytes("layers"), bytes("contours")))
                    if (normalized) {
                        val width = row.getDouble("width").toFloat()
                        require(width in 1f..1_000_000f)
                        val toPage = Affine.scale(INK_PAGE_WIDTH * .75f / width)
                        ink.map { it.transformed(toPage) }
                    } else ink
                } catch (_: Exception) { emptyList() }
                if (decoded.isEmpty()) {
                    legacy = true
                    continue
                }
                points -= decoded.sumOf { it.samples.size }
                elements -= decoded.size
                if (points < 0 || elements < 0) throw MediaLimitException()
                byPage.getOrPut(page) { mutableListOf() }.add(decoded)
                accepted += i
            }
            // The shared renderer visits annotations back to front. Restore stacking order without
            // reversing strokes inside a single Windows or Android stamp, and deduplicate file IDs.
            val strokes = byPage.mapValues { (_, groups) ->
                val unique = LinkedHashMap<String, Stroke>()
                for (group in groups.asReversed()) for (stroke in group) unique[stroke.id] = stroke
                unique.values.sortedWith(compareBy<Stroke> { it.layer }.thenBy { it.order ?: 0L })
            }
            return PdfEdits(accepted.toIntArray(), strokes, legacy)
        }
    }
}
