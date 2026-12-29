package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.board.Stroke
import java.util.UUID

internal data class PdfPageStrokes(val current: List<Stroke>, val former: List<Stroke>? = null)

private val pdfStrokeOrder = compareBy<Stroke> { it.layer }.thenBy { it.order ?: 0L }

/** Restore genuinely different strokes from older Harmony stamps that reused a short file ID. */
internal fun restorePdfStrokeIdentities(page: Int, groups: List<List<Stroke>>): PdfPageStrokes {
    val previous = LinkedHashMap<String, Stroke>()
    val collisions = mutableSetOf<String>()
    for (group in groups.asReversed()) for (stroke in group) {
        if (previous.put(stroke.id, stroke) != null && repeatedPdfId(stroke.id)) collisions.add(stroke.id)
    }
    if (collisions.isEmpty()) return PdfPageStrokes(previous.values.sortedWith(pdfStrokeOrder))

    val distinct = LinkedHashMap<String, Pair<String, Stroke>>()
    val alternatives = mutableMapOf<String, MutableList<Stroke>>()
    val occupied = previous.keys.toMutableSet()
    var remainingPoints = 1_000_000
    var nextId = 0
    fun equivalent(a: Stroke, b: Stroke): Boolean {
        if (a === b) return true
        if (a.samples.size != b.samples.size || a.samples.size > remainingPoints || a.style != b.style ||
            a.layer != b.layer || a.shape != b.shape || a.source != b.source || a.frame != b.frame) return false
        remainingPoints -= a.samples.size
        return a.samples == b.samples
    }
    fun mint(source: String): String {
        while (true) {
            val name = "inkcanvas/pdf-legacy/$page/$source/${nextId++}"
            val id = UUID.nameUUIDFromBytes(name.toByteArray(Charsets.UTF_8)).toString()
            if (occupied.add(id)) return id
        }
    }
    for (group in groups.asReversed()) for (stroke in group) {
        val source = stroke.id
        val restored = if (source !in collisions || equivalent(previous.getValue(source), stroke)) stroke else {
            val candidates = alternatives.getOrPut(source, ::mutableListOf)
            val shared = candidates.firstOrNull { equivalent(it, stroke) }
            stroke.copy(id = shared?.id ?: mint(source)).also {
                if (shared == null && candidates.size < 16) candidates.add(it)
            }
        }
        distinct[restored.id] = source to restored
    }
    val orderInSource = previous.keys.withIndex().associate { it.value to it.index }
    val current = distinct.values.sortedWith { a, b ->
        val paint = pdfStrokeOrder.compare(a.second, b.second)
        if (paint != 0) paint else orderInSource.getValue(a.first).compareTo(orderInSource.getValue(b.first))
    }.map { it.second }
    return PdfPageStrokes(current, previous.values.sortedWith(pdfStrokeOrder).takeIf { it.size != current.size })
}

/** PDF writes the first three UUID fields little-endian. Test the identity in its wire order. */
private fun repeatedPdfId(id: String): Boolean {
    val uuid = UUID.fromString(id)
    val high = uuid.mostSignificantBits
    val low = uuid.leastSignificantBits
    val pattern = low.toInt()
    return (low ushr 32).toInt() == pattern && Integer.reverseBytes((high ushr 32).toInt()) == pattern &&
        Integer.rotateLeft(Integer.reverseBytes(high.toInt()), 16) == pattern
}
