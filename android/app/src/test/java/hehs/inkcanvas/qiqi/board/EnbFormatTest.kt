package hehs.inkcanvas.qiqi.board

import hehs.inkcanvas.qiqi.DocumentRoute
import java.io.File
import java.util.Base64
import java.util.zip.ZipEntry
import java.util.zip.ZipFile
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35])
class EnbFormatTest {
    @get:Rule val files = TemporaryFolder()

    private val fixture by lazy {
        val file = generateSequence(File(".").absoluteFile) { it.parentFile }
            .map { File(it, "shared/mobile/ink-reference-enb.json") }.first(File::isFile)
        JSONObject(file.readText())
    }

    @Test fun windowsPackageReadsFromStoredAndDeflatedZip() {
        for (stored in listOf(true, false)) {
            val target = archive(fixture.getJSONArray("packageEntries").objects().associate { entry ->
                val encoding = entry.getString("encoding")
                val text = entry.getString("data")
                entry.getString("path") to if (encoding == "base64") Base64.getDecoder().decode(text) else text.toByteArray()
            }, stored)
            val result = readEnb(target)
            checkExpectedPages(result)
            assertEquals(listOf(Vec(1920f, 1080f), Vec(1920f, 1080f)), result.document.main.pages.map { it.slide?.size })
            assertTrue(result.document.main.pages.all { it.viewport == Vec(0f, 0f) })
        }
    }

    @Test fun editedBoardRoundTripsWithStrokeMetadataAndAffineBitmaps() {
        val original = BoardSnapshot(BoardFile(main = Deck(fixture.getJSONArray("input").objects().mapIndexed { index, page ->
            val strokes = page.getJSONArray("strokes").objects().map { value ->
                val style = InkStyle(value.getLong("color").toInt(), width = value.getDouble("baseWidth").toFloat(),
                    taper = InkTaper.NONE, highlighter = value.getBoolean("isHighlighter"),
                    highlighterAlpha = value.getInt("highlighterAlpha"))
                Stroke(value.getJSONArray("points").let { points ->
                    List(points.length()) { sampleIndex ->
                        val row = points.getJSONArray(sampleIndex)
                        Sample(Vec(row.float(0), row.float(1)), row.float(2), row.float(3), row.getLong(4),
                            row.float(6), row.float(7), row.getBoolean(5))
                    }
                }, style, layer = value.getInt("layer"), order = value.getLong("layerOrder"))
            }
            val images = page.getJSONArray("images").objects().map { value ->
                val rect = value.getJSONArray("box")
                val box = Box(rect.float(0), rect.float(1), rect.float(0) + rect.float(2), rect.float(1) + rect.float(3))
                BoardObject(ObjectKind.IMAGE, box, value.optJSONArray("transform")?.affine() ?: Affine.IDENTITY,
                    data = Base64.getDecoder().decode(value.getString("data")), contentType = value.getString("contentType"),
                    name = value.getString("name"), order = value.getLong("layerOrder"))
            }
            val size = if (index == 0) Vec(384f, 624f) else Vec(1920f, 1080f)
            BoardPage(strokes + images, viewport = Vec(820f, 1180f),
                paper = BoardBackground.parse(page.getString("background"), BoardBackground.WHITE),
                slide = BoardSlide(page.getString("id"), size))
        })), 0L, Vec(1280f, 720f))
        assertTrue(original.enbHasUnsupportedContent())
        for (stored in listOf(true, false)) {
            val target = files.newFile()
            target.outputStream().use { original.saveEnb(it, stored) }
            ZipFile(target).use { zip ->
                val slide = zip.getEntry("Slides/Slide_0.xml")
                assertEquals(if (stored) ZipEntry.STORED else ZipEntry.DEFLATED, slide.method)
                assertEquals(1, zip.entries().asSequence().count { it.name.startsWith("Resources/") })
            }
            val initial = readEnb(target)
            checkExpectedPages(initial)
            assertEquals(Vec(384f, 624f), initial.document.page.slide?.size)
            assertFalse(initial.enbHasUnsupportedContent())
            val engine = BoardEngine()
            engine.load(initial.document)
            val baseline = engine.page.elements
            val added = Stroke(listOf(Sample(Vec(24f, 118f), .1f, 8f, hasPressure = true),
                Sample(Vec(98f, 128f), .9f, 8f, time = 1L, hasPressure = true)),
                InkStyle(0xff1c85a0.toInt(), width = 8f, taper = InkTaper.NONE))
            assertTrue(engine.append(added))
            engine.undo()
            assertEquals(baseline, engine.page.elements)
            engine.redo()
            assertEquals(baseline.size + 1, engine.page.elements.size)
            val updated = BoardSnapshot(engine.file, engine.revision, Vec(1280f, 720f))
            val output = files.newFile()
            output.outputStream().use { updated.saveEnb(it, stored) }
            val reopened = readEnb(output)
            assertEquals(initial.document.main.pages.map { it.slide }, reopened.document.main.pages.map { it.slide })
            val written = reopened.document.page.elements.filterIsInstance<Stroke>().last()
            assertEquals(added.samples, written.samples)
            assertEquals(added.style.displayColor, written.style.displayColor)
            assertEquals(8f, written.style.width, 0f)
            assertEquals(2, reopened.document.page.elements.count { it is BoardObject })
            assertEquals(reopened.document.page.slide, reopened.document.encode().board().page.slide)
            assertNotEquals(reopened.document.page.slide?.id, reopened.document.page.duplicate().slide?.id)
        }
    }

