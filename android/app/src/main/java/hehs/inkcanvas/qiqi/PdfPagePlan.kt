package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.board.Affine
import hehs.inkcanvas.qiqi.board.Stroke
import hehs.inkcanvas.qiqi.features.OfficeContract

internal const val MAX_ORGANIZER_PAGES = OfficeContract.MAX_PDF_PAGES

/** Source identity never changes. Turns are relative to the page as displayed by the reader. */
internal data class PdfSlot(val source: Int, val turns: Int = 0) {
    init { require(source >= 0 && turns in 0..3) }

    /** The output is in top-left page coordinates, using the final display dimensions. */
    fun strokes(ink: PageInkSnapshot, width: Float, height: Float): List<Stroke> {
        require(width.isFinite() && height.isFinite() && width > 0 && height > 0)
        val original = ink.strokes(source, if (turns % 2 == 0) width else height)
        val rotation = when (turns) {
            1 -> Affine(0f, 1f, -1f, 0f, width, 0f)
            2 -> Affine(-1f, 0f, 0f, -1f, width, height)
            3 -> Affine(0f, -1f, 1f, 0f, 0f, height)
            else -> return original
        }
        return original.map { it.transformed(rotation) }
    }
}

internal class PdfArrangement(entries: List<PdfSlot>) {
    val pages = entries.toList()
    val sources = pages.map { it.source }.toSet()
    init {
        require(pages.size in 1..MAX_ORGANIZER_PAGES && sources.size == pages.size)
    }

    fun arguments(ink: PageInkSnapshot): IntArray {
        val result = IntArray(pages.size * 3)
        for ((index, slot) in pages.withIndex()) {
            result[index * 3] = slot.source
            result[index * 3 + 1] = slot.turns
            result[index * 3 + 2] = if (slot.source in ink.pages) 1 else 0
        }
        return result
    }
}

/** Mirrors Harmony's PdfPagePlan. Range numbers refer to visible positions after earlier edits. */
internal class PdfPagePlan(count: Int, current: Int) {
    private data class State(val pages: List<PdfSlot>, val selected: List<Int>)
    private val original: List<PdfSlot>
    private var state: State
    private val previous = ArrayDeque<State>()
    private val next = ArrayDeque<State>()

    init {
        require(count in 1..MAX_ORGANIZER_PAGES && current in 0 until count)
        original = List(count) { PdfSlot(it) }
        state = State(original, listOf(current))
    }

    val pages get() = state.pages
    val selected get() = state.selected
    val changed get() = pages != original
    val canUndo get() = previous.isNotEmpty()
    val canRedo get() = next.isNotEmpty()
    val canRemove get() = selected.isNotEmpty() && selected.size < pages.size

    fun selectedPages(): List<PdfSlot> {
        val source = pages.associateBy { it.source }
        return selected.map(source::getValue)
    }

    fun toggle(source: Int) {
        if (pages.none { it.source == source }) return
        val checked = selected.toMutableSet()
        if (!checked.add(source)) checked.remove(source)
        state = state.copy(selected = pages.mapNotNull { it.source.takeIf(checked::contains) })
    }

    fun selectRange(range: String) {
        val positions = pageRange(range, pages.size, pages.size)
        state = state.copy(selected = positions.map { pages[it].source })
    }

    fun selectAllOrNone() {
        state = state.copy(selected = if (selected.size == pages.size) emptyList() else pages.map { it.source })
    }

    fun canMove(delta: Int): Boolean = selected.isNotEmpty() && when (delta) {
        -1 -> pages.first().source !in selected
        1 -> pages.last().source !in selected
        else -> false
    }

    private fun commit(order: List<PdfSlot>, selection: List<Int> = selected) {
        if (previous.size == 32) previous.removeFirst()
        previous.addLast(state)
        next.clear()
        state = State(order, selection)
    }

    fun move(delta: Int) {
        if (!canMove(delta)) return
        val updated = pages.toMutableList()
        val checked = selected.toSet()
        val indices = if (delta < 0) 1..updated.lastIndex else (updated.lastIndex - 1) downTo 0
        for (i in indices) {
            val item = updated[i]
            if (item.source !in checked) continue
            updated[i] = updated[i + delta]
            updated[i + delta] = item
        }
        commit(updated)
    }

    fun rotate(delta: Int) {
        if (selected.isEmpty() || (delta != -1 && delta != 1)) return
        val checked = selected.toSet()
        commit(pages.map { if (it.source in checked) it.copy(turns = (it.turns + delta + 4) % 4) else it })
    }

    fun remove() {
        if (!canRemove) return
        val first = pages.indexOfFirst { it.source == selected.first() }
        val removed = selected.toSet()
        val kept = pages.filterNot { it.source in removed }
        commit(kept, listOf(kept[minOf(first, kept.lastIndex)].source))
    }

    fun reset() {
        if (changed) commit(original, selected.sorted())
    }

    fun undo() {
        if (!canUndo) return
        next.addLast(state)
        state = previous.removeLast()
    }

    fun redo() {
        if (!canRedo) return
        previous.addLast(state)
        state = next.removeLast()
    }
}
