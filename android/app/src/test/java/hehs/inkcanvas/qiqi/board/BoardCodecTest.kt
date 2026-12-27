package hehs.inkcanvas.qiqi.board

import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.io.File
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test

internal fun BoardFile.encode(): ByteArray = ByteArrayOutputStream().also { BoardCodec.write(this, it) }.toByteArray()
internal fun ByteArray.board() = BoardCodec.read(ByteArrayInputStream(this))

class BoardCodecTest {
    private val ink = Stroke(
        listOf(Sample(Vec(1f, 2f), .15f, 2f, 0, 11f, -7f, true),
            Sample(Vec(3f, 7f), .85f, 6f, 22, 0f, 90f, true)),
        InkStyle(color = 0xff12bcfe.toInt(), width = 9f, taper = InkTaper.INK_WASH,
            elliptical = true, nibRotation = .4f, wash = InkWash(.21f, -34f, .6f), seed = -71),
        layer = 2, order = 12L, frame = ObjectFrame(Box(0f, 0f, 10f, 12f), Affine(x = 4f))
    )
    private val image = BoardObject(ObjectKind.IMAGE, Box(10f, 20f, 42f, 92f),
        transform = Affine(0f, 1f, -1f, 0f, 33f, 91f), data = byteArrayOf(3, 4, 5),
        name = "image.png", opacity = .42f, locked = true, metadata = "rotate=0")
    private val movie = BoardObject(ObjectKind.VIDEO, Box(1f, 1f, 30f, 40f),
        data = byteArrayOf(6, 7, 8), poster = byteArrayOf(9, 10), contentType = "video/mp4")
    private val main = BoardPage(listOf(ink, image, movie), layers = 5, layer = 2, paper = BoardBackground.CREAM,
        name = "钢笔", viewport = Vec(1280f, 720f), view = Affine(x = 21f, y = 31f))
    private val file = BoardFile(
        Deck(listOf(main, BoardPage(paper = BoardBackground.DOTS)), 1),
        Deck(listOf(BoardPage(), main), 1), true,
        mapOf("archive.json" to """{"Title":"白板","PageCount":1}""".toByteArray(),
            "extensions/demo.bin" to byteArrayOf(12, 13))
    )

    @Test fun archivesPreserveSideBoardEmptyLayersViewsAndMedia() {
        val data = file.encode()
        val entries = BoardArchive.read(data.inputStream())
        assertEquals(3, entries.keys.count { it.startsWith("media/") })
        val result = data.board()
        assertEquals(1, result.main.index)
        assertEquals(1, result.side!!.index)
        assertTrue(result.inSide)
        assertEquals(BoardBackground.DOTS, result.main.current.paper)
        assertEquals(main.copy(elements = emptyList()), result.page.copy(elements = emptyList()))
        assertEquals(ink, result.page.elements[0])
        val img = result.page.elements[1] as BoardObject
        assertEquals(image.copy(data = null), img.copy(data = null))
        assertArrayEquals(image.data, img.data)
        assertSame(img.data, (result.main.pages[0].elements[1] as BoardObject).data)
        val video = result.page.elements[2] as BoardObject
        assertArrayEquals(movie.data, video.data)
        assertArrayEquals(movie.poster, video.poster)
        assertArrayEquals(byteArrayOf(12, 13), result.extensions["extensions/demo.bin"])
        val archive = JSONObject(result.extensions.getValue("archive.json").decodeToString())
        assertEquals("白板", archive.getString("Title"))
        assertEquals(2, archive.getInt("PageCount"))
    }

    @Test fun textAndFormulaSourcesRemainEditableAndKeepExtraAttributes() {
        val formula = BoardObject(ObjectKind.FORMULA, Box(2f, 5f, 202f, 65f), text = "x^2+1",
            color = 0xffcc7700.toInt(), textSize = 27f, attributes = """{"Source":"lesson"}""")
        val text = BoardObject(ObjectKind.TEXT, Box(2f, 120f, 280f, 300f),
            text = "七律\n二〇二六", attributes = """{"Title":"题目","Author":"老师"}""")
        val page = BoardPage(listOf(formula, text))
        val saved = BoardFile(Deck(listOf(page))).encode().board().page
        val objects = saved.elements.filterIsInstance<BoardObject>()
        val f = objects.single { it.kind == ObjectKind.FORMULA }
        val t = objects.single { it.kind == ObjectKind.TEXT }
        assertEquals(formula.text, f.text)
        assertEquals(formula.color, f.color)
        assertEquals("lesson", JSONObject(f.attributes!!).getString("Source"))
        assertEquals(text.text, t.text)
        assertEquals("老师", JSONObject(t.attributes!!).getString("Author"))
    }

