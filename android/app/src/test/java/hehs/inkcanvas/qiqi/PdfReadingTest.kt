package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.board.InkStyle
import hehs.inkcanvas.qiqi.board.MAX_ELEMENTS
import hehs.inkcanvas.qiqi.board.Sample
import hehs.inkcanvas.qiqi.board.Stroke
import hehs.inkcanvas.qiqi.board.Vec
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test
import java.io.File

class PdfReadingTest {
    private fun JSONArray.floats() = FloatArray(length()) { getDouble(it).toFloat() }
    private fun JSONArray.indices() = 0 until length()
    private fun point(x: Float, y: Float, i: Int = 0) = Sample(Vec(x, y), .2f + i * .3f, 2f + 2 * i, i * 100L,
        -25f + i * 2f, 15f + i * 2f, true)
    private fun line(x: Float) = Stroke(listOf(point(x, 40f), point(x, 80f, 1)), InkStyle())

    @Test fun sharedHarmonyOriginsGuttersAndCrossPageSamples() {
        val path = "shared/mobile/pdf-reading.json"
        val examples = JSONObject(listOf(File(path), File("../../$path")).first { it.isFile }.readText())
        assertEquals(INK_PAGE_WIDTH, examples.getDouble("unitsPerPage").toFloat(), 0f)
        val cases = examples.getJSONArray("cases")
        for (c in cases.indices()) {
            val data = cases.getJSONObject(c)
            val layout = PdfReadingLayout(data.getJSONArray("heights").floats(), data.getInt("columns") == 2,
                data.getBoolean("cover"), data.getDouble("gutter").toFloat())
            assertArrayEquals(data.getJSONArray("size").floats(), floatArrayOf(layout.width, layout.height.toFloat()), 0f)
            val origins = data.getJSONArray("origins")
            for ((i, page) in layout.pages.withIndex()) assertArrayEquals(origins.getJSONArray(i).floats(),
                floatArrayOf(page.left, page.top.toFloat()), 0f)
            val queries = data.getJSONArray("nearest")
            for (i in queries.indices()) {
                val row = queries.getJSONArray(i)
                assertEquals(row.getInt(2), layout.nearest(row.getDouble(0).toFloat(), row.getDouble(1)))
            }
            val paths = data.getJSONArray("paths")
            for (i in paths.indices()) {
                val pathData = paths.getJSONObject(i)
                val input = pathData.getJSONArray("points")
                val samples = input.indices().map { k ->
                    val (x, y) = input.getJSONArray(k).floats()
                    point(x, y, k)
                }
                val parts = layout.split(pathData.getInt("origin"), samples)
                val expected = pathData.getJSONArray("pages")
                assertEquals(expected.indices().map { expected.getInt(it) }, parts.map { it.page })
                for ((a, b) in parts.zipWithNext()) {
                    val left = a.samples.last()
                    val right = b.samples.first()
                    val next = right.pos + layout.pages[b.page].offsetFrom(layout.pages[a.page])
                    assertEquals(0f, left.pos.distance(next), .001f)
                    assertEquals(left.copy(pos = right.pos), right)
                }
            }
        }
    }

    @Test fun interpolatedDataBelongsToBothPagesAndASingleTapStaysLocal() {
        val layout = PdfReadingLayout(floatArrayOf(1000f, 1000f), true, false, 36f)
        val start = point(918f, 240f)
        val parts = layout.split(0, listOf(start, point(1118f, 340f, 1)))
        val seam = parts.first().samples.last()
        assertEquals(2, parts.size)
        assertEquals(Vec(1018f, 290f), seam.pos)
        assertEquals(.35f, seam.pressure, .0001f)
        assertEquals(3f, seam.width, 0f)
        assertEquals(-24f, seam.tiltX, 0f)
        assertEquals(16f, seam.tiltY, 0f)
        assertTrue(seam.hasPressure)
        assertEquals(50L, seam.time)
        for (x in listOf(Math.nextDown(1018f), 1018f, Math.nextUp(1018f))) {
            val almost = layout.split(0, listOf(start, point(x, 245f), point(1120f, 240f)))
            assertEquals(listOf(0, 1), almost.map { it.page })
            assertEquals(84f, almost.last().samples.last().pos.x, .001f)
        }
        assertEquals(listOf(PdfInkPart(1, listOf(start))), layout.split(1, listOf(start)))
        assertTrue(layout.split(1, emptyList()).isEmpty())
        val corner = PdfReadingLayout(FloatArray(4) { 1000f }, true, false, 28f)
        val diagonal = corner.split(0, listOf(point(940f, 940f), point(1100f, 1100f, 1)))
        assertEquals(listOf(0, 3), diagonal.map { it.page })
    }

