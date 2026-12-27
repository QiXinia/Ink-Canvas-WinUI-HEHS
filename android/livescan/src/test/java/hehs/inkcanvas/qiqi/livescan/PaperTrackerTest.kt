package hehs.inkcanvas.qiqi.livescan

import org.json.JSONArray
import org.junit.Assert.*
import org.junit.Test
import java.io.ByteArrayOutputStream
import java.io.File
import java.nio.ByteBuffer

class PaperTrackerTest {
    private val tracker = PaperTracker()

    @Test fun sharedSamplesMatchHarmonyWithOffsetsAndPaddedRows() {
        val cases = JSONArray(File("../../shared/mobile/paper-tracking.json").readText())
        assertTrue(cases.length() >= 8)
        for (i in 0 until cases.length()) {
            val c = cases.getJSONObject(i)
            val w = c.getInt("w")
            val h = c.getInt("h")
            val stride = c.getInt("stride")
            val step = c.getInt("step")
            val rect = c.getJSONArray("rect")
            val data = ByteBuffer.allocateDirect(stride * h + 17)
            data.put(ByteArray(data.capacity()) { c.getInt("bg").toByte() })
            for (y in rect.getInt(1)..rect.getInt(3)) {
                for (x in rect.getInt(0)..rect.getInt(2)) {
                    data.put(17 + y * stride + x * step, c.getInt("fg").toByte())
                }
            }
            data.position(17)
            val raw = tracker.track(data.asReadOnlyBuffer(), w, h, stride, step)
            val actual = PaperTracker.preview(raw, doubleArrayOf(), c.getInt("rotation"), c.getBoolean("front"))
            val expected = c.getJSONArray("expected")
            assertArrayEquals(c.getString("name"), DoubleArray(expected.length()) { expected.getDouble(it) }, actual, 1e-8)
        }
    }

    @Test fun rejectsInvalidPlanesAndDoesNotRetainOldCorners() {
        val bytes = ByteBuffer.allocate(10000)
        assertTrue(tracker.track(bytes, 100, 100, 100, 1).isEmpty())
        bytes.position(1)
        assertTrue(tracker.track(bytes, 100, 100, 100, 1).isEmpty())
        assertTrue(tracker.track(bytes, 32, 32, Int.MAX_VALUE, Int.MAX_VALUE).isEmpty())
        assertTrue(tracker.track(bytes, 31, 99, 31, 1).isEmpty())
        assertTrue(tracker.track(bytes, 100, 40, 100, 2).isEmpty())
        val previous = doubleArrayOf(.1, .2, .7, .2, .7, .8, .1, .8)
        val current = previous.map { it + .04 }.toDoubleArray()
        assertEquals(.118, PaperTracker.preview(current, previous, 0, false)[0], 1e-8)
        current[0] += .08
        assertArrayEquals(current, PaperTracker.preview(current, previous, 0, false), 0.0)
        assertTrue(PaperTracker.preview(doubleArrayOf(), previous, 0, false).isEmpty())
        current[6] = Double.NaN
        assertTrue(PaperTracker.preview(current, previous, 0, false).isEmpty())
    }

    @Test fun cameraFormatsRespectCropOrientationAndStreamLimits() {
        val full = FrameSize(4032, 3024)
        val tooLarge = FrameSize(8000, 6000)
        val preview = FrameSize(1280, 960)
        val yuv = FrameSize(640, 480)
        val wide = FrameSize(1280, 720)
        val chosen = CameraFormats.choose(listOf(wide, preview, tooLarge), listOf(full, tooLarge), listOf(yuv, preview))
        assertEquals(CameraFormats(preview, full, yuv), chosen)
        assertNull(CameraFormats.choose(listOf(wide), listOf(tooLarge), listOf(yuv)))
        assertNull(CameraFormats.choose(listOf(preview), listOf(full), listOf(wide))?.analysis)
        assertEquals(0, CameraFormats.rotation(90, 90, false))
        assertEquals(180, CameraFormats.rotation(90, 90, true))
        assertEquals(270, CameraFormats.rotation(90, 180, false))
        assertEquals(FrameSize(300, 400), preview.fit(300, 600, 90))
        assertEquals(FrameSize(400, 300), preview.fit(700, 300, 0))
    }

    @Test fun boundedJpegCopyHonorsBufferOffsetAndRejectsUnexpectedData() {
        val data = ByteArray(35000) { (it % 255).toByte() }
        data[19] = 0xff.toByte()
        data[20] = 0xd8.toByte()
        val buffer = ByteBuffer.wrap(data, 19, 34000)
        val dest = ByteArrayOutputStream()
        LiveCamera.writeJpeg(buffer, dest)
        assertArrayEquals(data.copyOfRange(19, 34019), dest.toByteArray())
        assertThrows(IllegalArgumentException::class.java) { LiveCamera.writeJpeg(ByteBuffer.wrap(data), dest) }
        assertThrows(IllegalArgumentException::class.java) { LiveCamera.writeJpeg(ByteBuffer.allocate(3), dest) }
    }
}
