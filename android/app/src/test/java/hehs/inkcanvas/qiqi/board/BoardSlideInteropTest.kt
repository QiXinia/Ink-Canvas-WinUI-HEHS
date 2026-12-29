package hehs.inkcanvas.qiqi.board

import java.io.File
import java.util.Base64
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
class BoardSlideInteropTest {
    @get:Rule val temp = TemporaryFolder()

    private val fixture by lazy {
        val file = generateSequence(File(".").absoluteFile) { it.parentFile }
            .map { File(it, "shared/mobile/enb-slides.json") }.first(File::isFile)
        JSONObject(file.readText())
    }
    private val viewport get() = fixture.getJSONArray("viewport").dimensions()
    private val slides get() = fixture.getJSONArray("slides").let { pages ->
        List(pages.length()) { i ->
            val entry = pages.getJSONObject(i)
            BoardSlide(entry.getString("id"), entry.getJSONArray("size").dimensions())
        }
    }
    private val png = "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAABytg0kAAAAGUlEQVR4nGP4b8DwX2A+QwODgMH//wxAAAA7/AWchNQhywAAAABJRU5ErkJggg=="

    @Test fun enbNativeEnbKeepsIndependentViewportMarkedPaperOrdinaryPictureAndBlankPage() {
        val file = temp.newFile()
        file.outputStream().use { output ->
            EnbArchiveWriter(output, stored = true).use { archive ->
                archive.entry("Resources/OnlyBitmap.png", Base64.getDecoder().decode(png))
                for ((index, slide) in slides.withIndex()) {
                    val size = slide.size
                    val paper = if (index == 0) "<BackgroundType>ImageBrush</BackgroundType>" +
                        "<Res_BackgroundImage>OnlyBitmap.png</Res_BackgroundImage>" else "<BackgroundValue>#FFFFFFFF</BackgroundValue>"
                    val picture = if (index == 1) "<Packages><Package Type=\"Picture\"><Data>" +
                        "<Res_SourcePath>OnlyBitmap.png</Res_SourcePath><Transform>1,0,0,1,0,0</Transform>" +
                        "<BitmapWidth>${size.x}</BitmapWidth><BitmapHeight>${size.y}</BitmapHeight>" +
                        "</Data></Package></Packages>" else ""
                    val xml = "<Package Type=\"Slide\"><Data><Id>${slide.id}</Id><Width>${size.x}</Width>" +
                        "<Height>${size.y}</Height>$paper</Data>$picture</Package>"
                    archive.entry("Slides/Slide_$index.xml", xml.toByteArray())
                }
            }
        }
        val imported = readEnb(file)
        assertEquals(slides, imported.document.main.pages.map(BoardPage::slide))
        assertTrue(imported.document.main.pages.all { it.viewport == Vec(0f, 0f) })
        val stored = imported.document.copy(main = Deck(imported.document.main.pages.map { it.copy(viewport = viewport) }))
        val native = stored.encode()
        val manifest = JSONObject(BoardArchive.read(native.inputStream()).getValue("board.json").decodeToString())
        assertEquals(4, manifest.getInt("Version"))
        val entries = manifest.getJSONArray("Pages")
        for ((i, slide) in slides.withIndex()) {
            val entry = entries.getJSONObject(i)
            assertEquals(slide.id, entry.getString("SlideId"))
            assertEquals(slide.size, entry.getJSONArray("SlideSize").dimensions())
            assertEquals(viewport, entry.getJSONArray("Viewport").dimensions())
            assertFalse(entry.has("AndroidEnbId"))
        }
        val marker = entries.getJSONObject(0).getJSONArray("Images").getJSONObject(0)
        assertTrue(marker.getBoolean("IsPageBackground"))
        assertFalse(marker.has("AndroidBackground"))
        assertFalse(entries.getJSONObject(1).getJSONArray("Images").getJSONObject(0).has("IsPageBackground"))

        val reopened = BoardSnapshot.load(native.inputStream())
        val pages = reopened.document.main.pages
        assertEquals(slides, pages.map(BoardPage::slide))
        assertTrue(pages.all { it.viewport == viewport })
        assertTrue(checkNotNull(pages.first().pageBackground).locked)
        val picture = pages[1].elements.single() as BoardObject
        assertFalse(picture.locked || picture.isPageBackground)
        val editor = BoardEngine()
        editor.load(reopened.document)
        editor.selectAll()
        assertTrue(editor.selection.isEmpty())
        editor.goTo(1)
        assertTrue(editor.selectPoint(Vec(100f, 100f), 4f))
        assertEquals(setOf(picture.id), editor.selection)
        editor.transformSelection(Affine.translate(Vec(20f, 15f)))
        assertEquals(Affine.translate(Vec(20f, 15f)), (editor.page.elements.single() as BoardObject).transform)
        editor.undo()
        assertEquals(picture, editor.page.elements.single())

        val duplicate = pages.first().duplicate()
        assertEquals(slides[0].size, duplicate.slide?.size)
        assertNotEquals(slides[0].id, duplicate.slide?.id)
        assertNotEquals(pages.first().pageBackground?.id, duplicate.pageBackground?.id)
        assertTrue(checkNotNull(duplicate.pageBackground).locked)
        assertTrue(pages[2].elements.isEmpty())

        val target = temp.newFile()
        target.outputStream().use { reopened.saveEnb(it) }
        val returned = readEnb(target).document.main.pages
        assertEquals(slides, returned.map(BoardPage::slide))
        assertTrue(checkNotNull(returned.first().pageBackground).locked)
        assertFalse((returned[1].elements.single() as BoardObject).isPageBackground)
        assertTrue(returned[2].elements.isEmpty())
    }

