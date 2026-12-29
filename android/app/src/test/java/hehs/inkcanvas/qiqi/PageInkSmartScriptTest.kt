package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.board.InkStyle
import hehs.inkcanvas.qiqi.board.InkTaper
import hehs.inkcanvas.qiqi.board.Sample
import hehs.inkcanvas.qiqi.board.SmartScriptMode
import hehs.inkcanvas.qiqi.board.SmartScriptSettings
import hehs.inkcanvas.qiqi.board.Stroke
import hehs.inkcanvas.qiqi.board.Vec
import java.io.File
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test

internal class ReaderInkFixture {
    private val json = run {
        val path = "shared/mobile/ink-document.json"
        JSONObject(listOf(File(path), File("../../$path")).first(File::isFile).readText())
    }
    private val pages = json.getJSONArray("pages")
    val width = pages.getJSONArray(0).getDouble(0).toFloat()
    val height = pages.getJSONArray(0).getDouble(1).toFloat()
    val activePage = json.getInt("activePage")
    val layout = PdfReadingLayout(FloatArray(pages.length()) { pages.getJSONArray(it).getDouble(1).toFloat() },
        spread = false, cover = false, gutter = json.getDouble("gap").toFloat())
    val style = InkStyle(width = json.getDouble("baseWidth").toFloat(), taper = InkTaper.NONE)
    private val widths = json.getJSONArray("width")
    private val pressures = json.getJSONArray("pressure")
    val interval = json.getLong("intervalMs")
    val existing = Stroke(samples(json.getJSONArray("existing")), style, layer = 2, order = 4)
    val cases = json.getJSONArray("cases").let { items -> List(items.length()) { items.getJSONObject(it) } }
    fun samples(test: JSONObject): List<Sample> = samples(test.getJSONArray("xy"))

    private fun samples(points: JSONArray) = List(points.length() / 2) { i ->
        Sample(Vec(points.getDouble(2 * i).toFloat(), points.getDouble(2 * i + 1).toFloat()),
            pressures.getDouble(i % pressures.length()).toFloat(), widths.getDouble(i % widths.length()).toFloat(),
            interval * i, tiltX = 9f, tiltY = -12f, hasPressure = true)
    }
}

class PageInkSmartScriptTest {
    @Test fun nearAxisRefinementInReaderStillProtectsEndsPressureAndNeighboringInk() {
        val points = List(11) { i -> Sample(Vec(230f + 7f * i, 280f + 1.05f * i), pressure = .4f + .04f * i,
            width = 2f + .1f * i, time = 9L * i, hasPressure = true) }
        val style = InkStyle(width = 3f)
        val source = listOf(PdfInkPart(1, points))
        val settings = SmartScriptSettings(SmartScriptMode.STRONG)
        val refined = PageInkSmartScript.refine(source, 1, 1000f, style, emptyList(), settings)
        val disabled = PageInkSmartScript.refine(source, 1, 1000f, style, emptyList(), settings.copy(straighten = false))
        assertNotEquals(disabled, refined)
        val result = refined.single()
        assertEquals(1, result.page)
        assertEquals(points.first(), result.samples.first())
        assertEquals(points.last(), result.samples.last())
        assertEquals(points, result.samples.mapIndexed { i, sample -> sample.copy(pos = points[i].pos) })
        assertTrue(points.zip(result.samples).all { (a, b) -> a.pos.distance(b.pos) <= .801f })
        val adjacentStroke = Stroke(points.map { it.copy(pos = it.pos + Vec(0f, 1f)) }, style)
        assertSame(source, PageInkSmartScript.refine(source, 1, 1000f, style, listOf(adjacentStroke), settings))
    }

