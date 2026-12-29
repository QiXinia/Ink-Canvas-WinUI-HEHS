package hehs.inkcanvas.qiqi

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.Color
import hehs.inkcanvas.qiqi.board.*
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
class BoardPdfGeometryTest {
    @Test fun paperSizeUsesTheBoardDipsInBothOrientationsAndClampsExtremePages() {
        val viewport = Vec(820f, 1180f)
        val sizes = listOf(Vec(1234.5f, 678.25f), Vec(612.25f, 958.5f), Vec(100_000f, 1f), Vec(1f, 100_000f))
        val dimensions = listOf("925.875 508.6875", "459.1875 718.875", "14400 1", "1 14400")
        val pages = sizes.map { size -> BoardPage(viewport = viewport, slide = BoardSlide(newId(), size)) }
        val source = BoardSnapshot(BoardFile(main = Deck(pages)), 0, viewport)
        val bytes = ByteArrayOutputStream().also { assertFalse(source.writeDocument(OutputKind.PDF, it)) }.toByteArray()
        val wire = bytes.toString(Charsets.ISO_8859_1)
        assertEquals(dimensions, Regex("/MediaBox \\[0 0 ([^]]+)]").findAll(wire).map { it.groupValues[1] }.toList())
        for ((index, paper) in dimensions.withIndex()) {
            val geometry = BoardPdfGeometry(source.pageOutputFrame(index))
            assertEquals(paper, "${geometry.paper.widthText} ${geometry.paper.heightText}")
            val point = sizes[index] * .5f
            val raster = geometry.toRaster(point)
            val mapped = Vec(raster.x * geometry.paper.width / geometry.image.width,
                raster.y * geometry.paper.height / geometry.image.height)
            val stamp = geometry.toInk(point) * .75f
            assertEquals(stamp.x, mapped.x, .002f)
            assertEquals(stamp.y, mapped.y, .002f)
        }
        val evidence = System.getProperty("ink.evidence")?.let(::File) ?: return
        check(evidence.isDirectory || evidence.mkdirs())
        File(evidence, "android-physical-board-source.icink").outputStream().use(source::save)
        File(evidence, "android-physical-board.pdf").writeBytes(bytes)
    }

    @Test fun editableShapeRetainsLocalControlsAndComposesTheStampAndReadingMatrices() {
        val sourceMatrix = Affine(a = 0f, b = 1f, c = -1f, d = 0f, x = 100f, y = 30f)
        val original = """{"Kind":10,"Construction":0,"Parameters":[10,10,40,35],"Transform":[0,1,-1,0,100,30]}"""
        val shape = ShapeSource(newId(), "inkcanvas.shape", original)
        val points = listOf(Vec(10f, 10f), Vec(40f, 10f), Vec(40f, 35f))
        val shapes = points.zipWithNext().mapIndexed { order, (start, end) ->
            Stroke(listOf(start, end).map { Sample(sourceMatrix(it), .5f, 4f) }, InkStyle(),
                shape = true, source = shape, order = order.toLong())
        }
        val offPaper = Stroke(listOf(Sample(Vec(-20f, 180f), .5f, 2f)), InkStyle(), order = 4L)
        val viewport = Vec(820f, 1180f)
        val page = BoardPage(shapes + offPaper, viewport = viewport, slide = BoardSlide(newId(), Vec(320f, 220f)))
        val board = BoardSnapshot(BoardFile(main = Deck(listOf(page))), 0, viewport)
        val bytes = ByteArrayOutputStream().also { assertFalse(board.writeDocument(OutputKind.PDF, it)) }.toByteArray()
        val wire = bytes.toString(Charsets.ISO_8859_1)
        val id = Regex("/InkCanvasData (\\d+) 0 R").find(wire)!!.groupValues[1]
        val blob = Regex("\\n$id 0 obj\\n.*?/Length (\\d+) >>\\nstream\\n").find(wire)!!
        val saved = InflaterInputStream(bytes.inputStream(blob.range.last + 1, blob.groupValues[1].toInt())).use { it.readBytes() }
        val read = PdfInkBinary.decode(PdfPayload(saved)).take(2)
        val export = BoardPdfGeometry(board.pageOutputFrame(0)).toInk
        val reader = Affine.rotate(1.0f).then(Affine.translate(Vec(140f, -10f)))
        for ((index, part) in read.withIndex()) {
            assertEquals(shape.group, part.group)
            for ((stroke, transform) in listOf(part to export, part.transformed(reader) to export.then(reader))) {
                val definition = JSONObject(checkNotNull(stroke.source).definition)
                assertEquals("[10,10,40,35]", definition.getJSONArray("Parameters").toString())
                val composed = checkNotNull(definition.getJSONArray("Transform").affine())
                val a = sourceMatrix.then(transform)(points[index])
                val b = composed(points[index])
                assertEquals(a.x, b.x, .0001f)
                assertEquals(a.y, b.y, .0001f)
                assertEquals(b.x, stroke.samples.first().pos.x, .0001f)
                assertEquals(b.y, stroke.samples.first().pos.y, .0001f)
            }
        }
        assertEquals(original, shape.definition)
    }

