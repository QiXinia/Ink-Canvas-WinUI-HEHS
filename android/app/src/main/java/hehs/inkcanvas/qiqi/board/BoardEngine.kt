package hehs.inkcanvas.qiqi.board

import java.util.ArrayDeque
import java.util.Collections
import kotlin.math.abs
import kotlin.math.hypot
import kotlin.math.max
import kotlin.math.min

internal enum class SelectionMembership { REPLACE, ADD, TOGGLE }
internal enum class SelectionLayerOrder { TO_FRONT, FORWARD, BACKWARD, TO_BACK }

private fun Element.selectionUnit() = group?.let { true to it } ?: (false to id)

/** UI-independent editor. Each user command publishes a new immutable page and one undo record. */
internal class BoardEngine {
    private data class State(val file: BoardFile, val token: Long, val retainedSelection: Set<String>? = null,
                             val frame: ObjectFrame? = null, val returnFrame: ObjectFrame? = null)
    private val undo = ArrayDeque<State>()
    private val redo = ArrayDeque<State>()
    private var token = 0L
    private var savedToken = 0L
    var revision: Long = 0L
        private set
    var file: BoardFile = BoardFile()
        private set
    var selection: Set<String> = emptySet()
        private set
    private var frameHint: ObjectFrame? = null
    var onChanged: (() -> Unit)? = null
    var onLimitReached: (() -> Unit)? = null

    val canUndo get() = undo.isNotEmpty()
    val canRedo get() = redo.isNotEmpty()
    val dirty get() = savedToken != token
    val page get() = file.page
    private val selectedObject get() = if (selection.size == 1)
        page.elements.firstOrNull { it.id in selection } as? BoardObject else null
    val selectedText get() = selectedObject?.takeIf { it.kind == ObjectKind.TEXT }?.text
    val selectedFormula get() = selectedObject?.takeIf { it.kind == ObjectKind.FORMULA }
    val selectionBounds get() = if (selection.isEmpty()) null else
        page.elements.filter { it.id in selection }.map { it.bounds }.reduceOrNull(Box::union)
    val selectionFrame: ObjectFrame? get() = frameHint ?: selectedObject?.let { ObjectFrame(it.rect, it.transform) }
        ?: selectionBounds?.let { ObjectFrame(it, Affine.IDENTITY) }

    fun load(document: BoardFile) {
        file = document
        token = ++revision
        savedToken = token
        undo.clear()
        redo.clear()
        notify(emptySet())
    }

    fun markSaved() {
        savedToken = token
        onChanged?.invoke()
    }

    private fun notify(selected: Set<String> = selection, frame: ObjectFrame? = frameHint.takeIf { selected == selection }) {
        selection = selected
        frameHint = frame
        onChanged?.invoke()
    }

    private fun change(next: BoardFile, selected: Set<String> = emptySet(), retainSelectionInHistory: Boolean = false,
                       frame: ObjectFrame? = null): Boolean {
        if (!next.withinLimits()) {
            onLimitReached?.invoke()
            return false
        }
        val retained = selected.takeIf { retainSelectionInHistory && it.isNotEmpty() }
        undo.addLast(State(file, token, retained, frameHint.takeIf { retained == selection },
            frame.takeIf { retained != null }))
        redo.clear()
        file = next
        token = ++revision
        trimHistory()
        notify(selected, frame)
        return true
    }

    private fun trimHistory() {
        // Snapshots share untouched pages, points and images. A deleted multi-page import
        // can otherwise retain a full second copy of the media budget after subsequent imports.
        while (undo.size > 80) undo.removeFirst()
        if (undo.size < 2) return
        val live = file.main.pages + file.side?.pages.orEmpty()
        var media = live.sumOf { it.mediaBytes }
        var points = live.sumOf { it.pointCount }
        var keep = 0
        for (state in undo.descendingIterator()) {
            val previous = state.file.main.pages + state.file.side?.pages.orEmpty()
            val previousMedia = previous.sumOf { it.mediaBytes }
            val previousPoints = previous.sumOf { it.pointCount }
            if (keep > 0 && (previousMedia > media + MAX_MEDIA / 2 || previousPoints > points + MAX_POINTS / 2)) break
            keep++
            media = min(media, previousMedia)
            points = min(points, previousPoints)
        }
        while (undo.size > keep) undo.removeFirst()
    }

