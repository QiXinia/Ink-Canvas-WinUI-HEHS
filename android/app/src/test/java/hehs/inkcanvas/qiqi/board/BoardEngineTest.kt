package hehs.inkcanvas.qiqi.board

import kotlin.math.PI
import org.junit.Assert.*
import org.junit.Test

class BoardEngineTest {
    private fun line(y: Float = 0f, source: ShapeSource? = null, order: Long? = null) = Stroke(
        listOf(Sample(Vec(0f, y), .2f, 2f, 0, 0f, -8f, true),
            Sample(Vec(100f, y), .8f, 2f, 100, 10f, -4f, true)),
        InkStyle(width = 2f), source = source, order = order)

    @Test fun oneUndoPerCommandTracksCleanStateAcrossBranches() {
        val e = BoardEngine()
        val original = line()
        e.append(original)
        e.markSaved()
        val saved = e.file
        assertFalse(e.dirty)
        e.addLayer()
        e.append(line(10f))
        assertTrue(e.dirty)
        e.undo()
        assertEquals(2, e.page.layers)
        e.undo()
        assertSame(saved, e.file)
        assertFalse(e.dirty)
        e.redo()
        e.append(line(20f))
        assertFalse(e.canRedo)
        val rev = e.revision
        e.load(saved)
        assertFalse(e.canUndo)
        assertFalse(e.dirty)
        assertTrue(e.revision > rev)
    }

    @Test fun partialEraserCutsSparseSegmentsAndPreservesPressure() {
        val e = BoardEngine()
        e.append(line())
        val original = e.page
        val erased = e.erase(original, EraserSweep(Vec(50f, -30f), Vec(50f, 30f), 9f), whole = false)
        assertSame(original, e.page)
        e.commitErase(erased)
        val strokes = e.exportStrokes(false)
        assertEquals(2, strokes.size)
        val leftEnd = strokes[0].samples.last()
        val rightStart = strokes[1].samples.first()
        assertEquals(40f, leftEnd.pos.x, .001f)
        assertEquals(60f, rightStart.pos.x, .001f)
        assertEquals(.44f, leftEnd.pressure, .001f)
        assertEquals(6f, rightStart.tiltX, .001f)
        assertTrue(rightStart.hasPressure)
        e.undo()
        assertSame(original, e.page)
        e.redo()
        assertSame(erased, e.page)
    }

    @Test fun layerIsolationAndEmptyLayersSurviveRoundtrip() {
        val e = BoardEngine()
        e.append(line())
        e.addLayer()
        e.append(line())
        e.addLayer()
        e.selectLayer(1)
        e.selectAll()
        assertEquals(1, e.selection.size)
        val swept = EraserSweep(Vec(50f, -50f), Vec(50f, 50f), .5f)
        e.commitErase(e.erase(e.page, swept, whole = true))
        assertEquals(1, e.page.elements.size)
        assertEquals(0, (e.page.elements[0] as Stroke).layer)
        e.undo()
        e.selectLayer(0)
        e.deleteLayer()
        assertEquals(2, e.page.layers)
        assertEquals(0, (e.page.elements.single() as Stroke).layer)
        assertEquals(2, e.file.encode().board().page.layers)
    }

    @Test fun lassoSelectsCrossingStrokeAndItsOtherContours() {
        val e = BoardEngine()
        val source = ShapeSource("group-A", "geometry", "{}")
        e.append(line(0f, source))
        e.append(line(60f, source))
        e.append(line(120f))
        e.selectLasso(Box(15f, -5f, 25f, 5f).corners())
        assertEquals(2, e.selection.size)
        e.duplicateSelection()
        assertEquals(2, e.selection.size)
        val group = e.exportStrokes(false).map { it.group }.distinct().single()
        assertNotEquals(source.group, group)
        e.deleteSelection()
        assertEquals(3, e.page.elements.size)
        e.commitErase(e.erase(e.page, EraserSweep(Vec(20f, 0f), Vec(20f, 0f), 2f), false))
        assertEquals(1, e.page.elements.size)
    }

