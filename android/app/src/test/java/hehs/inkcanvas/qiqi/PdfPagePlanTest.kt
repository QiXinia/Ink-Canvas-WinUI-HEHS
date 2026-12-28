package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.board.InkStyle
import hehs.inkcanvas.qiqi.board.Sample
import hehs.inkcanvas.qiqi.board.Stroke
import hehs.inkcanvas.qiqi.board.Vec
import org.json.JSONArray
import org.junit.Assert.*
import org.junit.Test

class PdfPagePlanTest {
    private val pen = Stroke(listOf(Sample(Vec(120f, 80f), .8f, 9f, 12L, 4f, -7f, true)), InkStyle(), layer = 2)
    private val ink = PageInkSnapshot(mapOf(2 to listOf(pen)))

    @Test fun rangesFollowVisiblePositionsAndKeepInputOrder() {
        val plan = PdfPagePlan(6, 3)
        plan.selectRange("٢-٣،۵")
        assertEquals(listOf(1, 2, 4), plan.selected)
        plan.move(-1)
        assertEquals(listOf(1, 2, 0, 4, 3, 5), plan.pages.map { it.source })
        assertFalse(plan.canMove(-1))
        plan.move(1)
        assertFalse(plan.changed)
        plan.move(-1)
        plan.selectRange("5–3, 1, 5")
        assertEquals(listOf(3, 4, 0, 1), plan.selected)
        plan.rotate(-1)
        assertEquals(listOf(3, 4, 0, 1).map { PdfSlot(it, 3) }, plan.selectedPages())
        plan.remove()
        assertEquals(listOf(PdfSlot(2), PdfSlot(5)), plan.pages)
        assertEquals(listOf(5), plan.selected)
        plan.undo()
        assertEquals(listOf(3, 4, 0, 1), plan.selected)
        plan.redo()
        plan.reset()
        assertFalse(plan.changed)
        plan.undo()
        plan.selectAllOrNone()
        assertFalse(plan.canRemove)
        plan.remove()
        assertTrue(plan.canRedo)
        plan.toggle(5)
        plan.remove()
        assertFalse(plan.canRedo)
        assertEquals(listOf(PdfSlot(5)), plan.pages)
        assertFalse(plan.canRemove)
        plan.selectAllOrNone()
        assertTrue(plan.selected.isEmpty())
        plan.toggle(42)
        assertTrue(plan.selected.isEmpty())
    }

    @Test fun validationAndUndoDepthBoundAllDocumentEdits() {
        for (size in listOf(0, -1, MAX_ORGANIZER_PAGES + 1))
            assertThrows(IllegalArgumentException::class.java) { PdfPagePlan(size, 0) }
        val plan = PdfPagePlan(MAX_ORGANIZER_PAGES, MAX_ORGANIZER_PAGES - 1)
        assertFalse(plan.canMove(1))
        for (input in listOf("", "0", "-1", "1-${MAX_ORGANIZER_PAGES + 1}", "1..2", "4-3,,1"))
            assertThrows(IllegalArgumentException::class.java) { plan.selectRange(input) }
        assertEquals(listOf(MAX_ORGANIZER_PAGES - 1), plan.selected)
        repeat(77) { plan.rotate(1) }
        repeat(32) { plan.undo() }
        assertFalse(plan.canUndo)
        assertEquals(1, plan.selectedPages().single().turns)
        for (slots in listOf(emptyList(), listOf(PdfSlot(0), PdfSlot(0, 1))))
            assertThrows(IllegalArgumentException::class.java) { PdfArrangement(slots) }
    }

    @Test fun everyQuarterTurnMapsPointsTiltPressureAndLayerToTheFinalPage() {
        val positions = listOf(Vec(120f, 80f), Vec(520f, 120f), Vec(880f, 520f), Vec(80f, 880f))
        val tilts = listOf(Vec(4f, -7f), Vec(7f, 4f), Vec(-4f, 7f), Vec(-7f, -4f))
        for (rotation in positions.indices) {
            val width = if (rotation % 2 == 0) 1000f else 600f
            val turn = PdfSlot(2, rotation)
            val result = turn.strokes(ink, width, 1600f - width).single()
            val sample = result.samples.single()
            assertEquals(positions[rotation], sample.pos)
            assertEquals(tilts[rotation], Vec(sample.tiltX, sample.tiltY))
            assertEquals(9f, sample.width, 0f)
            assertEquals(.8f, sample.pressure, 0f)
            assertEquals(pen.id, result.id)
            assertEquals(2, result.layer)
            val order = PdfArrangement(listOf(PdfSlot(7), turn, PdfSlot(1, 3)))
            assertArrayEquals(intArrayOf(7, 0, 0, 2, rotation, 1, 1, 3, 0), order.arguments(ink))
            val data = JSONArray("""[{"page":1,"width":$width,"height":${1600f - width}}]""")
            val normalized = order.organizedInk(ink, data)
            assertEquals(setOf(1), normalized.pages)
            val point = normalized.strokes(1, width).single().samples.single().pos
            assertEquals(sample.pos.x, point.x, .001f)
            assertEquals(sample.pos.y, point.y, .001f)
            data.getJSONObject(0).put("page", 2)
            assertThrows(IllegalArgumentException::class.java) { order.organizedInk(ink, data) }
        }
        val noInk = PdfArrangement(listOf(PdfSlot(3), PdfSlot(0, 1))).organizedInk(ink, JSONArray())
        assertTrue(noInk.pages.isEmpty())
        assertEquals(Vec(120f, 80f), pen.samples.first().pos)
    }

    @Test fun omissionsIncludeErasuresUndoAndNewStrokes() {
        val journal = PageInkJournal()
        journal.reset(mapOf(0 to listOf(pen)))
        journal.change(0, emptyList())
        journal.change(3, listOf(pen))
        assertEquals(setOf(0, 3), journal.changedPages())
        assertEquals(setOf(3), journal.snapshot().pages)
        journal.undo(0)
        assertEquals(setOf(3), journal.changedPages())
        journal.markSaved()
        journal.redo(0)
        assertEquals(setOf(0), journal.changedPages())
    }
}