    @Test fun importedEnbBackgroundStaysLockedAndMovedPictureIsCompositedOnce() {
        fun png(color: Int): ByteArray {
            val bitmap = Bitmap.createBitmap(4, 4, Bitmap.Config.ARGB_8888)
            try {
                bitmap.eraseColor(color)
                return ByteArrayOutputStream().also { check(bitmap.compress(Bitmap.CompressFormat.PNG, 100, it)) }.toByteArray()
            } finally { bitmap.recycle() }
        }
        val paper = Vec(320f, 220f)
        val background = BoardObject(ObjectKind.IMAGE, Box(0f, 0f, paper.x, paper.y), data = png(Color.WHITE),
            locked = true, isPageBackground = true, order = 0L)
        val picture = BoardObject(ObjectKind.IMAGE, Box(10f, 30f, 60f, 70f), data = png(Color.RED), order = 1L)
        val page = BoardPage(listOf(background, picture), viewport = paper, slide = BoardSlide(newId(), paper))
        val input = File.createTempFile("board-pdf-enb-", ".enb")
        val editor = BoardEngine()
        try {
            input.outputStream().use { BoardSnapshot(BoardFile(main = Deck(listOf(page))), 0, paper).saveEnb(it) }
            editor.load(readEnb(input).document)
        } finally { input.delete() }
        assertTrue(checkNotNull(editor.page.pageBackground).locked)
        assertFalse(editor.selectPoint(Vec(200f, 150f), 2f))
        assertTrue(editor.selectPoint(Vec(35f, 50f), 2f))
        editor.transformSelection(Affine.translate(Vec(100f, 0f)))
        val editing = editor.page.copy(elements = editor.page.elements.map { item ->
            if (item is BoardObject && !item.isPageBackground) item.copy(opacity = .5f) else item
        })
        val source = BoardSnapshot(editor.file.copy(main = Deck(listOf(editing))), editor.revision, paper)
        val data = ByteArrayOutputStream().also { assertFalse(source.writeDocument(OutputKind.PDF, it)) }.toByteArray()
        val wire = data.toString(Charsets.ISO_8859_1)
        val images = Regex("/Filter /DCTDecode /Length (\\d+) >>\\nstream\\n").findAll(wire).toList()
        val image = images.single()
        val bitmap = checkNotNull(BitmapFactory.decodeByteArray(data, image.range.last + 1, image.groupValues[1].toInt()))
        try {
            val geometry = BoardPdfGeometry(source.pageOutputFrame(0))
            fun pixel(x: Float, y: Float) = geometry.toRaster(Vec(x, y)).let { bitmap.getPixel(it.x.roundToInt(), it.y.roundToInt()) }
            val old = pixel(35f, 50f)
            assertTrue(Color.red(old) > 245 && Color.green(old) > 245 && Color.blue(old) > 245)
            val moved = pixel(135f, 50f)
            assertTrue(Color.red(moved) > 245 && Color.green(moved) in 114..140 && Color.blue(moved) in 114..140)
        } finally { bitmap.recycle() }
    }
}