    fun undo() = restore(undo, redo)
    fun redo() = restore(redo, undo)
    private fun restore(source: ArrayDeque<State>, destination: ArrayDeque<State>) {
        val prior = source.pollLast() ?: return
        destination.addLast(State(file, token, prior.retainedSelection, prior.returnFrame, prior.frame))
        file = prior.file
        token = prior.token
        revision++
        notify(prior.retainedSelection.orEmpty(), prior.frame)
    }

    fun setViewport(viewport: Vec) {
        if (page.viewport.x > 0f && page.viewport.y > 0f) return
        file = file.changing(page.copy(viewport = viewport))
    }

    fun setView(view: Affine) {
        if (view == page.view || !view.valid()) return
        file = file.changing(page.copy(view = view))
        notify()
    }

    fun setPaper(background: BoardBackground) {
        if (background != page.paper) change(file.changing(page.copy(paper = background)), selection)
    }

    fun setSpacing(value: Float) {
        if (!value.isFinite()) return
        val spacing = value.coerceIn(12f, 160f)
        if (spacing != page.spacing) change(file.changing(page.copy(spacing = spacing)), selection)
    }

    fun rename(name: String) {
        val limited = name.trim().take(128)
        if (limited != page.name) change(file.changing(page.copy(name = limited)), selection)
    }

    fun goTo(index: Int) {
        if (index !in file.deck.pages.indices || index == file.deck.index) return
        file = file.replacing(file.deck.copy(index = index))
        notify(emptySet())
    }

    fun toggleSideBoard() {
        val side = file.side ?: Deck(listOf(BoardPage(paper = page.paper, spacing = page.spacing)))
        file = file.copy(side = side, inSide = !file.inSide)
        notify(emptySet())
    }

    fun addPage(duplicate: Boolean = false) {
        val added = if (duplicate) page.duplicate() else BoardPage(paper = page.paper, spacing = page.spacing)
        insertPages(listOf(added))
    }

    fun insertPages(added: List<BoardPage>, reuseBlank: Boolean = false): Boolean {
        if (added.isEmpty()) return false
        val deck = file.deck
        val replace = reuseBlank && page.elements.isEmpty() && page.layers == 1 && page.name.isEmpty()
        if (deck.pages.size + added.size - (if (replace) 1 else 0) > MAX_PAGES) {
            onLimitReached?.invoke()
            return false
        }
        val pages = deck.pages.toMutableList()
        val index = if (replace) deck.index else deck.index + 1
        if (replace) pages.removeAt(index)
        pages.addAll(index, added)
        return change(file.replacing(Deck(pages, index)))
    }

    fun deletePage() {
        val deck = file.deck
        if (deck.pages.size == 1) {
            if (page.elements.isEmpty() && page.layers == 1) return
            change(file.changing(BoardPage(paper = page.paper, spacing = page.spacing)))
            return
        }
        val pages = deck.pages.toMutableList()
        pages.removeAt(deck.index)
        change(file.replacing(Deck(pages, min(deck.index, pages.lastIndex))))
    }

    fun movePage(to: Int) {
        val deck = file.deck
        if (to !in deck.pages.indices || to == deck.index) return
        val pages = deck.pages.toMutableList()
        pages.add(to, pages.removeAt(deck.index))
        change(file.replacing(Deck(pages, to)))
    }

    fun addLayer() {
        if (page.layers >= MAX_LAYERS) {
            onLimitReached?.invoke()
            return
        }
        change(file.changing(page.copy(layers = page.layers + 1, layer = page.layers)))
    }