    @Test fun viewportKeepsInkInPageUnitsAtPinchFocusAndTheEndOfALongDocument() {
        val last = PdfReadingLayout.MAX_READING_PAGES - 1
        val layout = PdfReadingLayout(FloatArray(last + 1) { 96321.125f }, false, false, 36f)
        val view = PdfReadingViewport(layout, last)
        assertTrue(view.visible().isEmpty())
        view.resize(360, 720)
        assertEquals(listOf(last), view.visible())
        val before = view.origin(last)
        assertEquals(28 * view.scale, before.y, .001f)
        assertEquals(last, view.hit(170f, 180f))
        val focus = (Vec(170f, 180f) - before) * (1f / view.scale)
        view.zoomAt(3.5f, 170f, 180f)
        assertEquals(0f, (view.origin(last) + focus * view.scale).distance(Vec(170f, 180f)), .001f)
        view.resize(740, 340)
        assertEquals(last, view.selected)
        view.move(0f, 100000000f)
        assertTrue(view.origin(last).y < 0f)
        view.fitWidth()
        assertEquals(28 * view.scale, view.origin(last).y, .001f)
        assertNull(view.hit(1f, 30f))
        view.jump(0)
        view.move(-200f, -500f)
        assertEquals(28 * view.scale, view.origin(0).x, .001f)
        assertEquals(28 * view.scale, view.origin(0).y, .001f)
    }

    @Test fun readingSelectionStaysOnTheRightPageWhenPanningBetweenSpreads() {
        val layout = PdfReadingLayout(FloatArray(20) { 1333f }, true, false, 160f)
        val view = PdfReadingViewport(layout, 1)
        view.resize(1108, 650)
        assertEquals(listOf(0, 1), view.visible())
        assertEquals(1, view.hit(788f, 155f))
        assertNull(view.hit(554f, 155f))
        view.move(0f, 1361 * view.scale)
        assertEquals(3, view.selected)
        assertEquals(listOf(2, 3), view.visible())
        view.select(2)
        view.move(0f, 1361 * view.scale)
        assertEquals(4, view.selected)
        view.fitPage()
        assertTrue(view.origin(4).y >= 0f)
        assertTrue(view.origin(4).y + 1333 * view.scale <= 650f)
    }

    @Test fun bitmapSlotsRespectBudgetAcrossZoomAndMixedAspectRatios() {
        for (heap in listOf(32L, 128L, 256L, 4096L)) {
            val budget = PdfReadingBudget(heap * 1024 * 1024)
            for (count in listOf(1, 2, 4, 12, 36, 1000)) for (h in listOf(10f, 450f, 1000f, 1542f, 100000f)) {
                val raster = rasterSize(INK_PAGE_WIDTH / h, budget.edge(count, h, 8f))
                assertTrue((count + 1L) * 4 * raster.width * raster.height <= budget.bytes)
            }
        }
        for (h in listOf(Float.NaN, -.5f, 0f, 100001f)) assertThrows(IllegalArgumentException::class.java) {
            PdfReadingLayout(floatArrayOf(h), false, false, 36f)
        }
    }