    @Test fun portableStrokesOmitLocalIdentityAndKeepDeviceSamples() {
        val json = StrokeJson.write(ink, portable = true)
        for (name in listOf("Id", "InkLayerIndex", "ShapeSource", "ObjectFrame", "LayerOrder")) {
            assertFalse(name, json.has(name))
        }
        val stroke = StrokeJson.read(json)
        assertEquals(ink.samples, stroke.samples)
        assertEquals(ink.style, stroke.style)
        assertNotEquals(ink.id, stroke.id)
        assertEquals(0, stroke.layer)
    }

    @Test fun rejectsBrokenZipMalformedAndAmbiguousReferences() {
        val bytes = file.encode()
        assertThrows(Exception::class.java) { bytes.copyOf(bytes.size - 7).board() }
        val entries = BoardArchive.read(bytes.inputStream()).toMutableMap()
        val manifest = JSONObject(entries.getValue("board.json").decodeToString())
        val blobs = manifest.getJSONArray("Blobs")
        blobs.put(blobs.getJSONObject(0))
        entries["board.json"] = manifest.toString().toByteArray()
        assertThrows(Exception::class.java) { zip(entries).board() }
        entries.remove("media/android-0.bin")
        assertThrows(Exception::class.java) { zip(entries).board() }
        assertThrows(Exception::class.java) { zip(mapOf("../board.json" to byteArrayOf(0))).board() }
        assertThrows(Exception::class.java) { ("[".repeat(80) + "]".repeat(80)).toByteArray().board() }
        assertThrows(Exception::class.java) { """{"Format":"inkcanvas-board","Version":8,"Pages":[{}]}""".toByteArray().board() }
    }

    @Test fun loadsSharedBoardAndStandaloneStrokeFixtures() {
        for (suite in listOf("board-roundtrip", "icink-roundtrip")) {
            val cases = JSONObject(File(projectRoot(), "parity/vectors/" + suite + ".json").readText())
                .getJSONArray("cases")
            for (i in 0 until cases.length()) {
                val vector = cases.getJSONObject(i)
                val bytes = vector.getJSONArray("input").getString(0).toByteArray()
                if (vector.optBoolean("expectError")) {
                    assertThrows(Exception::class.java) { bytes.board() }
                    continue
                }
                val original = bytes.board()
                val result = original.encode().board()
                assertEquals(original.page.elements.filterIsInstance<Stroke>(), result.page.elements.filterIsInstance<Stroke>())
                when (vector.getString("id")) {
                    "board-full" -> {
                        assertEquals(3, result.page.elements.size)
                        assertEquals(140, (result.page.elements[0] as Stroke).style.highlighterAlpha)
                    }
                    "board-video-only-defaults" -> {
                        assertEquals(BoardBackground.GRID, result.page.paper)
                        assertEquals(Box(5f, 6f, 365f, 246f), result.page.elements.single().bounds)
                    }
                    "board-empty-pages" -> {
                        assertEquals(1, result.main.pages.size)
                        assertEquals(BoardBackground.WHITE, result.page.paper)
                        assertEquals(40f, result.page.spacing, 0f)
                    }
                    "icink-legacy-fields" -> {
                        val stroke = result.page.elements.single() as Stroke
                        assertEquals(96, stroke.style.highlighterAlpha)
                        assertEquals(0L, stroke.samples[0].time)
                    }
                }
            }
        }
    }

    private fun zip(entries: Map<String, ByteArray>): ByteArray = ByteArrayOutputStream().also { out ->
        ZipOutputStream(out).use { zip ->
            for ((name, data) in entries) {
                zip.putNextEntry(ZipEntry(name))
                zip.write(data)
                zip.closeEntry()
            }
        }
    }.toByteArray()
}