    fun selectLayer(index: Int) {
        if (index !in 0 until page.layers || index == page.layer) return
        file = file.changing(page.copy(layer = index))
        notify(emptySet())
    }

    fun deleteLayer() {
        if (page.layers == 1) return
        val elements = page.elements.mapNotNull {
            when {
                it !is Stroke || it.layer < page.layer -> it
                it.layer == page.layer -> null
                else -> it.copy(layer = it.layer - 1)
            }
        }
        change(file.changing(page.copy(elements = elements, layers = page.layers - 1,
            layer = min(page.layer, page.layers - 2))))
    }

    fun clear(activeLayerOnly: Boolean) {
        val kept = page.elements.filter {
            (it is BoardObject && it.locked) || (activeLayerOnly && !page.active(it))
        }
        if (kept.size != page.elements.size) change(file.changing(page.copy(elements = kept)))
    }

    fun append(stroke: Stroke) = append(listOf(stroke))

    fun append(strokes: List<Stroke>): Boolean {
        if (strokes.isEmpty()) return false
        val order = page.nextOrder.coerceAtMost(Long.MAX_VALUE - strokes.lastIndex)
        val additions = strokes.mapIndexed { i, stroke -> stroke.copy(layer = page.layer, order = order + i) }
        return change(file.changing(page.copy(elements = page.elements + additions)))
    }

    /** Commit the complete replacement once. Undo exposes the last freehand stroke before
     * removing it, and restores any other pen lines used for axes or a cube in their old order. */
    fun commitRecognition(ink: Stroke, sources: List<Stroke>, shapes: List<Stroke>): Boolean {
        val elements = page.elements
        if (shapes.isEmpty() || sources.size > 12 || sources.size > elements.size ||
            shapes.any { !it.shape || it.samples.size < 2 || it.samples.any { p -> !p.pos.valid() } }) return false
        if (sources.indices.any { index ->
                val source = sources[index]
                elements[elements.size - sources.size + index] !== source || source.shape ||
                    source.style.highlighter || source.layer != page.layer || source.style.displayColor != ink.style.displayColor
            }) return false
        val original = ink.copy(layer = page.layer, order = page.nextOrder)
        val before = file.changing(page.copy(elements = elements + original))
        val order = page.nextOrder.coerceAtMost(Long.MAX_VALUE - shapes.lastIndex)
        val added = shapes.mapIndexed { i, shape -> shape.copy(layer = page.layer, order = order + i) }
        val after = file.changing(page.copy(elements = elements.dropLast(sources.size) + added))
        if (!before.withinLimits() || !after.withinLimits()) return false
        // Keep the raw ink in history only. Observers and autosave see the final shape exclusively.
        undo.addLast(State(file, token))
        file = before
        token = ++revision
        return change(after)
    }

    /** Automatic refinement completes the append's undo entry. A user-requested edit adds its own entry. */
    fun replaceHandwriting(refined: Map<String, Stroke>, automatic: Boolean,
                           transition: ((List<Stroke>) -> Unit)? = null): Boolean {
        if (refined.isEmpty()) return false
        val previous = if (transition != null) ArrayList<Stroke>(refined.size) else null
        val changed = page.elements.map { element ->
            if (element is Stroke) refined[element.id]?.also { previous?.add(element) } ?: element else element
        }
        val next = file.changing(page.copy(elements = changed))
        if (!automatic) return change(next, selection, retainSelectionInHistory = true).also {
            if (it && previous != null) transition?.invoke(previous)
        }
        file = next
        token = ++revision
        notify()
        if (previous != null) transition?.invoke(previous)
        return true
    }

    fun insertObject(item: BoardObject) = change(file.changing(page.copy(
        layer = 0, elements = page.elements + item.copy(order = page.nextOrder))), setOf(item.id))