    @Test fun compactViewportFitsTallPagesAndCentersShortDocuments() {
        val short = PdfReadingLayout(floatArrayOf(400f, 400f), true, false, 36f)
        val spread = PdfReadingViewport(short, 0)
        spread.resize(972, 600)
        assertEquals((600 - 400 * spread.scale) / 2, spread.origin(0).y, .001f)
        assertEquals(listOf(0, 1), spread.visible())
        val tall = PdfReadingLayout(floatArrayOf(1000f, 1800f), false, false, 36f)
        val view = PdfReadingViewport(tall, 1)
        view.resize(720, 144)
        view.fitPage()
        assertTrue(view.origin(1).y > 0)
        assertTrue(view.origin(1).y + tall.pages[1].height * view.scale <= 144f)
        view.fitWidth()
        val start = view.origin(1).y / view.scale
        view.resize(380, 600)
        assertEquals(start, view.origin(1).y / view.scale, .002f)
    }

    @Test fun fitPageKeepsBothSidesOfAMixedHeightSpreadInView() {
        val layout = PdfReadingLayout(floatArrayOf(700f, 1630f, 870f), true, false, 36f)
        val view = PdfReadingViewport(layout, 0)
        view.resize(960, 470)
        view.fitPage()
        assertEquals(view.origin(0).y, view.origin(1).y, .001f)
        assertTrue(view.origin(1).y >= 0)
        assertTrue(view.origin(1).y + layout.pages[1].height * view.scale <= 470)
        assertTrue(view.verticalExtent < 1f)
        assertEquals(0f, view.verticalPosition, .001f)
        view.move(0f, 10_000f)
        assertEquals(1f, view.verticalPosition, .001f)
    }

    @Test fun randomSparseSegmentsNeverDropAnEndpointAcrossSpreads() {
        val random = kotlin.random.Random(402)
        val layout = PdfReadingLayout(FloatArray(15) { random.nextInt(467, 1700).toFloat() }, true, true, 160f)
        repeat(1000) {
            val origin = random.nextInt(layout.pages.size)
            val target = random.nextInt(layout.pages.size)
            val to = layout.pages[target]
            val destination = Vec(random.nextFloat() * 999f, random.nextFloat() * to.height)
            val end = destination + to.offsetFrom(layout.pages[origin])
            val parts = layout.split(origin, listOf(point(300f, 120f), point(end.x, end.y, 1)))
            assertEquals(origin, parts.first().page)
            assertEquals(target, parts.last().page)
            assertEquals(0f, parts.last().samples.last().pos.distance(destination), .002f)
            assertTrue(parts.all { p -> p.samples.isNotEmpty() })
            assertEquals(parts.size, parts.distinctBy { p -> p.page }.size)
        }
    }

    @Test fun crossPageUndoIsAtomicWhileUnrelatedPageHistoryRemainsIndependent() {
        val history = PageInkJournal()
        val a = listOf(line(40f))
        val b = listOf(line(900f))
        history.change(mapOf(0 to a, 1 to b))
        history.markSaved()
        history.change(1, b + line(2f))
        history.change(2, listOf(line(10f)))
        assertFalse(history.canUndo(0))
        assertTrue(history.undo(1))
        assertTrue(history.canUndo(0))
        assertTrue(history.undo(0))
        assertEquals(setOf(2), history.snapshot().pages)
        assertTrue(history.redo(1))
        assertSame(a, history.strokes(0))
        assertSame(b, history.strokes(1))
        assertEquals(setOf(2), history.changedPages())
        history.undo(null)
        history.change(0, listOf(line(20f)))
        assertFalse(history.canRedo(1))
        assertFalse(history.canRedo(null))
        history.undo(null)
        history.undo(null)
        assertTrue(history.snapshot().pages.isEmpty())
    }

    @Test fun failedMultiPageChangeLeavesNoPartialHistory() {
        val history = PageInkJournal()
        val one = line(55f)
        val full = List(MAX_ELEMENTS) { one }
        history.reset(mapOf(0 to full))
        assertFalse(history.change(mapOf(1 to listOf(one), 2 to listOf(one))))
        assertSame(full, history.strokes(0))
        assertFalse(history.canUndo(null))
        assertFalse(history.dirty)
        assertTrue(history.change(mapOf(1 to listOf(one), 0 to emptyList())))
        assertTrue(history.undo(null))
        assertFalse(history.dirty)
    }
}
