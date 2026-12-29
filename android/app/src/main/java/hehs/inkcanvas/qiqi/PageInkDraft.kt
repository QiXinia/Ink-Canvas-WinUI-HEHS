package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.board.MAX_ELEMENTS
import hehs.inkcanvas.qiqi.board.MAX_POINTS
import hehs.inkcanvas.qiqi.board.Stroke
import hehs.inkcanvas.qiqi.features.OfficeContract
import java.io.ByteArrayOutputStream
import java.io.DataOutputStream
import java.nio.ByteBuffer
import java.security.MessageDigest
import java.util.Base64
import java.util.concurrent.ConcurrentHashMap

internal typealias InkPages = Map<Int, List<Stroke>>

/** The schema, original bytes, page count and editable stamp order must all match before applying a delta. */
internal class PageInkTarget(val source: PageInkSource, val count: Int, val original: InkPages = emptyMap(),
                             private val formerOriginal: InkPages = emptyMap()) {
    val name: String
    val scope: ByteArray
    private val layouts = ConcurrentHashMap<Int, ByteArray>()

    init {
        require(count > 0 && original.keys.all { it in 0 until count } && original.keys.containsAll(formerOriginal.keys))
        val hash = MessageDigest.getInstance("SHA-256")
        hash.update("reader-ink-v1/${source.kind}/".toByteArray())
        val document = hash.digest(source.digest)
        name = Base64.getUrlEncoder().withoutPadding().encodeToString(document) + ".ink"
        hash.update(document)
        hash.update(count.toString().toByteArray())
        for ((page, strokes) in original.toSortedMap()) {
            hash.update("/$page/".toByteArray())
            // The source digest and the previously visible IDs still authenticate older drafts.
            for (stroke in formerOriginal[page] ?: strokes) hash.update(stroke.id.toByteArray())
        }
        scope = hash.digest()
    }

    /** Called by the document worker, never from a pen event. No page images are retained. */
    fun noteLayout(index: Int, jpeg: ByteArray): ByteArray {
        require(source.word && index in 0 until count)
        val fingerprint = PageInkSource.sha256(jpeg)
        layouts[index] = fingerprint
        return fingerprint
    }

    private fun Stroke.isPen() = !shape && source == null && frame == null

    /** Retained originals stay in their original order. Only a cut through existing ink needs insertion slots. */
    fun encode(ink: PageInkSnapshot, now: Long): ByteArray? {
        val pages = (original.keys + ink.pages).sorted().filter { index ->
            val old = original[index].orEmpty()
            val next = ink.strokes(index, INK_PAGE_WIDTH)
            old !== next && (old.size != next.size || old.indices.any { old[it] !== next[it] })
        }
        if (pages.isEmpty()) return null
        require(pages.size <= pageLimit())
        val buffer = ByteArrayOutputStream()
        val out = DataOutputStream(buffer)
        out.writeLong(now)
        // A negative page count marks indices in the fully restored baseline.
        out.writeInt(if (formerOriginal.isEmpty()) pages.size else -pages.size)
        for (index in pages) {
            require(index in 0 until count)
            out.writeInt(index)
            if (source.word) out.write(checkNotNull(layouts[index]))
            val old = original[index].orEmpty()
            val next = ink.strokes(index, INK_PAGE_WIDTH)
            val existing = old.mapTo(mutableSetOf()) { it.id }
            val added = ArrayList<Stroke>()
            val kept = BooleanArray(old.size)
            var cursor = 0
            var interleaved = false
            for (stroke in next) {
                if (existing.add(stroke.id)) {
                    require(stroke.isPen())
                    added += stroke
                } else {
                    while (cursor < old.size && old[cursor] !== stroke) cursor++
                    require(cursor < old.size)
                    kept[cursor++] = true
                    if (added.isNotEmpty()) interleaved = true
                }
            }
            out.writeInt(old.size - next.size + added.size)
            for (i in kept.indices) if (!kept[i]) out.writeInt(i)
            // Preserve the original record byte-for-byte for deletion and append-only changes.
            if (interleaved) out.writeInt(WITH_POSITIONS)
            out.writeInt(added.size)
            if (interleaved) {
                var indexInAdded = 0
                for (i in next.indices) if (next[i] === added.getOrNull(indexInAdded)) {
                    out.writeInt(i)
                    indexInAdded++
                }
            }
            if (added.isNotEmpty()) {
                val bytes = PdfInkBinary.encode(added)
                out.writeInt(bytes.data.size)
                out.write(bytes.data)
                out.write(bytes.layers)
            }
            require(out.size() <= MAX_BYTES)
        }
        return buffer.toByteArray()
    }

    /** Decode all pages or none. The caller verifies each Word page on the Office renderer's own worker. */
    fun decode(bytes: ByteArray, now: Long): PageInkDraft {
        require(bytes.size in 12..MAX_BYTES)
        val input = ByteBuffer.wrap(bytes)
        fun take(size: Int): ByteArray {
            require(size in 0..input.remaining())
            return ByteArray(size).also { input.get(it) }
        }
        require(input.long in (now - RETENTION)..now)
        val countField = input.int
        val restoredBaseline = countField < 0
        require(!restoredBaseline || formerOriginal.isNotEmpty())
        val total = if (restoredBaseline) -countField else countField
        require(total in 1..pageLimit())
        var elements = MAX_ELEMENTS
        var points = MAX_POINTS
        val changes = mutableMapOf<Int, List<Stroke>>()
        val checks = mutableMapOf<Int, ByteArray>()
        repeat(total) {
            val index = input.int
            require(index in 0 until count && index !in changes)
            if (source.word) checks[index] = take(32)
            val baseline = original[index].orEmpty()
            val former = formerOriginal[index].takeUnless { restoredBaseline }
            val old = former ?: baseline
            val removed = input.int
            require(removed in 0..old.size)
            val deleted = BooleanArray(old.size)
            repeat(removed) {
                val position = input.int
                require(position in old.indices && !deleted[position])
                deleted[position] = true
            }
            val marker = input.int
            val added = if (marker == WITH_POSITIONS) input.int else marker
            require(added in 0..elements && removed + added > 0)
            val retained = old.filterIndexedTo(mutableListOf()) { i, _ -> !deleted[i] }
            val size = retained.size + added
            require(size <= MAX_ELEMENTS)
            val positions = if (marker == WITH_POSITIONS) {
                require(added > 0 && retained.isNotEmpty())
                var prior = -1
                IntArray(added) {
                    input.int.also { require(it in (prior + 1) until size); prior = it }
                }
            } else null
            var result = retained
            if (added > 0) {
                val payload = PdfPayload(take(input.int), take(added))
                val strokes = PdfInkBinary.decode(payload)
                val ids = baseline.mapTo(mutableSetOf()) { it.id }
                require(strokes.size == added && strokes.all { it.isPen() && ids.add(it.id) })
                elements -= added
                points -= strokes.sumOf { it.samples.size }
                require(points >= 0)
                if (positions == null) result.addAll(strokes)
                else {
                    // A linear merge also keeps unchanged shape metadata out of the recovery file.
                    var inserted = 0
                    result = MutableList(size) { slot ->
                        if (inserted < added && positions[inserted] == slot) strokes[inserted++]
                        else retained[slot - inserted]
                    }
                }
            }
            changes[index] = if (former == null) result else restoreOldPage(former, result, baseline)
        }
        require(!input.hasRemaining())
        return PageInkDraft(changes, checks)
    }

    /** Keep the earlier draft's deletions and relative insertions alongside newly recovered strokes. */
    private fun restoreOldPage(former: List<Stroke>, edited: List<Stroke>, baseline: List<Stroke>): List<Stroke> {
        val formerIds = former.mapTo(mutableSetOf()) { it.id }
        val before = mutableMapOf<String, List<Stroke>>()
        var pending = mutableListOf<Stroke>()
        for (stroke in edited) {
            if (stroke.id !in formerIds) pending.add(stroke)
            else {
                before[stroke.id] = pending
                pending = mutableListOf()
            }
        }
        return buildList {
            for (stroke in baseline) {
                val inserted = before[stroke.id]
                if (inserted != null) {
                    addAll(inserted)
                    add(stroke)
                } else if (stroke.id !in formerIds) add(stroke)
            }
            addAll(pending)
            require(size <= MAX_ELEMENTS)
        }
    }

    private fun pageLimit() = minOf(count, if (source.word) 64 else OfficeContract.MAX_PDF_PAGES)

    companion object {
        private const val WITH_POSITIONS = -1
        const val MAX_BYTES = 8 * 1024 * 1024
        const val RETENTION = 7L * 24 * 60 * 60 * 1000
    }
}

internal class PageInkDraft(val changes: InkPages, private val layouts: Map<Int, ByteArray>) {
    fun verify(target: PageInkTarget, render: (Int) -> ByteArray) {
        for ((index, saved) in layouts) {
            if (Thread.currentThread().isInterrupted) throw InterruptedException()
            require(saved.contentEquals(target.noteLayout(index, render(index))))
        }
    }
}
