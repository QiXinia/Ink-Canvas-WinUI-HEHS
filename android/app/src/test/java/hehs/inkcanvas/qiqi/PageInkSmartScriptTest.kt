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
                for ((before, after) in samples.zip(edited)) assertTrue(before.pos.distance(after.pos) <= 3.001f)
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
}