    fun planImage(image: BoardObject, replacing: BoardObject?): LabImageChange? {
        val next = if (replacing == null) page.copy(layer = 0, elements = page.elements + image.copy(order = page.nextOrder))
        else {
            if (page.elements.none { it === replacing }) return null
            page.copy(elements = page.elements.map { if (it === replacing) image else it })
        }
        return LabImageChange(file, file.changing(next), image.id)
    }

    fun applyImage(edit: LabImageChange): Boolean = file === edit.before && change(edit.after, setOf(edit.id))

    fun exportStrokes(activeLayerOnly: Boolean): List<Stroke> = page.ordered.filterIsInstance<Stroke>()
        .filter { (!activeLayerOnly || it.layer == page.layer) && (selection.isEmpty() || it.id in selection) }

    /** Geometry editors already supply world coordinates. Replace the selected group in one undo step. */
    fun putShapeGroup(strokes: List<Stroke>, replace: Boolean): Boolean {
        val source = strokes.firstOrNull()?.source ?: return false
        if (source.group.isBlank() || source.definition.length > 16_000 || strokes.any {
            it.source != source || it.samples.isEmpty() || it.samples.any { p -> !p.pos.valid() }
        }) return false
        val previous = page.elements.filter { it.group == source.group }
        if (previous.isNotEmpty() != replace) return false
        if (previous.any { it !is Stroke || it.source?.provider != source.provider ||
                !page.active(it) || it.id !in selection }) return false
        val order = previous.firstOrNull()?.order ?: page.nextOrder
        val added = strokes.map { it.copy(order = order, layer = page.layer) }
        val position = if (replace) page.elements.indexOfFirst { it.group == source.group } else page.elements.size
        val next = page.elements.filterNot { it.group == source.group }.toMutableList()
        next.addAll(position, added)
        return change(file.changing(page.copy(elements = next)), added.map { it.id }.toSet())
    }

    fun insertStrokes(strokes: List<Stroke>, visible: Box): Boolean {
        if (strokes.isEmpty() || strokes.any { it.samples.isEmpty() }) return false
        val bounds = strokes.map { it.bounds }.reduce(Box::union)
        val factor = min(1f, .72f * min(visible.width / max(1f, bounds.width), visible.height / max(1f, bounds.height)))
        val transform = Affine.translate(bounds.center * -1f)
            .then(Affine.scale(factor)).then(Affine.translate(visible.center))
        val groups = mutableMapOf<String, String>()
        val order = page.nextOrder
        val added = strokes.mapIndexed { i, stroke ->
            stroke.duplicated(groups).transformed(transform).copy(layer = page.layer, order = order + i)
        }
        return change(file.changing(page.copy(elements = page.elements + added)), added.map { it.id }.toSet())
    }

    fun selectAll() = select(page.elements.filter(::selectable))

    fun invertSelection() {
        val selectedGroups = page.elements.asSequence().filter { it.id in selection }.mapNotNull { it.group }.toSet()
        select(page.elements.filter { selectable(it) && it.id !in selection && it.group !in selectedGroups })
    }

    fun deselect() {
        if (selection.isNotEmpty()) notify(emptySet())
    }

    private fun selectionHit(point: Vec, tolerance: Float) = page.ordered.lastOrNull {
        selectable(it) && it.hit(point, if (it is Stroke) tolerance else 0f)
    }

    fun selectPoint(point: Vec, tolerance: Float, clearOnMiss: Boolean = true,
                    membership: SelectionMembership = SelectionMembership.REPLACE): Boolean {
        val hit = selectionHit(point, tolerance)
        if (hit != null) select(listOf(hit), membership)
        else if (clearOnMiss && membership == SelectionMembership.REPLACE) deselect()
        return hit != null
    }

    fun singleSelectionIsCovered(point: Vec, tolerance: Float): Boolean {
        val hit = selectionHit(point, tolerance) ?: return false
        if (hit.id in selection) return false
        if (selection.size == 1) return true
        val groups = page.elements.asSequence().filter { it.id in selection }.map(Element::selectionUnit)
        return groups.distinct().take(2).count() == 1
    }