    @Test fun sharedDocumentGesturesRetainPageAssignmentAnchorsAndMetadata() {
        val fixture = ReaderInkFixture()
        for (test in fixture.cases) {
            val samples = fixture.samples(test)
            val original = fixture.layout.split(fixture.activePage, samples)
            val pages = test.getJSONArray("pages").let { raw -> List(raw.length()) { raw.getInt(it) } }
            val label = test.getString("id")
            assertEquals(label, pages, original.map(PdfInkPart::page))
            for (mode in SmartScriptMode.entries) {
                val options = SmartScriptSettings(mode, characterSpacing = 1.8f, lineSpacing = 2f)
                val refined = PageInkSmartScript.refine(original, fixture.activePage, fixture.height, fixture.style,
                    listOf(fixture.existing), options)
                assertEquals(label, pages, refined.map(PdfInkPart::page))
                if (!test.getBoolean("refine")) {
                    assertSame(label, original, refined)
                    continue
                }
                assertNotEquals(label, original, refined)
                val edited = refined.single().samples
                assertEquals(samples.first(), edited.first())
                assertEquals(samples.last(), edited.last())
                assertEquals(samples, edited.mapIndexed { i, item -> item.copy(pos = samples[i].pos) })
                val offsets = samples.zip(edited) { before, after -> after.pos - before.pos }
                assertTrue(offsets.all { it.length() <= .801f })
                assertEquals(0.0, offsets.sumOf { it.x.toDouble() } / offsets.size, .0001)
                assertEquals(0.0, offsets.sumOf { it.y.toDouble() } / offsets.size, .0001)
            }
        }
    }

    @Test fun onlyTheNewPenStrokeChangesAndOneUndoRestoresExistingMarkup() {
        val fixture = ReaderInkFixture()
        val samples = fixture.samples(fixture.cases.first())
        val original = fixture.layout.split(fixture.activePage, samples)
        val settings = SmartScriptSettings(SmartScriptMode.STRONG)
        assertSame(original, PageInkSmartScript.refine(original, fixture.activePage, fixture.height, fixture.style.copy(highlighter = true),
            listOf(fixture.existing), settings))
        val guarded = PageInkSmartScript.refine(original, fixture.activePage, fixture.height, fixture.style,
            List(513) { fixture.existing.copy(id = "existing-$it") }, settings)
        assertSame(original, guarded)
        val refined = PageInkSmartScript.refine(original, fixture.activePage, fixture.height, fixture.style,
            listOf(fixture.existing), settings)
        val added = Stroke(refined.single().samples, fixture.style, layer = 2, order = 5)
        val journal = PageInkJournal()
        journal.reset(mapOf(fixture.activePage to listOf(fixture.existing)))
        assertTrue(journal.change(fixture.activePage, journal.strokes(fixture.activePage) + added))
        assertSame(fixture.existing, journal.strokes(fixture.activePage).first())
        assertTrue(journal.undo(fixture.activePage))
        assertEquals(listOf(fixture.existing), journal.strokes(fixture.activePage))
        assertFalse(journal.canUndo(fixture.activePage))
        assertTrue(journal.redo(fixture.activePage))
        assertEquals(listOf(fixture.existing, added), journal.strokes(fixture.activePage))
    }

    @Test fun widePressureSamplesProtectOldInkAndLongUnderlinesRemainAnchored() {
        val fixture = ReaderInkFixture()
        val raw = fixture.samples(fixture.cases.first())
        val options = SmartScriptSettings(SmartScriptMode.STRONG)
        fun probe(points: List<Sample>, old: List<Stroke> = emptyList()) {
            val parts = listOf(PdfInkPart(0, points))
            assertSame(parts, PageInkSmartScript.refine(parts, 0, fixture.height, fixture.style, old, options))
        }
        val broadEnd = raw.mapIndexed { i, point -> if (i >= raw.lastIndex - 2) point.copy(width = 28f) else point }
        val justBeyond = fixture.existing.copy(samples = fixture.existing.samples.map { it.copy(pos = it.pos + Vec(-92f, 0f)) })
        probe(broadEnd, listOf(justBeyond))
        val underline = raw.mapIndexed { i, point -> point.copy(pos = Vec(300f + 12f * i, point.pos.y)) }
        probe(underline)
        probe(raw, listOf(fixture.existing.copy(samples = List(12_001) { fixture.existing.samples.first() })))
        val thick = raw.map { it.copy(width = 28f) }
        val moves = listOf(Vec(16f - raw.first().pos.x, 0f), Vec(fixture.width - 17f - raw.last().pos.x, 0f),
            Vec(0f, 17f - raw.first().pos.y), Vec(0f, fixture.height - 17f - raw.first().pos.y))
        for (shift in moves) probe(thick.map { it.copy(pos = it.pos + shift) })
    }
}
