package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.board.InkStyle
import hehs.inkcanvas.qiqi.board.EraserSweep
import hehs.inkcanvas.qiqi.board.ShapeSource
import hehs.inkcanvas.qiqi.board.hit
import hehs.inkcanvas.qiqi.board.Sample
import hehs.inkcanvas.qiqi.board.Stroke
import hehs.inkcanvas.qiqi.board.StrokeJson
import hehs.inkcanvas.qiqi.board.Vec
import org.json.JSONArray
import org.junit.Assert.*
import org.junit.Test

class PageInkJournalTest {
    private fun stroke(x: Float, layer: Int = 0) = Stroke(listOf(Sample(
        Vec(x, 20f), .64f, 4f, 45L, 3f, -5f, true
    )), InkStyle(width = 4f), layer = layer)

    @Test fun undoAndRedoArePageLocalAndSavedStateSurvivesIndependentEdits() {
        val journal = PageInkJournal()
        val initial = listOf(stroke(50f, layer = 3))
        journal.reset(mapOf(2 to initial))
        assertFalse(journal.dirty)
        assertTrue(journal.change(2, emptyList()))
        assertTrue(journal.change(7, listOf(stroke(200f))))
        assertEquals(setOf(7), journal.snapshot().pages)
        assertTrue(journal.undo(2))
        assertEquals(initial, journal.strokes(2))
        assertTrue(journal.dirty)
        assertTrue(journal.undo(7))
        assertFalse(journal.dirty)
        val saved = journal.snapshot()
        assertTrue(journal.redo(7))
        assertFalse(saved.sameAs(journal.snapshot()))
        assertTrue(journal.undo(7))
        assertTrue(saved.sameAs(journal.snapshot()))
        assertTrue(journal.change(7, listOf(stroke(300f))))
        assertFalse(journal.canRedo(7))
        assertTrue(journal.canRedo(2))
        journal.markSaved()
        assertFalse(journal.dirty)
        assertTrue(journal.redo(2))
        assertTrue(journal.dirty)
        assertTrue(journal.undo(2))
        assertFalse(journal.dirty)
    }

    @Test fun editableShapesStayGroupedAndBlankSpaceBetweenContoursDoesNotEraseThem() {
        val source = ShapeSource("group", "shape", "test", listOf(4, 4))
        val loops = listOf(0f, 100f).flatMap { left ->
            listOf(Vec(left, 0f), Vec(left + 20, 0f), Vec(left + 20, 20f), Vec(left, 20f)).map {
                Sample(it, width = 2f)
            }
        }
        val glyph = stroke(0f).copy(samples = loops, source = source, shape = true)
        val strip = stroke(180f).copy(source = source.copy(contours = emptyList()), shape = true)
        val other = stroke(260f)
        val page = listOf(strip, other, glyph)
        val between = Vec(50f, 10f)
        assertFalse(glyph.hit(between, 1f))
        val empty = EraserSweep(between, between, 1f)
        assertSame(page, empty.erasePage(page, whole = false))
        val edge = Vec(-1f, 10f)
        assertTrue(glyph.hit(edge, 1f))
        for (whole in listOf(true, false)) {
            assertEquals(listOf(other), EraserSweep(edge, edge, 1f).erasePage(page, whole))
            val tip = strip.samples.single().pos
            assertEquals(listOf(other), EraserSweep(tip, tip, 1f).erasePage(page, whole))
        }
    }

    @Test fun backgroundExportUsesOneImmutableScaleForPositionWidthAndPressure() {
        val journal = PageInkJournal()
        val original = stroke(230f, layer = 2)
        journal.change(1, listOf(original))
        val snapshot = journal.snapshot()
        journal.reset(emptyMap())
        assertTrue(journal.snapshot().pages.isEmpty())
        val row = JSONArray(snapshot.json(1, 2500f)).getJSONObject(0)
        val point = StrokeJson.read(row).samples.single()
        assertEquals(575f, point.pos.x, .01f)
        assertEquals(50f, point.pos.y, .01f)
        assertEquals(10f, point.width, .01f)
        assertEquals(.64f, point.pressure, .001f)
        assertEquals(-5f, point.tiltY, .01f)
        assertTrue(point.hasPressure)
        assertEquals(2, StrokeJson.read(row).layer)
        assertEquals("[]", snapshot.json(0, 1200f))
        assertThrows(IllegalArgumentException::class.java) { snapshot.strokes(1, Float.NaN) }
    }
}
