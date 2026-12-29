package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.board.*
import hehs.inkcanvas.qiqi.features.OfficeTransport
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.util.Base64

class PdfImportTest {
    @get:Rule val temporary = TemporaryFolder()

    private val encoder = Base64.getEncoder()
    private class Renderer(val rows: JSONArray, val background: String = "", val mode: String = "read") : OfficeTransport {
        var removed = intArrayOf()
        override fun call(method: String, vararg args: Any): Any = error(method)
        override fun request(method: String, vararg args: Any, maxChars: Int): Any {
            assertTrue(maxChars > 0)
            return when (method) {
                "pdfInk" -> {
                    assertEquals(mode, args.single())
                    rows
                }
                "stripPdfInk" -> {
                    removed = args.single() as IntArray
                    background
                }
                else -> error(method)
            }
        }
    }

    @Test fun selectiveRestoreDoesNotDeleteUnknownOrUnselectedAnnotations() {
        val line = Stroke(listOf(Sample(Vec(15f, 20f), width = 3f)), InkStyle(), layer = 3)
        val first = line.copy(id = newId())
        val second = line.copy(id = newId())
        fun stamp(page: Int, vararg strokes: Stroke): JSONObject {
            val encoded = PdfInkBinary.encode(strokes.toList())
            return JSONObject().put("page", page).put("data", encoder.encodeToString(encoded.data))
                .put("layers", encoder.encodeToString(encoded.layers))
        }
        val unsupported = JSONObject().put("page", 0).put("data", "broken format")
        val rows = JSONArray().put(stamp(0, line)).put(unsupported)
            .put(stamp(0, first, second)).put(stamp(1, line)).put(stamp(2, line.copy(layer = 0)))
        val clean = "%PDF-1.4\n%%EOF\n".toByteArray()
        val renderer = Renderer(rows, encoder.encodeToString(clean))
        val result = PdfEdits.read(renderer, listOf(2, 0))
        assertTrue(result.hasLegacy)
        assertNull(result.strokes[1])
        assertEquals(listOf(first.id, second.id, line.id), result.strokes.getValue(0).map { it.id })
        assertEquals(listOf(3, 3, 3), result.strokes.getValue(0).map { it.layer })
        assertEquals(0, result.strokes.getValue(2).single().layer)
        assertArrayEquals(intArrayOf(0, 2, 4), result.indices)
        val file = temporary.newFile()
        result.writeBackground(renderer, file)
        assertArrayEquals(clean, file.readBytes())
        assertArrayEquals(result.indices, renderer.removed)
    }

    @Test fun precisePageGeometryNormalizesDeviceIndependentInkForTheReader() {
        val line = Stroke(listOf(Sample(Vec(172f, 43f), width = 3f)), InkStyle(), layer = 3)
        val payload = PdfInkBinary.encode(listOf(line))
        val row = JSONObject().put("page", 1).put("data", encoder.encodeToString(payload.data))
            .put("width", 595.276).put("layers", encoder.encodeToString(payload.layers))
        val renderer = Renderer(JSONArray().put(row), mode = "readPages")
        val result = PdfEdits.read(renderer, normalized = true)
        assertFalse(result.hasLegacy)
        val normalized = result.strokes.getValue(1).single()
        assertEquals(172f * 750f / 595.276f, normalized.samples.single().pos.x, .001f)
        val restored = PageInkSnapshot(result.strokes).strokes(1, 595.276f * 4f / 3f).single()
        assertEquals(line.id, restored.id)
        assertEquals(line.layer, restored.layer)
        assertEquals(172f, restored.samples.single().pos.x, .001f)
        row.put("width", 0)
        val invalid = PdfEdits.read(renderer, normalized = true)
        assertTrue(invalid.hasLegacy)
        assertTrue(invalid.indices.isEmpty())
    }