    @Test fun transformsComposeInWindowsWireOrderAndRestoreExactly() {
        val e = BoardEngine()
        val stroke = line().copy(style = InkStyle(width = 2f, taper = InkTaper.INK_WASH,
            wash = InkWash(angle = 44f), elliptical = true))
        e.append(stroke)
        val initial = e.page
        val by = Affine.rotate((PI / 2).toFloat()).then(Affine.scale(2f)).then(Affine.translate(Vec(3f, 5f)))
        e.selectAll()
        e.transformSelection(by)
        val transformed = e.exportStrokes(true).single()
        val last = transformed.samples.last()
        assertEquals(3f, last.pos.x, .0001f)
        assertEquals(205f, last.pos.y, .0001f)
        assertEquals(4f, last.width, .0001f)
        assertEquals(4f, last.tiltX, .0001f)
        assertEquals(10f, last.tiltY, .0001f)
        assertEquals(-46f, transformed.style.wash!!.angle, .0001f)
        assertEquals(PI / 2, transformed.style.nibRotation.toDouble(), .0001)
        assertEquals(by, transformed.frame!!.transform)
        assertEquals(100f, by.inverse()(last.pos).x, .001f)
        e.setWidth(1.5f)
        assertEquals(6f, e.exportStrokes(true).single().samples.last().width, .001f)
        e.undo()
        e.undo()
        assertSame(initial, e.page)
    }

    @Test fun textSelectionDoesNotExportUnrelatedInkAndLockedBackgroundIsSafe() {
        val e = BoardEngine()
        val background = BoardObject(ObjectKind.IMAGE, Box(0f, 0f, 300f, 200f),
            data = byteArrayOf(1), locked = true)
        e.insertPages(listOf(BoardPage(listOf(background))), reuseBlank = true)
        e.append(line())
        e.insertObject(BoardObject(ObjectKind.TEXT, Box(0f, 0f, 90f, 60f), text = "test"))
        assertTrue(e.exportStrokes(true).isEmpty())
        assertEquals("test", e.selectedText)
        e.replaceText("OK")
        assertEquals("OK", e.selectedText)
        e.clear(false)
        assertEquals(listOf(background), e.page.elements)
        assertFalse(e.selectPoint(Vec(5f, 5f), 2f))
        e.undo()
        e.selectAll()
        assertEquals(2, e.selection.size)
    }

    @Test fun documentNavigationSideBoardAndDuplicateAreIndependent() {
        val e = BoardEngine()
        e.append(line())
        e.addPage(duplicate = true)
        assertNotEquals(e.file.main.pages[0].elements[0].id, e.file.main.pages[1].elements[0].id)
        e.rename("复习")
        e.movePage(0)
        assertEquals("复习", e.file.main.pages.first().name)
        e.toggleSideBoard()
        e.append(line(10f))
        val reloaded = e.file.encode().board()
        e.load(reloaded)
        assertTrue(e.file.inSide)
        assertEquals(1, e.file.deck.pages.size)
        e.toggleSideBoard()
        assertEquals(2, e.file.deck.pages.size)
        e.deletePage()
        e.undo()
        assertEquals("复习", e.page.name)
    }

    @Test fun pluginInsertionCentersOneUndoAndRespectsActiveLayer() {
        val e = BoardEngine()
        val source = ShapeSource("group", "provider", "definition")
        e.addLayer()
        e.insertStrokes(listOf(line(0f, source), line(40f, source)), Box(100f, 200f, 700f, 600f))
        assertEquals(Vec(400f, 400f), e.selectionBounds!!.center)
        val added = e.exportStrokes(activeLayerOnly = true)
        assertEquals(2, added.size)
        assertTrue(added.all { it.layer == 1 })
        assertEquals(1, added.map { it.group }.distinct().size)
        e.undo()
        assertTrue(e.page.elements.isEmpty())
    }

    @Test fun pageLimitRejectionIsAtomic() {
        val e = BoardEngine()
        val original = e.file
        assertFalse(e.insertPages(List(MAX_PAGES) { BoardPage() }))
        assertSame(original, e.file)
        assertFalse(e.canUndo)
        assertTrue(e.insertPages(List(MAX_PAGES) { BoardPage() }, reuseBlank = true))
        assertEquals(MAX_PAGES, e.file.deck.pages.size)
    }
}
