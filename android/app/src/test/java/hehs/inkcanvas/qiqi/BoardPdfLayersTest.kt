package hehs.inkcanvas.qiqi

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.Color
import hehs.inkcanvas.qiqi.board.*
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode
import java.io.ByteArrayOutputStream
import java.io.File
import java.util.zip.InflaterInputStream
import kotlin.math.roundToInt

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35])
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class BoardPdfLayersTest {
    @Test fun sharedPaintCasesKeepUncoveredInkEditable() {
        val root = generateSequence(File(".").absoluteFile) { it.parentFile }
        val fixture = root.map { File(it, "shared/mobile/board-pdf-layers.json") }.first(File::isFile)
        val cases = JSONObject(fixture.readText()).getJSONArray("cases")
        for (caseIndex in 0 until cases.length()) {
            val case = cases.getJSONObject(caseIndex)
            val rows = case.getJSONArray("paint")
            val paint = List(rows.length()) { index ->
                val row = rows.getJSONArray(index)
                val box = Box(row.float(1), row.float(2), row.float(3), row.float(4))
                PdfPaintBounds(box, if (row.getString(0) == "ink") 2 else 0,
                    occludesInk = row.getString(0) != "background", group = if (row.length() > 5) row.getString(5) else null)
            }
            val extent = paint.map(PdfPaintBounds::bounds).reduce(Box::union)
            val expected = case.getJSONArray("merged").let { merged -> List(merged.length(), merged::getInt) }
            val actual = rasterizedPdfLayers(paint, extent, margin = 0f)
            assertEquals(case.getString("case"), expected, actual.indices.filter { actual[it] })
        }
    }

    @Test fun exhaustedExtractionBudgetsKeepTheEarlierInkInPaintOrder() {
        val page = Box(0f, 0f, 90f, 90f)
        val paint = listOf(PdfPaintBounds(Box(10f, 10f, 21f, 12f), 25_000),
            PdfPaintBounds(Box(22f, 22f, 35f, 25f), 25_000),
            PdfPaintBounds(Box(44f, 30f, 63f, 32f), 25_000))
        assertArrayEquals(booleanArrayOf(true, false, false), rasterizedPdfLayers(paint, page, 1f))
        assertArrayEquals(booleanArrayOf(true, true, true), rasterizedPdfLayers(paint, page, 1f, budget = 0))
    }

    @Test fun pdfRasterPreservesCoverOrderAndEditableAnnotationKeepsPressureAndLayers() {
        fun points(vararg rows: FloatArray) = rows.mapIndexed { index, row ->
            Sample(Vec(row[0], row[1]), row[2], row[3], index * 20L,
                if (index == 0) 12f else 0f, if (index == 0) -8f else 0f, true)
        }
        fun ink(index: Int, order: Long, color: Int, rows: List<Sample>, layer: Int = 0, marker: Boolean = false) =
            Stroke(rows, InkStyle(color, width = rows.last().width, taper = InkTaper.NONE,
                highlighter = marker, highlighterAlpha = if (marker) 110 else 255),
                layer = layer, order = order, id = "dd6dea36-494f-4ee8-b535-00000000000$index")
        val behind = ink(1, 1L, Color.rgb(30, 73, 190), points(floatArrayOf(-12f, 74f, .5f, 5f), floatArrayOf(65f, 74f, .8f, 8f)))
        val covered = ink(2, 2L, Color.rgb(45, 100, 210), points(floatArrayOf(52f, 74f, .3f, 6f), floatArrayOf(145f, 74f, .7f, 8f)))
        val outside = ink(3, 3L, Color.rgb(230, 26, 38), points(floatArrayOf(-38f, 22f, .18f, 4f),
            floatArrayOf(-3f, 23f, .58f, 7f), floatArrayOf(36f, 24f, .91f, 11f)))
        val raised = ink(4, 5L, Color.rgb(27, 124, 54), points(floatArrayOf(175f, 172f, .53f, 7f), floatArrayOf(243f, 174f, .65f, 8f)))
        val highlight = ink(5, 6L, Color.rgb(255, 173, 12), points(floatArrayOf(102f, 144f, .38f, 16f), floatArrayOf(224f, 148f, .86f, 22f)),
            layer = 2, marker = true)
        val color = Color.rgb(242, 222, 90)
        val imageBytes = ByteArrayOutputStream()
        val tile = Bitmap.createBitmap(4, 4, Bitmap.Config.ARGB_8888)
        try {
            tile.eraseColor(color)
            assertTrue(tile.compress(Bitmap.CompressFormat.PNG, 100, imageBytes))
        } finally { tile.recycle() }
        val picture = BoardObject(ObjectKind.IMAGE, Box(118f, 42f, 168f, 108f), data = imageBytes.toByteArray(), order = 4L)
        val zeroOpacity = picture.copy(rect = Box(160f, 160f, 270f, 190f), opacity = 0f, order = 7L, id = newId())
        val sheet = Vec(320f, 220f)
        val page = BoardPage(listOf(behind, covered, outside, picture, raised, highlight, zeroOpacity), layers = 3,
            viewport = Vec(820f, 1180f), slide = BoardSlide(newId(), sheet))
        val snapshot = BoardSnapshot(BoardFile(main = Deck(listOf(page))), 0, page.viewport)
        val bounds = Box(-56f, 0f, 320f, 220f)
        assertEquals(bounds, page.outputFrame(page.viewport))
        val geometry = BoardPdfGeometry(bounds)
        val paper = geometry.paper
        val bytes = ByteArrayOutputStream().also { assertTrue(snapshot.writeDocument(OutputKind.PDF, it)) }.toByteArray()
        val wire = bytes.toString(Charsets.ISO_8859_1)
        assertTrue(wire.contains("/MediaBox [0 0 282 165]"))
        val stampData = checkNotNull(Regex("/InkCanvasData (\\d+) 0 R").find(wire)).groupValues[1]
        val layers = checkNotNull(Regex("/InkCanvasLayers (\\d+) 0 R").find(wire)).groupValues[1]
        fun bytesOfObject(number: String): ByteArray {
            val match = checkNotNull(Regex("\\n$number 0 obj\\n.*?/Length (\\d+) >>\\nstream\\n").find(wire))
            val start = match.range.last + 1
            return bytes.copyOfRange(start, start + match.groupValues[1].toInt())
        }
        val decoded = PdfInkBinary.decode(PdfPayload(InflaterInputStream(bytesOfObject(stampData).inputStream()).readBytes(),
            bytesOfObject(layers)))
        val transform = geometry.toInk
        val editable = listOf(outside, raised, highlight)
        assertEquals(editable.map(Stroke::id), decoded.map(Stroke::id))
        for ((original, recovered) in editable.zip(decoded)) {
            assertEquals(original.style.displayColor, recovered.style.displayColor)
            assertEquals(original.layer, recovered.layer)
            assertEquals(original.order, recovered.order)
            assertEquals(original.transformed(transform).samples, recovered.samples)
        }

        val dct = checkNotNull(Regex("/Filter /DCTDecode /Length (\\d+) >>\\nstream\\n").find(wire))
        val bitmap = checkNotNull(BitmapFactory.decodeByteArray(bytes, dct.range.last + 1, dct.groupValues[1].toInt()))
        try {
            val raster = geometry.toRaster
            fun pixel(position: Vec): Int = raster(position).let { bitmap.getPixel(it.x.roundToInt(), it.y.roundToInt()) }
            val visibleFixed = pixel(Vec(15f, 74f))
            assertTrue(Color.blue(visibleFixed) > Color.red(visibleFixed) + 80)
            val cover = pixel(Vec(131f, 74f))
            assertTrue(Color.red(cover) > 225 && Color.green(cover) > 200 && Color.blue(cover) < 115)
            val underEditable = pixel(Vec(-3f, 23f))
            assertTrue(Color.red(underEditable) > 245 && Color.green(underEditable) > 245 && Color.blue(underEditable) > 245)
        } finally { bitmap.recycle() }

        val all = listOf(behind, covered, outside, raised, highlight)
        val names = listOf("fixed by later ink", "fixed by foreground picture", "editable negative-coordinate pressure",
            "editable ordinary pen", "editable highlighter layer 3")
        val readerScale = 1000f / (paper.width * 4f / 3f)
        val values = all.zip(names).map { (stroke, name) ->
            val colorValue = stroke.style.color
            val points = stroke.samples.zip(stroke.transformed(transform).samples).map { (board, stamp) ->
                JSONObject().put("board", board.pos.array()).put("stampLocal", stamp.pos.array())
                    .put("readerLocal", (stamp.pos * readerScale).array()).put("pressure", board.pressure)
                    .put("widthStamp", stamp.width).put("widthReader", stamp.width * readerScale)
                    .put("timeMs", board.time).put("hasPressure", board.hasPressure)
                    .put("tilt", JSONArray(listOf(stamp.tiltX, stamp.tiltY)))
            }
            JSONObject().put("name", name).put("fileId", stroke.id).put("layerIndex", stroke.layer).put("layerOrder", stroke.order)
                .put("rgb", JSONArray(listOf(Color.red(colorValue), Color.green(colorValue), Color.blue(colorValue))))
                .put("highlighter", stroke.style.highlighter).put("highlighterOpacity", stroke.style.highlighterAlpha)
                .put("editable", stroke in editable).put("points", JSONArray(points))
        }
        val expected = JSONObject().put("source", "Synthetic test strokes only")
            .put("coordinateConvention", "Original board DIP; Android stamp-local DIP; reader at width 1000 DIP")
            .put("sourceSheet", sheet.array()).put("expandedBounds", JSONArray(listOf(bounds.left, bounds.top, bounds.right, bounds.bottom)))
            .put("pdfMediaBoxPoints", JSONArray(listOf(paper.width, paper.height))).put("strokes", JSONArray(values))
        val folder = System.getProperty("ink.evidence")?.let(::File) ?: return
        check(folder.isDirectory || folder.mkdirs())
        File(folder, "android-editable-board.pdf").writeBytes(bytes)
        File(folder, "android-editable-board-expected.json").writeText(expected.toString(2))
        File(folder, "android-editable-board-source.icink").outputStream().use(snapshot::save)
    }

    @Test fun aFixedContourKeepsItsEntireShapeInThePageAndBlocksEarlierInk() {
        val paint = listOf(
            PdfPaintBounds(Box(12f, 10f, 22f, 14f), 2),
            PdfPaintBounds(Box(35f, 42f, 65f, 44f), 2, group = "crossbars"),
            PdfPaintBounds(Box(8f, 9f, 45f, 15f), 2, group = "crossbars"),
            PdfPaintBounds(Box(50f, 30f, 75f, 58f)),
            PdfPaintBounds(Box(80f, 80f, 90f, 87f), 6, group = "polygon"),
            PdfPaintBounds(Box(81f, 85f, 95f, 94f), 3, group = "polygon"),
        )
        assertArrayEquals(booleanArrayOf(true, true, true, false, false, false),
            rasterizedPdfLayers(paint, Box(0f, 0f, 100f, 100f), 0f))
    }

    private fun JSONArray.float(index: Int) = getDouble(index).toFloat()
    private fun Vec.array() = JSONArray(listOf(x, y))
}