    @Test fun acceptsOnlyFirstExplicitAndExactlyAlignedBitmap() {
        val size = slides[0].size
        val bad = listOf<(JSONObject) -> Unit>(
            { it.remove("Left") }, { it.remove("Top") }, { it.put("Left", .01) },
            { it.put("LayerOrder", 1) }, { it.put("LayerOrder", .5) }, { it.remove("LayerOrder") },
            { it.put("Opacity", .95) }, { it.put("Opacity", 1.5) }, { it.put("Opacity", "1") },
            { it.put("Width", size.x + .25f) }, { it.put("ContentType", "image/svg+xml") },
            { it.put("ContentType", JSONObject.NULL) },
            { it.put("Transform", JSONArray(listOf(1, 0, 0, 1, 1, 0))) }, { it.put("Transform", JSONArray()) },
            { it.put("IsPageBackground", "true") }, { it.put("IsPageBackground", false) },
        )
        val all = JSONArray()
        bad.forEachIndexed { index, change -> all.put(bitmap(size, true).put("Name", "Bad $index").apply(change)) }
        all.put(bitmap(size, true).put("Name", "First valid").put("Left", -0.0).put("Top", -0.0)
            .put("Transform", JSONArray(listOf(1.0, -0.0, 0.0, 1.0, -0.0, 0.0))).apply {
                remove("Opacity")
                remove("ContentType")
            })
        all.put(bitmap(size, true).put("Name", "Next valid").put("Transform", JSONObject.NULL))
        val sheet = readPage(modernPage(size, all))
        val background = checkNotNull(sheet.pageBackground)
        assertEquals("First valid", background.name)
        assertEquals(background, sheet.elements.first())
        assertEquals(background, sheet.ordered.first())
        assertTrue(background.locked)
        assertEquals(1, sheet.elements.filterIsInstance<BoardObject>().count(BoardObject::locked))
    }