    fun selectLasso(path: List<Vec>) {
        if (path.size < 3) return
        val box = path.map(Box::at).reduce(Box::union)
        selectRegion(full = false) { it.inLasso(path, box) }
    }

    fun selectRegion(full: Boolean, additive: Boolean = false, matches: (Element) -> Boolean) {
        val matched = mutableListOf<Element>()
        val incomplete = mutableSetOf<String>()
        for (item in page.elements) {
            if (!selectable(item) || item.group in incomplete) continue
            if (matches(item)) matched.add(item) else if (full) item.group?.let(incomplete::add)
        }
        select(if (incomplete.isEmpty()) matched else matched.filterNot { it.group in incomplete },
            if (additive) SelectionMembership.ADD else SelectionMembership.REPLACE)
    }

    private fun selectable(item: Element): Boolean = page.active(item) && when (item) {
        is Stroke -> item.style.displayColor ushr 24 != 0
        is BoardObject -> item.opacity > 0f
    }

    private fun select(items: List<Element>, membership: SelectionMembership = SelectionMembership.REPLACE) {
        val ids = items.mapTo(mutableSetOf()) { it.id }
        val groups = items.mapNotNull { it.group }.toSet()
        if (groups.isNotEmpty()) {
            for (item in page.elements) if (selectable(item) && item.group in groups) ids += item.id
        }
        val next = when (membership) {
            SelectionMembership.REPLACE -> ids
            SelectionMembership.ADD -> selection + ids
            SelectionMembership.TOGGLE -> if (items.firstOrNull()?.id in selection) selection - ids else selection + ids
        }
        if (next != selection) notify(next)
    }

    fun deleteSelection() {
        if (selection.isEmpty()) return
        change(file.changing(page.copy(elements = page.elements.filterNot { it.id in selection })))
    }

    fun duplicateSelection() {
        if (selection.isEmpty()) return
        val transform = Affine.translate(Vec(18f, 18f) * (1 / page.view.scale))
        val groups = mutableMapOf<String, String>()
        val order = page.nextOrder
        val copies = page.ordered.filter { it.id in selection }.mapIndexed { i, element ->
            element.duplicated(groups).transformed(transform).reordered(order + i)
        }
        change(file.changing(page.copy(elements = page.elements + copies)), copies.map { it.id }.toSet())
    }

    private fun updateSelected(frame: ObjectFrame? = null, retain: Boolean = false, edit: (Element) -> Element) {
        if (selection.isEmpty()) return
        var changed = false
        val items = page.elements.map {
            if (it.id !in selection) it else edit(it).also { updated -> if (updated !== it) changed = true }
        }
        if (changed) change(file.changing(page.copy(elements = items)), selection, retain, frame)
    }

    fun transformSelection(by: Affine) = transformSelection(by, scaleWidth = true)

    fun transformSelection(by: Affine, scaleWidth: Boolean) {
        if (by == Affine.IDENTITY || !by.valid()) return
        for (item in page.elements) {
            if (item.id !in selection) continue
            if (!item.bounds.corners().all { by(it).valid() }) return
            if (item is BoardObject && !item.transform.then(by).valid()) return
            if (scaleWidth && item is Stroke && item.style.width * by.scale !in .01f..10_000f) return
        }
        val frame = selectionFrame?.let { frame ->
            val next = frame.copy(transform = frame.transform.then(by))
            when {
                !next.transform.valid() -> null
                scaleWidth || abs(by.scale - 1f) <= 1e-4f -> next
                else -> constantWidthFrame(next, by)
            }
        }
        updateSelected(frame, retain = true) { if (it is Stroke) it.transformed(by, scaleWidth) else it.transformed(by) }
    }

