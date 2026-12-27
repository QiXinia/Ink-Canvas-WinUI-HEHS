package hehs.inkcanvas.qiqi.features

import org.json.JSONArray
import org.junit.Assert.*
import org.junit.Test
import java.util.Base64

class PresentationTest {
    private class Transport(val media: JSONArray, var result: String = "") : OfficeTransport {
        val calls = mutableListOf<Pair<String, List<Any>>>()
        override fun call(method: String, vararg args: Any): Any {
            calls += method to args.toList()
            return when (method) {
                "media" -> 7
                "status" -> "ok"
                "take" -> result.drop(args[1] as Int).take(args[2] as Int)
                else -> true
            }
        }

        override fun request(method: String, vararg args: Any, maxChars: Int): Any {
            val frame = JSONArray().put("/9j/AA==").put("Note").put("push").put("u").put(900).put(2).put(media)
            return when (method) {
                "open" -> JSONArray().put(2).put(0).put(frame)
                "page" -> frame
                else -> error(method)
            }
        }
    }

    private fun clip(label: String, ext: String, audio: Boolean) = JSONArray().put(label).put(ext).put(audio)
    private fun payload(data: ByteArray) = "\"" + Base64.getEncoder().encodeToString(data) + "\""

    @Test fun animationPrecedesAdvanceAndRemainsAvailableOnFinalSlide() {
        val session = OfficeSession(Transport(JSONArray()))
        val start = session.open("ppt")
        assertEquals(SlideTarget(0, 1), start.advance(0))
        assertEquals(SlideTarget(0, 2), start.advance(1))
        assertEquals(SlideTarget(1, 0), start.advance(2))
        assertEquals(SlideTarget(1, 0), start.advance(Int.MAX_VALUE))
        val last = session.page(1)
        assertEquals(SlideTarget(1, 2), last.advance(1))
        assertNull(last.advance(2))
        assertEquals(SlideTransition(0f, .18f, 900), last.page.transition)
    }

    @Test fun transitionsAreBoundedAndUnknownEffectsOnlyFade() {
        fun effect(kind: String, direction: String, duration: Int) = SlideTransition.read(
            JSONArray().put("").put("").put(kind).put(direction).put(duration))
        assertNull(effect("", "", 0))
        assertNull(effect("cut", "u", 500))
        assertEquals(SlideTransition(-.18f, 0f, 100), effect("cover", "r", -1))
        assertEquals(SlideTransition(0f, -.18f, 3000), effect("wipe", "d", 35000))
        assertEquals(SlideTransition(0f, 0f, 325), effect("unknown", "r", 325))
    }

    @Test fun malformedDescriptorsAreIgnoredAndOriginalIndicesAreUsed() {
        val descriptors = JSONArray().put(clip("unknown", "m3u8", false))
            .put(clip("mismatch", "mp3", false)).put("wrong")
            .put(clip("ppt/media/clip\u202e.mp3", "mp3", true)).put(clip("movie.m4v", "m4v", false))
        val transport = Transport(descriptors, payload("ID3 sample".toByteArray()))
        val session = OfficeSession(transport)
        val page = session.open("ppsx")
        assertEquals(listOf(SlideMedia(3, "clip .mp3", "mp3", true), SlideMedia(4, "movie.m4v", "m4v", false)),
            page.page.media)
        assertThrows(IllegalArgumentException::class.java) {
            session.media(page, page.page.media.first().copy(choice = 5)) { false }
        }
        assertFalse(transport.calls.any { it.first == "media" })
        session.media(page, page.page.media.first()) { false }
        assertEquals(listOf(0, 3), transport.calls.single { it.first == "media" }.second)
        assertEquals("clearResult", transport.calls.last().first)
    }

    @Test fun readsAcrossBase64FramesAndHandlesBoundaryPaddingAndEndOfStream() {
        val block = OfficeContract.CHUNK * 3 / 4
        val fake = Transport(JSONArray().put(clip("clip.mp4", "mp4", false)))
        val session = OfficeSession(fake)
        val page = session.open("pptx")
        for (size in listOf(block - 1, block, block + 1, block * 2 + 9)) {
            val data = ByteArray(size) { (it % 251).toByte() }
            "ftyp".toByteArray().copyInto(data, 4)
            fake.result = payload(data)
            val source = session.media(page, page.page.media.single()) { false }
            assertEquals(data.size, source.length)
            val out = ByteArray(size + 128)
            assertEquals(size, source.copy(0, out, 30, size + 98))
            assertArrayEquals(data, out.copyOfRange(30, 30 + size))
            val count = minOf(70, size - (block - 9))
            assertEquals(count, source.copy(block - 9L, out, 0, 70))
            assertArrayEquals(data.copyOfRange(block - 9, block - 9 + count), out.copyOfRange(0, count))
            assertEquals(-1, source.copy(Long.MAX_VALUE, out, 0, 8))
            assertEquals(0, source.copy(0, out, 0, 0))
            assertThrows(IllegalArgumentException::class.java) { source.copy(-1, out, 0, 1) }
        }
    }

    @Test fun cancellationAndInvalidFramesKeepTheSlideAndReleaseBridgeData() {
        val fake = Transport(JSONArray().put(clip("clip.mp4", "mp4", false)))
        val session = OfficeSession(fake)
        val page = session.open("pptx")
        fun read() = session.media(page, page.page.media.single()) { false }
        for (bad in listOf("null", "\"https://example.invalid\"", payload("#EXTM3U".toByteArray()),
            payload("RIFF0000WAVE".toByteArray()), "\"AA", "\"\"", "\"bad!\"")) {
            fake.result = bad
            assertThrows(IllegalArgumentException::class.java) { read() }
            assertEquals("clearResult", fake.calls.last().first)
        }
        var checks = 0
        assertThrows(InterruptedException::class.java) {
            session.media(page, page.page.media.single()) { ++checks == 2 }
        }
        assertEquals("discard", fake.calls.last().first)
        assertEquals(2, session.page(0).page.steps)
    }
}