    @Test fun slideOrderUsesNumericIndexAndKeepsSourceDimensions() {
        val target = archive(linkedMapOf("Slides/Slide_12.xml" to slide("620", "940"),
            "Slides/Slide_2.xml" to slide("1580", "840"), "Slides/Slide_0.xml" to slide("600", "550")), false)
        val result = readEnb(target)
        assertEquals(listOf(Vec(600f, 550f), Vec(1580f, 840f), Vec(620f, 940f)), result.document.main.pages.map { it.slide?.size })
        assertEquals(3, result.document.main.pages.map { it.slide?.id }.distinct().size)
    }

    @Test fun supportsNativeCompoundGeometryAndEditableImageBackground() {
        val png = Base64.getDecoder().decode(fixture.getJSONArray("input").getJSONObject(0)
            .getJSONArray("images").getJSONObject(0).getString("data"))
        val slide = """
            <Package Type="Slide"><Data>
              <Width>600</Width><Height>430</Height><BackgroundType>ImageBrush</BackgroundType>
              <Res_BackgroundImage>resources/Picture.PNG</Res_BackgroundImage>
            </Data><Packages>
              <Package Type="Arrow"><Data><Points>15,35;80,35;</Points><Thickness>4</Thickness></Data></Package>
              <Package Type="Ellipse"><Data><StartPoint>20,20</StartPoint><EndPoint>60,70</EndPoint>
                <Transform>1,0,0,1,11,20</Transform></Data></Package>
            </Packages></Package>
        """.trimIndent().toByteArray()
        val original = readEnb(archive(mapOf("Slides/Slide_0.xml" to slide, "Resources/Picture.PNG" to png), true))
        val elements = original.document.page.elements
        val picture = elements.first() as BoardObject
        assertArrayEquals(png, picture.data)
        assertTrue(picture.locked)
        assertEquals(Box(0f, 0f, 600f, 430f), picture.bounds)
        val strokes = elements.filterIsInstance<Stroke>()
        assertEquals(3, strokes.size)
        assertTrue(strokes.all(Stroke::shape))
        assertEquals(strokes[0].group, strokes[1].group)
        assertNotEquals(strokes[1].group, strokes[2].group)
        assertEquals(strokes[2].samples.first().pos, strokes[2].samples.last().pos)
        val saved = files.newFile()
        saved.outputStream().use { original.saveEnb(it) }
        assertTrue((readEnb(saved).document.page.elements.first() as BoardObject).locked)
    }

    @Test fun rejectsAmbiguousPathsXmlDeclarationsTruncationAndPageOverflow() {
        val validSlide = slide("1920", "1080")
        val variants = listOf(
            mapOf("Slides/Slide_0.xml" to validSlide, "slides/SLIDE_0.xml" to validSlide),
            mapOf("Slides/Slide_0.xml" to validSlide, "Slides/Slide_00.xml" to validSlide),
            mapOf("Slides/Slide_0.xml" to validSlide, "Resources/../image.png" to byteArrayOf(1)),
            mapOf("Slides/Slide_0.xml" to ("<!DOCTYPE Package [<!ENTITY extra 'oops'>]>" +
                "<Package Type=\"Slide\"><Data><Width>&extra;</Width></Data></Package>").toByteArray()),
            (0..MAX_PAGES).associate { "Slides/Slide_$it.xml" to validSlide },
        )
        for (entries in variants) assertThrows(Exception::class.java) { readEnb(archive(entries, false)) }
        val data = archive(mapOf("Slides/Slide_0.xml" to validSlide), true).readBytes()
        val incomplete = files.newFile().apply { writeBytes(data.copyOf(data.size - 18)) }
        assertThrows(Exception::class.java) { readEnb(incomplete) }
        val corrupt = data.clone().apply {
            val localHeaderLength = 30 + "Slides/Slide_0.xml".length
            this[localHeaderLength + validSlide.size / 2] = (this[localHeaderLength + validSlide.size / 2].toInt() xor 1).toByte()
        }
        assertThrows(Exception::class.java) { readEnb(files.newFile().apply { writeBytes(corrupt) }) }
    }