    private fun constantWidthFrame(frame: ObjectFrame, by: Affine): ObjectFrame {
        val inverse = frame.transform.inverse()
        val toFrame = by.then(inverse)
        val radiusX = hypot(inverse.a, inverse.c)
        val radiusY = hypot(inverse.b, inverse.d)
        var left = Float.POSITIVE_INFINITY
        var top = Float.POSITIVE_INFINITY
        var right = Float.NEGATIVE_INFINITY
        var bottom = Float.NEGATIVE_INFINITY
        fun include(x: Float, y: Float, paddingX: Float = 0f, paddingY: Float = 0f) {
            left = min(left, x - paddingX)
            top = min(top, y - paddingY)
            right = max(right, x + paddingX)
            bottom = max(bottom, y + paddingY)
        }
        for (item in page.elements) {
            if (item.id !in selection) continue
            when (item) {
                is BoardObject -> {
                    val position = item.transform.then(toFrame)
                    for (corner in item.rect.corners()) position(corner).let { include(it.x, it.y) }
                }
                is Stroke -> for (sample in item.samples) {
                    val point = toFrame(sample.pos)
                    val radius = max(.025f, sample.width * .5f)
                    include(point.x, point.y, radius * radiusX, radius * radiusY)
                }
            }
        }
        return if (left.isFinite()) frame.copy(bounds = Box(left, top, right, bottom)) else frame
    }

    fun recolorSelection(color: Int) = updateSelected {
        when (it) {
            is Stroke -> if (it.style.color != color) it.copy(style = it.style.copy(color = color)) else it
            is BoardObject -> if ((it.kind == ObjectKind.TEXT || it.kind == ObjectKind.FORMULA) &&
                it.color != color) it.copy(color = color) else it
        }
    }

    fun setWidth(factor: Float) {
        if (factor <= 0f || factor == 1f || !factor.isFinite()) return
        changeSelectedWidth { it.style.width * factor }
    }

    fun restoreSelectionWidth(pen: Float, wash: Float) {
        if (!pen.isFinite() || !wash.isFinite()) return
        changeSelectedWidth { if (it.style.effectiveTaper == InkTaper.INK_WASH) wash else pen }
    }

    private fun changeSelectedWidth(widthFor: (Stroke) -> Float) {
        updateSelected(retain = true) { item ->
            if (item !is Stroke || !item.source?.contours.isNullOrEmpty()) return@updateSelected item
            val width = widthFor(item).coerceIn(.1f, 120f)
            if (width == item.style.width) return@updateSelected item
            val scale = width / item.style.width
            item.copy(style = item.style.copy(width = width), samples = item.samples.map { it.copy(width = it.width * scale) })
        }
    }

    fun replaceText(value: String) {
        if (value.isBlank() || selectedText == null || selectedText == value) return
        updateSelected { (it as BoardObject).copy(text = value.take(20_000)) }
    }

    fun replaceFormula(original: BoardObject, source: String, size: Float, frame: Box): Boolean {
        if (selectedFormula !== original || source.isBlank() || size !in 8f..400f) return false
        if (original.text == source && original.textSize == size) return true
        val edited = original.copy(text = source, textSize = size, rect = frame)
        if (frame.width <= 0f || frame.height <= 0f || !edited.bounds.corners().all(Vec::valid)) return false
        return change(file.changing(page.copy(elements = page.elements.map {
            if (it === original) edited else it
        })), selection)
    }

    private fun editableLayerStack() = page.ordered.filter {
        selectable(it) && (it !is BoardObject || !it.isPageBackground)
    }

