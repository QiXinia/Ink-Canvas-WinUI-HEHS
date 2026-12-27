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
