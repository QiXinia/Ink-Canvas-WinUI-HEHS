package hehs.inkcanvas.qiqi.features

import java.io.File
import java.util.Base64
import hehs.inkcanvas.qiqi.board.*
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test

class UInkFilesTest {
    private val stroke = Stroke(listOf(Sample(Vec(10f, 20f), width = 4f)), InkStyle(width = 4f), layer = 2)
    private val image = BoardObject(ObjectKind.IMAGE, Box(5f, 10f, 120f, 55f),
        data = byteArrayOf(1, 2, 3, 4), transform = Affine(0f, 1f, -1f, 0f, 75f, 32f), opacity = .4f)
    private val source = BoardFile(Deck(listOf(BoardPage(listOf(stroke, image), layers = 4))))
    private fun snapshot(file: BoardFile) = BoardSnapshot(file, 1L, Vec(640f, 480f))

    private class Fake(private val handler: (String, List<Any>) -> Any) : OfficeTransport {
        override fun call(method: String, vararg args: Any) = error("Unexpected direct renderer call")
        override fun request(method: String, vararg args: Any, maxChars: Int): Any {
            require(maxChars in 1..(132 * 1024 * 1024))
            return handler(method, args.toList())
        }
    }

    @Test fun asksOnlyForTheDedicatedMissingCompanionError() {
        val root = generateSequence(File("").absoluteFile) { it.parentFile }
            .first { File(it, "parity/vectors").isDirectory }
        val source = File(root, "harmony/entry/src/main/resources/rawfile/courseware/uink.js").readText()
        val request = Regex("if \\(\\!resources\\) throw new Error\\('([^']+)'\\)").find(source)
        assertNotNull(request)
        val message = request!!.groupValues[1]
        assertTrue(OfficeRoute.requiresUInkImages("error:" + message))
        assertFalse(OfficeRoute.requiresUInkImages("error:UInk 文件头无效"))
        assertFalse(OfficeRoute.requiresUInkImages("error:" + message + "!"))
        assertFalse(OfficeRoute.requiresUInkImages("ok"))
    }

    @Test fun companionIsStagedFirstAndTheResultKeepsEmptyLayersAndPictureMatrix() {
        val log = mutableListOf<String>()
        val transport = Fake { method, args ->
            log += method
            if (method == "stageUinkResources") true else {
                assertEquals(listOf(true), args)
                BoardCodec.exchangeManifest(source)
            }
        }
        val result = UInkSession(transport).read({ log += "document" }, { log += "images" })
        assertEquals(listOf("images", "stageUinkResources", "document", "readUink"), log)
        assertEquals(4, result.document.page.layers)
        val imported = result.document.page.elements.filterIsInstance<BoardObject>().single()
        assertEquals(image.transform, imported.transform)
        assertEquals(image.opacity, imported.opacity, .0001f)
        assertArrayEquals(image.data, imported.data)
    }

    @Test fun missingOrInvalidCompanionsDoNotPublishAPartialDocument() {
        val missing = Fake { _, args -> assertEquals(listOf(false), args); throw UInkResourceRequired() }
        assertThrows(UInkResourceRequired::class.java) { UInkSession(missing).read({}) }
        var sent = false
        val failed = Fake { _, _ -> false }
        assertThrows(IllegalStateException::class.java) { UInkSession(failed).read({ sent = true }, {}) }
        assertFalse(sent)
    }

    @Test fun writingUsesInlineBytesAndRequiresTheMatchingOutputPair() {
        val files = Fake { method, _ ->
            assertEquals("writeUink", method)
            JSONArray().put("AQID").put("BAUG")
        }
        val result = UInkSession(files).write(snapshot(source)) { data ->
            val value = JSONObject(data.decodeToString()).getJSONArray("Pages").getJSONObject(0)
                .getJSONArray("Images").getJSONObject(0)
            assertArrayEquals(image.data, Base64.getDecoder().decode(value.getString("Data")))
        }
        assertArrayEquals(byteArrayOf(1, 2, 3), result.document)
        assertArrayEquals(byteArrayOf(4, 5, 6), result.images)
        val noResources = UInkSession(Fake { _, _ -> JSONArray().put("AQID").put("") })
        assertThrows(IllegalArgumentException::class.java) { noResources.write(snapshot(source)) {} }
        val plain = BoardFile(Deck(listOf(BoardPage(listOf(stroke), layers = 4))))
        assertNull(noResources.write(snapshot(plain)) {}.images)
    }

    @Test fun rejectsLossyNativeObjectsAndSideBoardBeforeSendingAnything() {
        val renderer = UInkSession(Fake { _, _ -> error("Unsupported board sent to renderer") })
        val side = source.copy(side = source.main)
        val text = BoardFile(Deck(listOf(BoardPage(listOf(image.copy(kind = ObjectKind.TEXT, text = "hello"))))))
        for (doc in listOf(side, text)) {
            assertThrows(UInkUnsupported::class.java) { renderer.write(snapshot(doc)) { fail() } }
        }
    }

    @Test fun matchingCompanionsRespectCaseOnWriteAndSafDirectoryWhenAvailable() {
        assertTrue(UInkSession.matches("课堂.uink", "课堂.UINK.extra", writing = false))
        assertFalse(UInkSession.matches("课堂.uink", "课堂.UINK.extra", writing = true))
        assertFalse(UInkSession.matches("课堂.uink", "课堂.uink (1).extra", writing = true))
        assertFalse(UInkSession.matches("课堂.txt", "课堂.txt.extra", writing = false))
        assertTrue(UInkSession.sameLocation("a", "a", "primary:notes/x", "primary:notes/y"))
        assertFalse(UInkSession.sameLocation("a", "a", "primary:notes/x", "primary:other/y"))
        assertFalse(UInkSession.sameLocation("a", "b", "111", "112"))
        assertFalse(UInkSession.sameLocation("a", "a", "111", "111"))
        assertTrue(UInkSession.sameLocation("a", "a", "111", "112"))
    }
}
