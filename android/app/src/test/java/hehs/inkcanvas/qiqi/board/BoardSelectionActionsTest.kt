package hehs.inkcanvas.qiqi.board

import org.junit.Assert.*
import org.junit.Test

class BoardSelectionActionsTest {
    @Test fun selectionMirrorsRotateAndUndoAroundTheVisibleCenter() {
        val editor = BoardEngine()
        val group = ShapeSource("joint-shape", "inkcanvas.shape", "")
        val first = stroke("shape-a", 30f, 50f).copy(source = group, shape = true)
        val second = stroke("shape-b", 120f, 110f).copy(source = group, shape = true)
        val fixed = stroke("fixed", 40f, 80f)
        val image = BoardObject(ObjectKind.IMAGE, Box(65f, 46f, 93f, 110f), order = 10L, id = "image")
        val initial = listOf(first, second, fixed, image)
        editor.load(BoardFile(Deck(listOf(BoardPage(initial)))))
        editor.selectRegion(full = false) { it.id in setOf(first.id, image.id) }
        assertEquals(setOf(first.id, second.id, image.id), editor.selection)
        val frame = editor.selectionFrame
        val center = requireNotNull(editor.selectionBounds).center
        val quarterTurn = Math.toRadians(45.0).toFloat()
        val transforms = listOf(Affine(a = -1f), Affine(d = -1f), Affine.rotate(-quarterTurn),
            Affine.rotate(quarterTurn)).map { Affine.about(center, it) }
        for (step in transforms) editor.transformSelection(step, scaleWidth = false)
        val actual = editor.page.elements.filterIsInstance<Stroke>()
        assertEquals(fixed, actual[2])
        for ((before, after) in listOf(first, second).zip(actual)) {
            assertEquals(group.group, after.group)
            for ((source, changed) in before.samples.zip(after.samples)) {
                val expected = transforms.fold(source.pos) { point, transform -> transform(point) }
                assertEquals(expected.x, changed.pos.x, .001f)
                assertEquals(expected.y, changed.pos.y, .001f)
                assertEquals(source.width, changed.width, 0f)
                assertEquals(source.pressure, changed.pressure, 0f)
                assertEquals(source.time, changed.time)
            }
        }
        repeat(transforms.size) { editor.undo() }
        assertEquals(initial, editor.page.elements)
        assertEquals(frame, editor.selectionFrame)
        repeat(transforms.size) { editor.redo() }
        assertEquals(actual, editor.page.elements.filterIsInstance<Stroke>())
    }

    @Test fun discreteScalingKeepsPenWidthAndFitsTheActualInkOutline() {
        val editor = BoardEngine()
        val ink = stroke("selected", 20f, 35f)
        editor.load(BoardFile(Deck(listOf(BoardPage(listOf(ink))))))
        editor.selectAll()
        val original = requireNotNull(editor.selectionBounds)
        editor.transformSelection(Affine.about(original.center, Affine.scale(.25f)), scaleWidth = false)
        val changed = editor.page.elements.single() as Stroke
        assertEquals(ink.style, changed.style)
        assertEquals(ink.samples.map(Sample::width), changed.samples.map(Sample::width))
        val frame = requireNotNull(editor.selectionFrame)
        val bounds = frame.bounds.transformed(frame.transform)
        assertEquals(changed.bounds.left, bounds.left, .001f)
        assertEquals(changed.bounds.right, bounds.right, .001f)
        assertEquals(changed.bounds.top, bounds.top, .001f)
        assertEquals(changed.bounds.bottom, bounds.bottom, .001f)
        editor.undo()
        assertEquals(ink, editor.page.elements.single())
        editor.transformSelection(Affine.about(original.center, Affine.scale(.25f)))
        assertEquals(ink.style.width * .25f, (editor.page.elements.single() as Stroke).style.width, .001f)
    }

    @Test fun placingBehindOnlyReordersTheActiveLayerAndKeepsLockedPaperAndSelection() {
        val editor = BoardEngine()
        val paper = BoardObject(ObjectKind.IMAGE, Box(0f, 0f, 300f, 240f), locked = true,
            order = 0L, id = "paper", isPageBackground = true)
        val selected = stroke("selected", 30f, 55f).copy(order = 2L)
        val beneath = stroke("beneath", 35f, 63f).copy(order = 1L)
        val higher = stroke("higher", 36f, 52f).copy(layer = 1, order = 9L)
        val initial = listOf(paper, beneath, selected, higher)
        editor.load(BoardFile(Deck(listOf(BoardPage(initial, layers = 2)))))
        editor.selectRegion(full = true) { it.id == selected.id }
        editor.arrangeSelection(front = false)
        assertEquals(listOf(paper.id, selected.id, beneath.id, higher.id), editor.page.ordered.map(Element::id))
        assertSame(paper, editor.page.ordered.first())
        assertSame(higher, editor.page.ordered.last())
        editor.undo()
        assertEquals(initial, editor.page.ordered)
        assertEquals(setOf(selected.id), editor.selection)
    }

    @Test fun invertSelectionUsesWholeGroupsAndTheActiveEditableLayer() {
        val editor = BoardEngine()
        val group = ShapeSource("joint-shape", "inkcanvas.shape", "")
        val first = stroke("shape-a", 30f, 50f).copy(source = group, shape = true)
        val second = stroke("shape-b", 120f, 110f).copy(source = group, shape = true)
        val regular = stroke("regular", 40f, 80f)
        val image = BoardObject(ObjectKind.IMAGE, Box(65f, 46f, 93f, 110f), id = "image")
        val locked = image.copy(locked = true, id = "locked")
        val otherLayer = stroke("other-layer", 90f, 70f).copy(layer = 1)
        val initial = listOf(first, second, regular, image, locked, otherLayer)
        editor.load(BoardFile(Deck(listOf(BoardPage(initial, layers = 2)))))
        editor.selectRegion(full = false) { it.id == first.id }
        assertEquals(setOf(first.id, second.id), editor.selection)
        editor.invertSelection()
        assertEquals(setOf(regular.id, image.id), editor.selection)
        editor.invertSelection()
        assertEquals(setOf(first.id, second.id), editor.selection)
        assertEquals(initial, editor.page.elements)
        assertFalse(editor.canUndo)
    }

    private fun stroke(id: String, x: Float, y: Float) = Stroke(
        listOf(Sample(Vec(x, y), pressure = .28f, width = 5f, time = 0, hasPressure = true),
            Sample(Vec(x + 25f, y + 8f), pressure = .66f, width = 8f, time = 24, hasPressure = true)),
        InkStyle(width = 6f), id = id)
}
