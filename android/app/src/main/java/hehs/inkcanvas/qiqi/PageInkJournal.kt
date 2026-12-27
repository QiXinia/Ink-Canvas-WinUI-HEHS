package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.board.Affine
import hehs.inkcanvas.qiqi.board.MAX_ELEMENTS
import hehs.inkcanvas.qiqi.board.MAX_POINTS
import hehs.inkcanvas.qiqi.board.Stroke
import hehs.inkcanvas.qiqi.board.StrokeJson
import org.json.JSONArray

/** The same 1000-unit page width as Harmony's courseware session, independent of zoom and raster resolution. */
internal const val INK_PAGE_WIDTH = 1000f

internal class PageInkSnapshot(private val content: Map<Int, List<Stroke>>) {
    val pages get() = content.keys
    fun sameAs(other: PageInkSnapshot) = pages == other.pages && content.all { (key, value) -> value === other.content[key] }

    fun strokes(index: Int, width: Float): List<Stroke> {
        require(width.isFinite() && width > 0)
        val source = content[index].orEmpty()
        if (width == INK_PAGE_WIDTH) return source
        val scale = Affine.scale(width / INK_PAGE_WIDTH)
        return source.map { it.transformed(scale) }
    }

    fun json(index: Int, width: Float): String {
        val entries = JSONArray()
        for (stroke in strokes(index, width)) entries.put(StrokeJson.write(stroke))
        return entries.toString()
    }
}

/** One gesture may publish several pages. Never commit or undo only half of a crossing stroke. */
internal class PageInkJournal {
    private class Edit(
        val before: Map<Int, List<Stroke>>, val after: Map<Int, List<Stroke>>, val cost: Int
    )
    private val content = mutableMapOf<Int, List<Stroke>>()
    private val saved = mutableMapOf<Int, List<Stroke>>()
    private val undo = mutableListOf<Edit>()
    private val redo = mutableListOf<Edit>()
    private var count = 0
    private var points = 0
    val dirty get() = content.size != saved.size || content.any { (page, value) -> value !== saved[page] }

    fun changedPages() = (content.keys + saved.keys).filterTo(mutableSetOf()) { content[it] !== saved[it] }

    fun reset(initial: Map<Int, List<Stroke>>) {
        val entries = initial.filterValues { it.isNotEmpty() }
        val items = entries.values.sumOf { it.size }
        val samples = entries.values.sumOf { ink -> ink.sumOf { it.samples.size } }
        require(items <= MAX_ELEMENTS && samples <= MAX_POINTS && entries.keys.all { it >= 0 })
        content.clear()
        content.putAll(entries)
        count = items
        points = samples
        markSaved()
        undo.clear()
        redo.clear()
    }

    fun markSaved() { saved.clear(); saved.putAll(content) }
    fun snapshot() = PageInkSnapshot(content.toMap())
    fun strokes(page: Int) = content[page].orEmpty()
    fun canUndo(page: Int?) = eligible(undo, page) >= 0
    fun canRedo(page: Int?) = eligible(redo, page) >= 0

    // Continuous view follows gesture order. In single-page view, independent edits can
    // still be reverted locally, unless that would discard a newer edit on another page.
    private fun eligible(history: List<Edit>, page: Int?): Int {
        if (page == null) return history.lastIndex
        val index = history.indexOfLast { page in it.before }
        if (index < 0) return -1
        val affected = history[index].before.keys
        for (i in index + 1 until history.size) if (history[i].before.keys.any { it in affected }) return -1
        return index
    }

    private fun replace(next: Map<Int, List<Stroke>>): Boolean {
        var items = count.toLong()
        var samples = points.toLong()
        for ((page, entries) in next) {
            val old = strokes(page)
            items += entries.size - old.size
            samples += entries.sumOf { it.samples.size.toLong() } - old.sumOf { it.samples.size }
        }
        if (items > MAX_ELEMENTS || samples > MAX_POINTS) return false
        for ((page, strokes) in next) {
            if (strokes.isEmpty()) content.remove(page) else content[page] = strokes
        }
        count = items.toInt()
        points = samples.toInt()
        return true
    }

    fun change(page: Int, next: List<Stroke>): Boolean = change(mapOf(page to next))

    fun change(pages: Map<Int, List<Stroke>>): Boolean {
        require(pages.keys.all { it >= 0 })
        val next = pages.filter { (page, entries) ->
            val old = strokes(page)
            old !== entries && (old.isNotEmpty() || entries.isNotEmpty())
        }
        if (next.isEmpty()) return true
        val old = next.keys.associateWith(::strokes)
        if (!replace(next)) return false
        // A crossing edit can link previously independent redo chains.
        val changed = next.keys.toMutableSet()
        for (i in redo.indices.reversed()) {
            if (redo[i].before.keys.any { it in changed }) changed.addAll(redo.removeAt(i).before.keys)
        }
        val cost = next.entries.sumOf { (page, after) -> changedSamples(old.getValue(page), after) } +
            (old.values.sumOf { it.size } + next.values.sumOf { it.size }) / 6
        undo += Edit(old, next, cost)
        // Bound retained history across the document, even when annotating hundreds of slides.
        while (undo.size + redo.size > 80 || (undo.size + redo.size > 1 &&
                undo.sumOf { it.cost } + redo.sumOf { it.cost } > MAX_POINTS * 2)) {
            if (undo.size > 1) undo.removeAt(0) else redo.removeAt(0)
        }
        return true
    }

    // A cut may replace a long stroke with two equally long fragments. A net point
    // count would miss all the samples held by history. Trim the shared list ends.
    private fun changedSamples(before: List<Stroke>, after: List<Stroke>): Int {
        var first = 0
        val common = minOf(before.size, after.size)
        while (first < common && before[first] === after[first]) first++
        var suffix = 0
        while (first + suffix < common &&
            before[before.lastIndex - suffix] === after[after.lastIndex - suffix]) suffix++
        return maxOf(before.subList(first, before.size - suffix).sumOf { it.samples.size },
            after.subList(first, after.size - suffix).sumOf { it.samples.size })
    }

    fun undo(page: Int?): Boolean {
        val index = eligible(undo, page)
        if (index < 0) return true
        if (!replace(undo[index].before)) return false
        redo.add(undo.removeAt(index))
        return true
    }

    fun redo(page: Int?): Boolean {
        val index = eligible(redo, page)
        if (index < 0) return true
        if (!replace(redo[index].after)) return false
        undo.add(redo.removeAt(index))
        return true
    }
}
