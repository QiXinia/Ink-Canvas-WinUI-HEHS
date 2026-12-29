package hehs.inkcanvas.qiqi

import android.graphics.Bitmap
import android.graphics.BitmapFactory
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
import java.util.Base64
import java.util.zip.InflaterInputStream
import kotlin.math.PI
import kotlin.math.cos
import kotlin.math.sin

/** Exercises text with actual vector ink, pressure, highlighter alpha, layers and a second page. */
internal fun lessonBoard(textBelowInk: Boolean = true): BoardSnapshot {
    val ink = 0xff192943.toInt()
    val blue = 0xff126cc4.toInt()
    val orange = 0xffd05128.toInt()
    val items = mutableListOf<Element>()
    fun text(x: Int, y: Int, value: String, size: Int, color: Int = ink) {
        items += BoardObject(ObjectKind.TEXT, Box(x.toFloat(), y.toFloat(), 995f, y + 62f),
            text = value, textSize = size.toFloat(), color = color, order = items.size.toLong())
    }
    fun line(points: List<Vec>, color: Int, width: Float, layer: Int = 0, marker: Boolean = false) {
        items += Stroke(points.mapIndexed { i, p -> Sample(p, .64f, width, 6L * i, 4f, -9f, true) },
            InkStyle(color, width, InkTaper.NONE, highlighter = marker),
            layer, order = items.size.toLong())
    }
    fun segment(x1: Int, y1: Int, x2: Int, y2: Int, color: Int = ink, width: Float = 2f) =
        line(listOf(Vec(x1.toFloat(), y1.toFloat()), Vec(x2.toFloat(), y2.toFloat())), color, width)
    text(106, 114, "三角函数的图像", 32)
    line(listOf(Vec(111f, 150f), Vec(320f, 150f)), 0xffffcd36.toInt(), 17f, marker = true)
    text(108, 173, "周期  T = 2π", 19)
    segment(601, 140, 639, 140, blue, 4f)
    text(652, 125, "y = sin x", 21, blue)
    segment(768, 140, 806, 140, orange, 4f)
    text(819, 125, "y = cos x", 21, orange)
    segment(91, 396, 934, 396)
    segment(924, 390, 934, 396)
    segment(924, 402, 934, 396)
    segment(139, 553, 139, 234)
    segment(133, 244, 139, 234)
    segment(145, 244, 139, 234)
    text(945, 379, "x", 18)
    text(133, 201, "y", 18)
    text(109, 258, "1", 17)
    text(103, 504, "−1", 17)
    listOf("0", "π/2", "π", "3π/2", "2π").forEachIndexed { index, label ->
        val x = 139 + index * 185
        segment(x, 390, x, 402)
        text(x - (label.length * 5), 411, label, 17)
    }
    for (phase in 0..1) {
        line((0..240).map { step ->
            val angle = 2 * PI * step / 240
            val y = if (phase == 0) sin(angle) else cos(angle)
            Vec(139f + 740f * step / 240, 396f - 122 * y.toFloat())
        }, if (phase == 0) blue else orange, 4.5f, layer = phase + 1)
    }
    // Keep this shared interoperability sample wholly editable. Covered ink has a separate fixture.
    val text = items.filterIsInstance<BoardObject>()
    val marks = items.filterIsInstance<Stroke>()
    val ordered = if (textBelowInk) {
        text.mapIndexed { index, item -> item.copy(order = index.toLong()) } +
            marks.mapIndexed { index, item -> item.copy(order = (text.size + index).toLong()) }
    } else items
    val graph = BoardPage(ordered,
        layers = 3, layer = 1, paper = BoardBackground.DOTS,
        spacing = 24f, name = "三角函数", viewport = Vec(1024f, 720f))
    val brush = Stroke((0..90).map { i ->
        Sample(Vec(90f + 5f * i, 218f - 72f * sin(i * .065f)), .55f, 30f, 8L * i, 4f, -8f, true)
    }, InkStyle(ink, 30f, InkTaper.INK_WASH, wash = InkWash(.55f, 45f, .65f), seed = 417))
    val wash = BoardPage(listOf(brush), name = "水墨", paper = BoardBackground.CREAM, viewport = Vec(640f, 440f))
    return BoardSnapshot(BoardFile(Deck(listOf(graph, wash))), 0L, graph.viewport)
}

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35])
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class PdfWorkspaceTest {
    @Test fun lessonWithTextAboveSomeInkExportsThirteenEditableStrokes() {
        val original = lessonBoard(textBelowInk = false)
        val pdf = ByteArrayOutputStream()
        assertTrue(original.writeDocument(OutputKind.PDF, pdf))
        val data = pdf.toByteArray()
        val text = String(data, Charsets.ISO_8859_1)
        val coverage = listOf(listOf(0, 1, 2, 4, 5, 9, 10, 11, 12, 13, 14, 15), listOf(0))
        val streams = Regex("/InkCanvasData (\\d+) 0 R").findAll(text).toList()
        assertEquals(2, streams.size)
        for ((page, match) in streams.withIndex()) {
            val number = match.groupValues[1]
            val stream = Regex("\\n$number 0 obj\\n.*?/Length (\\d+) >>\\nstream\\n").find(text)!!
            val start = stream.range.last + 1
            val payload = InflaterInputStream(data.inputStream(start, stream.groupValues[1].toInt()))
                .use { it.readBytes() }
            val remaining = PdfInkBinary.decode(PdfPayload(payload))
            val source = original.document.main.pages[page].ordered.filterIsInstance<Stroke>()
            assertEquals(coverage[page].map { source[it].id }, remaining.map { it.id })
        }
    }

    @Test fun readerAttachmentsAreGeneratedInSourcePageCoordinates() {
        val source = lessonBoard()
        val pages = (0 until source.pageCount).associateWith { page -> readerStrokes(source, page) }
        val snapshot = PageInkSnapshot(pages)
        val geometry = JSONArray()
        for (index in pages.keys) {
            val paper = BoardPdfGeometry(source.pageOutputFrame(index)).paper
            geometry.put(JSONObject().put("page", index).put("width", paper.width).put("height", paper.height))
        }
        val folder = System.getProperty("ink.evidence")?.let(::File)
        if (folder != null) check(folder.isDirectory || folder.mkdirs())
        val staged = if (folder == null) File.createTempFile("android-reader-", ".json")
            else File(folder, "android-reader-stamps.json")
        try {
            val progress = mutableListOf<Int>()
            snapshot.writeStampData(geometry, staged) { done, count ->
                assertEquals(2, count)
                progress += done
            }
            assertEquals(listOf(1, 2), progress)
            val rows = JSONArray(staged.readText())
            for (page in pages.keys) {
                val row = rows.getJSONObject(page)
                fun data(key: String) = Base64.getDecoder().decode(row.getString(key))
                val strokes = PdfInkBinary.decode(PdfPayload(data("data"), data("layers"), data("contours")))
                assertEquals(pages.getValue(page).map { it.id }, strokes.map { it.id })
                val displayWidth = geometry.getJSONObject(page).getDouble("width").toFloat() * 4f / 3f
                assertEquals(pages.getValue(page).first().samples.first().pos.x / INK_PAGE_WIDTH,
                    strokes.first().samples.first().pos.x / displayWidth, .0001f)
                assertTrue(row.getJSONArray("alphas").length() > 0)
                val commands = InflaterInputStream(data("appearance").inputStream()).bufferedReader().use { it.readText() }
                assertTrue(commands.startsWith("q 0.75 0 0 -0.75"))
            }
        } finally { if (folder == null) staged.delete() }
    }

    @Test fun organizerRekeysInkAndWritesRotatedEditableAppearances() {
        val source = lessonBoard()
        val snapshot = PageInkSnapshot((0 until source.pageCount).associateWith { page ->
            readerStrokes(source, page)
        })
        val arrangement = PdfArrangement(listOf(PdfSlot(1, 1), PdfSlot(0, 3)))
        assertArrayEquals(intArrayOf(1, 1, 1, 0, 3, 1), arrangement.arguments(snapshot))
        val geometry = JSONArray()
        for ((index, slot) in arrangement.pages.withIndex()) {
            val paper = BoardPdfGeometry(source.pageOutputFrame(slot.source)).paper
            geometry.put(JSONObject().put("page", index).put("width", paper.height).put("height", paper.width))
        }
        val transformed = arrangement.organizedInk(snapshot, geometry)
        val folder = System.getProperty("ink.evidence")?.let(::File)
        if (folder != null) check(folder.isDirectory || folder.mkdirs())
        val staged = if (folder == null) File.createTempFile("android-organized-", ".json")
            else File(folder, "android-organized-stamps.json")
        try {
            transformed.writeStampData(geometry, staged) { _, _ -> }
            val rows = JSONArray(staged.readText())
            for ((index, slot) in arrangement.pages.withIndex()) {
                val row = rows.getJSONObject(index)
                assertEquals(index, row.getInt("page"))
                fun data(key: String) = Base64.getDecoder().decode(row.getString(key))
                val decoded = PdfInkBinary.decode(PdfPayload(data("data"), data("layers"), data("contours")))
                val width = geometry.getJSONObject(index).getDouble("width").toFloat() * 4f / 3f
                val height = geometry.getJSONObject(index).getDouble("height").toFloat() * 4f / 3f
                val original = snapshot.strokes(slot.source, height)
                assertEquals(original.map { it.id }, decoded.map { it.id })
                assertEquals(original.map { it.layer }, decoded.map { it.layer })
                for ((before, after) in original.zip(decoded)) {
                    assertEquals(before.samples.size, after.samples.size)
                    for ((old, point) in before.samples.zip(after.samples)) {
                        assertEquals(if (slot.turns == 1) width - old.pos.y else old.pos.y, point.pos.x, .002f)
                        assertEquals(if (slot.turns == 1) old.pos.x else height - old.pos.x, point.pos.y, .002f)
                        assertEquals(old.width, point.width, .002f)
                        assertEquals(old.pressure, point.pressure, .002f)
                    }
                }
                assertTrue(data("appearance").isNotEmpty())
            }
        } finally { if (folder == null) staged.delete() }
    }

    private fun readerStrokes(source: BoardSnapshot, page: Int): List<Stroke> {
        val geometry = BoardPdfGeometry(source.pageOutputFrame(page))
        val normalize = Affine.scale(INK_PAGE_WIDTH * .75f / geometry.paper.width)
        return source.transformedStrokes(page, geometry.toInk.then(normalize), excluding = emptySet())
    }

    @Test fun actualPdfWriterCanRoundTripBothRecoveredLegacyAppearances() {
        val old = "g01234567012345670123456701234567"
        val marks = listOf(76f, 154f).mapIndexed { index, y ->
            Stroke(listOf(Sample(Vec(33f, y), .25f, 3f, hasPressure = true),
                Sample(Vec(223f, y), .75f, 8f, hasPressure = true)),
                InkStyle(color = if (index == 0) 0xffb32332.toInt() else 0xff0067c0.toInt()),
                layer = index, order = index.toLong(), id = old)
        }
        val size = Vec(288f, 216f)
        fun pdf(strokes: List<Stroke>): ByteArray {
            val page = BoardPage(strokes, layers = 2, viewport = size)
            val source = BoardSnapshot(BoardFile(main = Deck(listOf(page))), 0, size)
            return ByteArrayOutputStream().also { assertFalse(source.writeDocument(OutputKind.PDF, it)) }.toByteArray()
        }
        fun strokes(data: ByteArray): List<Stroke> {
            val raw = data.toString(Charsets.ISO_8859_1)
            val references = Regex("/InkCanvasData (\\d+) 0 R /InkCanvasLayers (\\d+) 0 R").find(raw)!!
            fun stream(index: Int, flate: Boolean): ByteArray {
                val id = references.groupValues[index]
                val record = Regex("\\n$id 0 obj\\n.*?/Length (\\d+) >>\\nstream\\n").find(raw)!!
                val read = data.inputStream(record.range.last + 1, record.groupValues[1].toInt())
                return (if (flate) InflaterInputStream(read) else read).use { it.readBytes() }
            }
            return PdfInkBinary.decode(PdfPayload(stream(1, true), stream(2, false)))
        }
        val original = pdf(marks)
        val decoded = strokes(original)
        assertEquals(1, decoded.map(Stroke::id).toSet().size)
        val repaired = restorePdfStrokeIdentities(0, listOf(decoded))
        val saved = pdf(repaired.current)
        val reopened = strokes(saved)
        assertEquals(repaired.current, reopened)
        assertEquals(listOf(76f, 154f), reopened.map { it.samples.first().pos.y })
        assertEquals(listOf(0, 1), reopened.map(Stroke::layer))
        val folder = System.getProperty("ink.evidence")?.let(::File) ?: return
        check(folder.isDirectory || folder.mkdirs())
        File(folder, "android-legacy-id-collision.pdf").writeBytes(original)
        File(folder, "android-legacy-id-repaired.pdf").writeBytes(saved)
    }

    @Test fun crossingGestureKeepsPerPagePressureAndLayersInAnOrganizedPdfCopy() {
        val layout = PdfReadingLayout(floatArrayOf(700f, 900f), true, false, 36f)
        val input = listOf(Sample(Vec(940f, 170f), .23f, 5f, 25L, 4f, 1f, true),
            Sample(Vec(1160f, 210f), .77f, 9f, 90L, 9f, -2f, true))
        val split = layout.split(0, input)
        val marks = split.associate { it.page to listOf(Stroke(it.samples, InkStyle(), layer = it.page + 1)) }
        val plan = PdfArrangement(listOf(PdfSlot(1, 1), PdfSlot(0)))
        val output = JSONArray()
            .put(JSONObject().put("page", 0).put("width", 675).put("height", 750))
            .put(JSONObject().put("page", 1).put("width", 750).put("height", 525))
        val remapped = plan.organizedInk(PageInkSnapshot(marks), output)
        val staged = File.createTempFile("ink-crossing-", ".json")
        try {
            remapped.writeStampData(output, staged) { _, _ -> }
            val rows = JSONArray(staged.readText())
            assertEquals(2, rows.length())
            for (i in 0..1) {
                val item = rows.getJSONObject(i)
                fun bytes(field: String) = Base64.getDecoder().decode(item.getString(field))
                val read = PdfInkBinary.decode(PdfPayload(bytes("data"), bytes("layers"), bytes("contours"))).single()
                val source = marks.getValue(1 - i).single()
                assertEquals(source.id, read.id)
                assertEquals(source.layer, read.layer)
                assertEquals(source.samples.size, read.samples.size)
                for ((a, b) in source.samples.zip(read.samples)) {
                    assertEquals(a.pressure, b.pressure, .0001f)
                    assertEquals(a.width, b.width, .001f)
                    assertEquals(if (i == 0) 900f - a.pos.y else a.pos.x, b.pos.x, .001f)
                    assertEquals(if (i == 0) a.pos.x else a.pos.y, b.pos.y, .001f)
                    assertTrue(b.hasPressure)
                }
                assertTrue(bytes("appearance").isNotEmpty())
            }
        } finally { staged.delete() }
    }

    @Test fun vectorAppearanceAndEditableStreamsMatchTheOriginalBoard() {
        val board = lessonBoard()
        fun data(kind: OutputKind) = ByteArrayOutputStream().also { board.writeDocument(kind, it) }.toByteArray()
        val pdf = data(OutputKind.PDF)
        val original = data(OutputKind.BOARD)
        val png = data(OutputKind.IMAGE)
        val text = String(pdf, Charsets.ISO_8859_1)
        val stamps = Regex("/Subtype /Stamp .*?/InkCanvasData (\\d+) 0 R (.*?)?/AP << /N (\\d+) 0 R").findAll(text).toList()
        assertEquals(2, stamps.size)
        fun stream(number: String, compressed: Boolean = true): ByteArray {
            val match = Regex("\\n$number 0 obj\\n.*?/Length (\\d+) >>\\nstream\\n").find(text)!!
            val start = match.range.last + 1
            val count = match.groupValues[1].toInt()
            assertEquals(compressed, match.value.contains("/Filter /FlateDecode"))
            if (!compressed) return pdf.copyOfRange(start, start + count)
            return InflaterInputStream(pdf.inputStream(start, count)).use { it.readBytes() }
        }
        for ((index, stamp) in stamps.withIndex()) {
            val item = stamp.groupValues
            val layers = Regex("/InkCanvasLayers (\\d+) 0 R").find(item[2])
            val data = PdfPayload(stream(item[1]), layers?.let { stream(it.groupValues[1], compressed = false) } ?: byteArrayOf())
            val decoded = PdfInkBinary.decode(data)
            val source = board.document.main.pages[index].ordered.filterIsInstance<Stroke>()
            assertEquals(source.map { it.id }, decoded.map { it.id })
            assertEquals(source.map { it.layer }, decoded.map { it.layer })
            assertEquals(source.map { it.samples.size }, decoded.map { it.samples.size })
            val appearance = stream(item[3]).toString(Charsets.US_ASCII)
            assertTrue(appearance.contains("0.75 0 0 -0.75"))
            assertTrue(appearance.contains(" m\n"))
            assertTrue(appearance.contains(" l\n"))
            assertTrue(appearance.contains("f Q\n") || appearance.contains("f* Q\n"))
        }
        val restored = BoardSnapshot.load(original.inputStream())
        assertEquals(2, restored.pageCount)
        assertEquals(3, restored.document.page.layers)
        val image = BitmapFactory.decodeByteArray(png, 0, png.size)
        assertEquals(2560, image.width)
        image.recycle()
        val withInk = restored.exportPageBitmap(0, 1024, 720)
        val withoutInk = restored.exportPageBitmap(0, 1024, 720, false)
        try {
            assertNotEquals(withInk.getPixel(324, 274), withoutInk.getPixel(324, 274))
            val folder = System.getProperty("ink.evidence")?.let(::File) ?: return
            check(folder.isDirectory || folder.mkdirs())
            File(folder, "android.pdf").writeBytes(pdf)
            File(folder, "android.icink").writeBytes(original)
            File(folder, "board-export.png").outputStream().use { withInk.compress(Bitmap.CompressFormat.PNG, 100, it) }
        } finally {
            withInk.recycle()
            withoutInk.recycle()
        }
    }
}
