package hehs.inkcanvas.qiqi.plugins

import java.nio.ByteBuffer
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class InkCastVideoFrameTest {
    private val jpeg = byteArrayOf(-1, -40, -1, -39)

    @Test fun screenAndProjectUseSharedTypeAndNoFilename() {
        val header = InkCastVideoFrame.header(jpeg)
        assertArrayEquals(byteArrayOf(5, 0, 0, 0, 4, 0, 0), header)
        assertArrayEquals(jpeg, InkCastVideoFrame.read((header + jpeg).inputStream()))
        assertTrue(InkCastMode.SCREEN.streamsVideo)
        assertTrue(InkCastMode.PROJECT.streamsVideo)
        assertEquals("screen", InkCastMode.SCREEN.wire)
        assertEquals("project", InkCastMode.PROJECT.wire)
    }

    @Test fun invalidHeadersAndTruncatedPayloadsFailBeforeDelivery() {
        fun packet(kind: Int, size: Int, name: Int, payload: ByteArray = jpeg) =
            (ByteBuffer.allocate(7).put(kind.toByte()).putInt(size).putShort(name.toShort()).array() + payload).inputStream()
        val invalid = listOf(
            packet(4, 4, 0), packet(5, -1, 0), packet(5, 524289, 0), packet(5, 4, 40),
            packet(5, 5, 0), packet(5, 4, 0, byteArrayOf(1, 2, 3, 4)),
        )
        for (input in invalid) assertTrue(runCatching { InkCastVideoFrame.read(input) }.isFailure)
        assertTrue(runCatching { InkCastVideoFrame.header(ByteArray(524289)) }.isFailure)
    }
}
