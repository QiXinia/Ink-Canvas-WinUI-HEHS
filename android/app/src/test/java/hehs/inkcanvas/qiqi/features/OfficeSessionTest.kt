package hehs.inkcanvas.qiqi.features

import org.json.JSONArray
import org.junit.Assert.*
import org.junit.Test
import java.io.IOException
import java.util.Base64

class OfficeSessionTest {
    private class Fake : OfficeTransport {
        var total = 3
        var fail = -1
        val calls = mutableListOf<String>()
        var args: List<Any> = emptyList()
        private fun frame(index: Int, stage: Int = 0): JSONArray {
            if (index == fail) throw IOException("render error")
            val data = byteArrayOf(-1, -40, -1, index.toByte(), minOf(4, stage).toByte())
            return JSONArray(listOf(Base64.getEncoder().encodeToString(data), "Notes $index", "", "", 0, 4, emptyList<Any>()))
        }
        override fun call(method: String, vararg args: Any): Any {
            calls += method
            return true
        }
        override fun request(method: String, vararg args: Any, maxChars: Int): Any {
            calls += method
            this.args = args.toList()
            return when (method) {
                "open" -> JSONArray().put(total).put(0).put(frame(0))
                "page" -> frame(args.first() as Int, args[1] as Int)
                "findText" -> JSONArray().put(JSONArray().put(args[1]).put("Read Aloud"))
                "textPage" -> JSONArray(listOf("Read", "Aloud"))
                "paragraphs" -> JSONArray().put(1).put(JSONArray(listOf("原文")))
                "replaceParagraph" -> JSONArray().put(total + 1).put(args.last()).put(frame(1))
                "wordFile" -> "UEsDBA=="
                else -> error(method)
            }
        }
    }

    @Test fun legacyOpenCommitsOnlyAfterDecodingAndInvalidReplacementKeepsCurrentDocument() {
        val fake = Fake()
        val session = OfficeSession(fake)
        val source = session.open("doc")
        assertEquals("Notes 0", source.page.notes)
        assertEquals(3, source.count)
        assertEquals(listOf("open", "commit"), fake.calls)
        fake.total = 1001
        assertThrows(IllegalArgumentException::class.java) { session.open("pptx") }
        assertEquals("discard", fake.calls.last())
        assertEquals("Read\nAloud", session.text(2))
        assertThrows(IllegalArgumentException::class.java) { session.page(3) }
    }

    @Test fun thumbnailRequestsFullyRevealedScaledPagesAndSearchVisitsEveryBatch() {
        val fake = Fake()
        val session = OfficeSession(fake)
        fake.total = 35
        session.open("pptx")
        session.thumbnail(4, 320)
        assertEquals(listOf(4, Int.MAX_VALUE, 320), fake.args)
        assertThrows(IllegalArgumentException::class.java) { session.thumbnail(35, 320) }
        assertThrows(IllegalArgumentException::class.java) { session.thumbnail(4, 8000) }
        val steps = mutableListOf<Int>()
        val pages = session.search("Aloud") { steps.add(it) }.map { it.page }
        assertEquals(listOf(0, 16, 32), pages)
        assertEquals(listOf(16, 32, 35), steps)
        assertEquals(listOf("Aloud", 32, 3), fake.args)
        assertThrows(IllegalArgumentException::class.java) { session.search(" ") {} }
    }

    @Test fun invalidFirstBitmapDoesNotCommitOrReplaceThePreviousPageCount() {
        val transport = Fake()
        val session = OfficeSession(transport)
        session.open("doc")
        transport.total = 7
        assertThrows(IOException::class.java) {
            session.open("ppt") { candidate ->
                assertEquals(7, candidate.count)
                assertEquals(3, session.pageCount)
                assertEquals("open", transport.calls.last())
                throw IOException("Bitmap decode rejected the preview")
            }
        }
        assertEquals(listOf("open", "commit", "open", "discard"), transport.calls)
        assertEquals(3, session.pageCount)
        assertEquals("Notes 2", session.page(2).page.notes)
    }

    @Test fun pageImportPreservesOrderAndRequestsAllAnimationSteps() {
        val session = OfficeSession(Fake())
        session.open("pps")
        val progress = mutableListOf<Int>()
        val pages = session.images(listOf(2, 0, 1), 3, 15) { progress += it }
        assertEquals(listOf(1, 2, 3), progress)
        assertEquals(listOf(2, 0, 1), pages.map { it[3].toInt() })
        assertTrue(pages.all { it[4] == 4.toByte() })
    }

    @Test fun capacityByteBudgetAndRenderErrorsAbortWithoutReturningPartialData() {
        val fake = Fake()
        val session = OfficeSession(fake)
        session.open("ppt")
        val list = listOf(0, 1, 2)
        assertThrows(IllegalArgumentException::class.java) { session.images(list, 2, 15) {} }
        assertFalse(fake.calls.contains("page"))
        assertThrows(OfficeSizeException::class.java) { session.images(list, 3, 14) {} }
        fake.fail = 1
        assertThrows(IOException::class.java) { session.images(list, 3, 15) {} }
    }

    @Test fun paragraphUpdatesUseVerbatimDataAndCanChangePageCountBeforeSave() {
        val fake = Fake()
        val session = OfficeSession(fake)
        session.open("docx")
        assertEquals(Paragraphs(1, listOf("原文")), session.paragraphs(0))
        val text = "修改后的课题 <A&B> mixed 'quotes' 💡"
        val updated = session.replaceParagraph(0, text, 1)
        assertEquals(listOf(0, text, 1), fake.args)
        assertEquals(4, updated.count)
        assertEquals(3, session.page(3).index)
        assertArrayEquals(byteArrayOf(80, 75, 3, 4), session.wordFile())
        assertThrows(IllegalArgumentException::class.java) { session.replaceParagraph(0, "bad\nvalue", 1) }
    }
}