    fun selectionLayerOrders(): Set<SelectionLayerOrder> {
        if (selection.isEmpty()) return emptySet()
        val groups = editableLayerStack().groupBy(Element::selectionUnit).values.toList()
        val firstPicked = groups.indexOfFirst { group -> group.any { it.id in selection } }
        val firstOther = groups.indexOfFirst { group -> group.none { it.id in selection } }
        if (firstPicked < 0 || firstOther < 0) return emptySet()
        val lastPicked = groups.indexOfLast { group -> group.any { it.id in selection } }
        val lastOther = groups.indexOfLast { group -> group.none { it.id in selection } }
        return buildSet {
            if (firstPicked < lastOther) addAll(listOf(SelectionLayerOrder.TO_FRONT, SelectionLayerOrder.FORWARD))
            if (firstOther < lastPicked) addAll(listOf(SelectionLayerOrder.TO_BACK, SelectionLayerOrder.BACKWARD))
        }
    }

    fun arrangeSelection(front: Boolean) = arrangeSelection(if (front) SelectionLayerOrder.TO_FRONT else SelectionLayerOrder.TO_BACK)

    fun arrangeSelection(order: SelectionLayerOrder) {
        if (order !in selectionLayerOrders()) return
        val stack = editableLayerStack()
        val groups = stack.groupBy(Element::selectionUnit).values.toMutableList()
        fun selected(group: List<Element>) = group.any { it.id in selection }
        val arranged = when (order) {
            SelectionLayerOrder.TO_FRONT -> groups.filterNot(::selected) + groups.filter(::selected)
            SelectionLayerOrder.TO_BACK -> groups.filter(::selected) + groups.filterNot(::selected)
            SelectionLayerOrder.FORWARD -> groups.apply {
                for (i in lastIndex - 1 downTo 0) {
                    if (selected(this[i]) && !selected(this[i + 1])) Collections.swap(this, i, i + 1)
                }
            }
            SelectionLayerOrder.BACKWARD -> groups.apply {
                for (i in 1..lastIndex) {
                    if (selected(this[i]) && !selected(this[i - 1])) Collections.swap(this, i, i - 1)
                }
            }
        }
        // Reuse editable ranks and positions so locked items keep their own rank and valid ranks can tie.
        val movable = stack.mapTo(HashSet()) { it.id }
        val replacement = arranged.flatten().zip(stack) { item, slot ->
            if (item.order == slot.order) item else item.reordered(slot.order ?: 0L)
        }.iterator()
        val elements = page.elements.map { if (it.id in movable) replacement.next() else it }
        change(file.changing(page.copy(elements = elements)), selection, retainSelectionInHistory = true, frame = frameHint)
    }

    /** Returns a preview page. A whole drag commits once, and ACTION_CANCEL simply discards it. */
    fun erase(original: BoardPage, sweep: EraserSweep, whole: Boolean): BoardPage {
        val removed = HashSet<String>()
        val groups = HashSet<String>()
        for (item in original.elements) {
            if (item !is Stroke || !original.active(item) || (!whole && item.source == null)) continue
            if (sweep.hits(item)) {
                removed += item.id
                item.group?.let { groups += it }
            }
        }
        if (whole && removed.isEmpty()) return original
        val elements = ArrayList<Element>(original.elements.size)
        var changed = false
        for (item in original.elements) {
            when {
                item !is Stroke || !original.active(item) -> elements += item
                item.id in removed || item.group in groups -> changed = true
                !whole && item.source == null -> {
                    val keep = sweep.cut(item)
                    if (keep.singleOrNull() !== item) changed = true
                    elements.addAll(keep)
                }
                else -> elements += item
            }
        }
        return if (changed) original.copy(elements = elements) else original
    }

    fun commitErase(preview: BoardPage) {
        if (preview !== page) change(file.changing(preview))
    }

    /** Erase the same editable, visible objects that a partial region can hit. */
    fun eraseRegion(matches: (Element) -> Boolean) {
        val hits = page.elements.filter { selectable(it) && matches(it) }
        if (hits.isEmpty()) return
        val ids = hits.mapTo(HashSet()) { it.id }
        val groups = hits.mapNotNullTo(HashSet()) { it.group }
        val remaining = page.elements.filterNot {
            it.id in ids || it.group in groups && selectable(it)
        }
        change(file.changing(page.copy(elements = remaining)))
    }
}