    @Test fun invalidSizesDoNotLockAndOnlyIdentifiedLegacyEnbPagesMigrate() {
        val size = slides[0].size
        val invalid = fixture.getJSONArray("invalidSizes")
        repeat(invalid.length()) { i ->
            val sheet = readPage(modernPage(size, JSONArray().put(bitmap(size, true)))
                .put("SlideSize", invalid.getJSONArray(i)))
            assertNull(sheet.slide)
            assertFalse((sheet.elements.single() as BoardObject).locked)
        }
        val allowed = fixture.getJSONArray("validSizes")
        repeat(allowed.length()) { i ->
            val candidate = allowed.getJSONArray(i)
            val sheet = readPage(JSONObject().put("SlideSize", candidate)
                .put("Viewport", JSONArray(listOf(viewport.x, viewport.y))))
            val meta = checkNotNull(sheet.slide)
            assertNotNull(enbSlideId(meta.id))
            assertEquals(candidate.dimensions(), meta.size)
            assertEquals(viewport, sheet.viewport)
        }
        val legacyImage = bitmap(size).put("AndroidBackground", true)
        val legacy = JSONObject().put("AndroidEnbId", slides[0].id)
            .put("Viewport", JSONArray(listOf(size.x, size.y))).put("Images", JSONArray().put(legacyImage))
        val migrated = readPage(legacy)
        assertEquals(slides[0], migrated.slide)
        assertTrue(checkNotNull(migrated.pageBackground).locked)
        legacyImage.put("IsPageBackground", false)
        assertFalse((readPage(legacy).elements.single() as BoardObject).locked)
        legacyImage.remove("IsPageBackground")
        legacy.put("SlideSize", JSONArray(listOf(0, 100)))
        assertFalse((readPage(legacy).elements.single() as BoardObject).locked)
        legacy.remove("SlideSize")
        legacy.put("AndroidEnbId", "invalid")
        val unrelated = readPage(legacy)
        assertNull(unrelated.slide)
        assertFalse((unrelated.elements.single() as BoardObject).locked)
    }

    @Test fun exportUsesPaperPlusSixteenUnitsOfOverflowIndependentOfZoom() {
        val size = Vec(100f, 120f)
        val paper = BoardObject(ObjectKind.IMAGE, Box(0f, 0f, 100f, 120f),
            data = Base64.getDecoder().decode(png), locked = true, order = 0, isPageBackground = true)
        val style = InkStyle(width = 4f)
        val inside = Stroke(listOf(Sample(Vec(38f, 41f), width = 4f), Sample(Vec(73f, 52f), width = 4f)), style)
        val outside = Stroke(listOf(Sample(Vec(-25f, 20f), width = 4f), Sample(Vec(8f, 45f), width = 4f)), style)
        val page = BoardPage(listOf(paper, inside), viewport = viewport,
            view = Affine(a = 2f, d = 2f, x = 35f, y = 25f), slide = BoardSlide(slides[0].id, size))
        assertEquals(Box(0f, 0f, 100f, 120f), page.outputFrame(viewport))
        val overflow = page.copy(elements = page.elements + outside)
        assertEquals(Box(-43f, -16f, 116f, 136f), overflow.outputFrame(viewport))
        val naked = page.copy(elements = listOf(outside))
        assertEquals(Box(-43f, 0f, 100f, 120f), naked.outputFrame(viewport))
        fun snapshot(value: BoardPage) = BoardSnapshot(BoardFile(main = Deck(listOf(value))), 0L, viewport)
        val moved = snapshot(overflow)
        val original = snapshot(overflow.copy(view = Affine.IDENTITY))
        assertEquals(original.pageRatio(0), moved.pageRatio(0), 0f)
        val expected = original.transformedStrokes(0, 636f, 608f)
        val actual = moved.transformedStrokes(0, 636f, 608f)
        assertEquals(expected, actual)
        assertTrue(actual.flatMap(Stroke::samples).all { it.pos.x in 0f..636f && it.pos.y in 0f..608f })
    }

    private fun bitmap(size: Vec, marked: Boolean? = null): JSONObject =
        JSONObject().put("Left", 0).put("Top", 0).put("Width", size.x).put("Height", size.y)
            .put("LayerOrder", 0).put("Opacity", 1).put("ContentType", "image/png").put("Data", png)
            .apply { marked?.let { put("IsPageBackground", it) } }

    private fun modernPage(size: Vec, images: JSONArray): JSONObject =
        JSONObject().put("SlideId", slides[0].id).put("SlideSize", JSONArray(listOf(size.x, size.y)))
            .put("Viewport", JSONArray(listOf(viewport.x, viewport.y))).put("Images", images)

    private fun readPage(data: JSONObject) = BoardCodec.readManifest(JSONObject().put("Version", 4)
        .put("Format", "inkcanvas-board").put("Pages", JSONArray().put(data))).page

    private fun JSONArray.dimensions() = Vec(getDouble(0).toFloat(), getDouble(1).toFloat())
}