    @Test fun enbIsRoutedByFilenameOrExplicitMime() {
        assertEquals(DocumentRoute.ENB, DocumentRoute.choose("Whiteboard.ENB", "application/zip"))
        assertEquals(DocumentRoute.ENB, DocumentRoute.choose("opaque", ENB_MIME))
        assertEquals(DocumentRoute.ENB, DocumentRoute.choose("opaque", "application/x-enb"))
        assertEquals(DocumentRoute.BOARD, DocumentRoute.choose("ordinary.icink", ENB_MIME))
        assertEquals(DocumentRoute.BOARD, DocumentRoute.choose("opaque", "application/zip"))
    }

    private fun checkExpectedPages(snapshot: BoardSnapshot) {
        val expected = fixture.getJSONArray("expected").objects()
        assertEquals(expected.size, snapshot.pageCount)
        for ((page, target) in snapshot.document.main.pages.zip(expected)) {
            assertEquals(target.getString("id"), page.slide?.id)
            assertEquals(target.getString("background"), page.paper.wireName)
            assertEquals(target.getInt("layerCount"), page.layers)
            val strokes = page.elements.filterIsInstance<Stroke>()
            val expectedStrokes = target.getJSONArray("strokes").objects()
            assertEquals(expectedStrokes.size, strokes.size)
            for ((actual, ink) in strokes.zip(expectedStrokes)) {
                assertEquals(ink.getLong("color").toInt(), actual.style.color)
                assertEquals(ink.getDouble("baseWidth").toFloat(), actual.style.width, 0f)
                assertEquals(ink.getBoolean("isHighlighter"), actual.style.highlighter)
                assertEquals(ink.getInt("highlighterAlpha"), actual.style.highlighterAlpha)
                assertEquals(ink.getLong("layerOrder"), actual.order)
                val samples = ink.getJSONArray("points")
                assertEquals(samples.length(), actual.samples.size)
                for ((index, point) in actual.samples.withIndex()) {
                    val row = samples.getJSONArray(index)
                    assertEquals(Sample(Vec(row.float(0), row.float(1)), row.float(2), row.float(3), row.getLong(4),
                        row.float(6), row.float(7), row.getBoolean(5)), point)
                }
            }
            val images = page.elements.filterIsInstance<BoardObject>()
            val expectedImages = target.getJSONArray("images").objects()
            assertEquals(expectedImages.size, images.size)
            for ((actual, image) in images.zip(expectedImages)) {
                val rect = image.getJSONArray("box")
                assertEquals(Box(rect.float(0), rect.float(1), rect.float(2), rect.float(3)), actual.rect)
                assertEquals(image.getJSONArray("transform").affine(), actual.transform)
                assertEquals(image.getLong("layerOrder"), actual.order)
                assertEquals(image.getString("contentType"), actual.contentType)
                assertArrayEquals(Base64.getDecoder().decode(image.getString("data")), actual.data)
            }
            assertEquals(strokes.size + images.size, page.elements.map(Element::order).distinct().size)
        }
    }

    private fun archive(entries: Map<String, ByteArray>, stored: Boolean): File = files.newFile().apply {
        outputStream().use { output ->
            EnbArchiveWriter(output, stored).use { zip ->
                for ((name, data) in entries) zip.entry(name, data)
            }
        }
    }

    private fun slide(width: String, height: String) = ("<Package Type=\"Slide\"><Data>" +
        "<Width>$width</Width><Height>$height</Height><BackgroundValue>#FFFFFFFF</BackgroundValue></Data></Package>").toByteArray()

    private fun JSONArray.objects() = List(length()) { getJSONObject(it) }
    private fun JSONArray.float(index: Int) = getDouble(index).toFloat()
    private fun JSONArray.affine() = Affine(float(0), float(1), float(2), float(3), float(4), float(5))
}