    @Test fun oldHarmonyCollisionsPreserveDistinctInkWhileOrdinaryStampsStillDeduplicate() {
        val oldId = "g01234567012345670123456701234567"
        val upper = Stroke(listOf(Sample(Vec(15f, 20f), .2f, 3f, 12L, 4f, 7f, true)), InkStyle(),
            layer = 3, id = oldId, order = 1L)
        val lower = upper.copy(samples = listOf(Sample(Vec(15f, 70f), .8f, 5f, 23L, 4f, 7f, true)), order = 3L)
        val pressureOnly = lower.copy(samples = lower.samples.map { it.copy(pressure = .6f) })
        val annotations = upper.copy(id = newId(), order = 4L)
        val latest = annotations.copy(samples = annotations.samples.map { it.copy(pos = Vec(45f, 95f)) })
        fun stamp(page: Int, strokes: List<Stroke>): JSONObject {
            val payload = PdfInkBinary.encode(strokes)
            return JSONObject().put("page", page).put("width", 750)
                .put("data", encoder.encodeToString(payload.data)).put("layers", encoder.encodeToString(payload.layers))
        }
        val rows = JSONArray().put(stamp(0, listOf(lower, latest))).put(stamp(0, listOf(pressureOnly, annotations)))
            .put(stamp(0, listOf(upper, upper.copy(order = 2L), lower))).put(stamp(1, listOf(upper)))
        val renderer = Renderer(rows)
        val edits = PdfEdits.read(renderer)
        assertArrayEquals(intArrayOf(0, 1, 2, 3), edits.indices)
        val current = edits.strokes.getValue(0)
        val former = edits.formerStrokes.getValue(0)
        assertEquals(listOf(20f, 70f, 70f, 95f), current.map { it.samples.single().pos.y })
        assertEquals(listOf(70f, 95f), former.map { it.samples.single().pos.y })
        assertEquals(setOf(.2f, .6f, .8f), current.take(3).map { it.samples.single().pressure }.toSet())
        assertEquals(4, current.map(Stroke::id).toSet().size)
        assertTrue(former.all { original -> current.any { it === original } })
        assertEquals(former.first().id, edits.strokes.getValue(1).single().id)
        assertFalse(edits.hasLegacy)
        assertEquals(edits.strokes, PdfEdits.read(renderer).strokes)
        val normalized = PdfEdits.read(Renderer(rows, mode = "readPages"), normalized = true)
        assertEquals(current.map(Stroke::id), normalized.strokes.getValue(0).map(Stroke::id))
        val saved = PdfEdits.read(Renderer(JSONArray().put(stamp(0, current))))
        assertEquals(current, saved.strokes.getValue(0))
        assertTrue(saved.formerStrokes.isEmpty())
    }

    @Test fun crowdedLegacyIdentityRetainsEveryDifferentAppearancePastTheComparisonCache() {
        val old = "gabcdef01abcdef01abcdef01abcdef01"
        val marks = (1..22).map { index ->
            Stroke(listOf(Sample(Vec(10f, index.toFloat()), .5f, 1f)), InkStyle(), id = old)
        }
        val packet = PdfInkBinary.encode(marks)
        val decoded = PdfInkBinary.decode(packet)
        val standalone = restorePdfStrokeIdentities(0, listOf(decoded))
        assertEquals(22, standalone.current.size)
        assertEquals(22, standalone.current.map(Stroke::id).toSet().size)
        assertEquals(decoded.last(), standalone.former?.single())
        assertEquals(standalone, restorePdfStrokeIdentities(0, listOf(PdfInkBinary.decode(packet))))
    }

    @Test fun invalidInkNeverRemovesTheVisibleStamp() {
        val renderer = Renderer(JSONArray().put(JSONObject().put("page", 0).put("data", "")))
        val edits = PdfEdits.read(renderer, listOf(0))
        assertTrue(edits.hasLegacy)
        assertTrue(edits.indices.isEmpty())
        assertTrue(edits.strokes.isEmpty())
        assertThrows(IllegalStateException::class.java) { edits.writeBackground(renderer, temporary.newFile()) }
        assertTrue(renderer.removed.isEmpty())
    }

    @Test fun copyingALargeRendererFramePreservesBinaryBytesAndRejectsTruncation() {
        val sample = "%PDF-1.7\n".toByteArray() + ByteArray(200_000) { it.toByte() }
        val frame = encoder.encodeToString(sample)
        val output = temporary.newFile()
        writePdfFrame(frame, output, sample.size)
        assertArrayEquals(sample, output.readBytes())
        assertThrows(MediaLimitException::class.java) { writePdfFrame(frame, output, sample.size - 1) }
        val broken = frame.replaceRange(65535, 65536, "=")
        assertThrows(IllegalArgumentException::class.java) { writePdfFrame(broken, output, sample.size) }
    }

    @Test fun markerSplitBetweenChunksIsRecognized() {
        val file = temporary.newFile()
        file.writeBytes(ByteArray(65531) + "//InkCanvasVersion 1".toByteArray())
        assertTrue(file.hasInkMarker())
        file.writeText("%PDF-1.7\n/InkCanvasVersionsomething")
        assertTrue(file.hasInkMarker()) // Only a hint. The renderer checks the actual dictionary type.
        file.writeText("%PDF-1.7\n/Stamp /Version 1")
        assertFalse(file.hasInkMarker())
    }
}
