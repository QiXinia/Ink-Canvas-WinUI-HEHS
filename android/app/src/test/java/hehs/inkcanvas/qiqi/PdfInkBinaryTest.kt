package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.board.*
import org.junit.Assert.*
import org.junit.Test
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.util.Base64

class PdfInkBinaryTest {
    // The Windows generator and HarmonyOS bridge both emit this ICK4 record for the shared pen fixture.
    private val windows = Base64.getDecoder().decode(
        "SUNLNAEAAACS5dN/L+jzQ5Q3TZgcyElfARAAAAAAAAAAAAAAAP8AAEBAAGABAAAAAQAAAAAAMEE9Ctc+AAAwQq5H4T4AAAAAAAACAAAAAACgQQAA8EEAAAA/AABAQAAAAAAAAAAAAAAAAAAAACBCAABIQgAAQD8AAEBAAADwQQEAAGBBAADgwA=="
    )

    @Test fun windowsBinaryRoundTripIsByteExact() {
        val decoded = PdfInkBinary.decode(PdfPayload(windows))
        val stroke = decoded.single()
        assertEquals("7fd3e592-e82f-43f3-9437-4d981cc8495f", stroke.id)
        assertEquals(16L, stroke.order)
        assertEquals(2, stroke.samples.size)
        assertEquals(Vec(20f, 30f), stroke.samples[0].pos)
        assertEquals(30L, stroke.samples[1].time)
        assertEquals(14f, stroke.samples[1].tiltX, .0001f)
        assertEquals(-7f, stroke.samples[1].tiltY, .0001f)
        assertTrue(stroke.samples[1].hasPressure)
        assertArrayEquals(windows, PdfInkBinary.encode(decoded).data)
    }

    @Test fun pressureContoursLayerOrderAndWashRemainEditable() {
        val path = listOf(Vec(0f, 0f), Vec(1f, 2f), Vec(3f, 4f))
        val fill = Stroke(
            (path + path).map { Sample(it, .7f, 2.8f, 20L, 9f, -5f, true) },
            InkStyle(0x7f443311, 2f, InkTaper.NONE, true, 85, wash = InkWash()),
            layer = 4, shape = true, order = 5L,
            source = ShapeSource(newId(), "geometry", "横坐标 = 12", listOf(3, 3)),
            frame = ObjectFrame(Box(0f, 0f, 3f, 4f), Affine.translate(Vec(22f, -7f)))
        )
        val wash = Stroke(path.map { Sample(it) }, InkStyle(taper = InkTaper.INK_WASH,
            wash = InkWash(.34f, 21f, .83f), seed = -30451), order = -13L, layer = 63)
        val packet = PdfInkBinary.encode(listOf(fill, wash))
        assertArrayEquals(byteArrayOf(4, 63), packet.layers)
        assertEquals(listOf(fill, wash), PdfInkBinary.decode(packet))
        val broken = packet.contours.clone().also { it[8] = 2 }
        assertThrows(IllegalArgumentException::class.java) { PdfInkBinary.decode(packet.copy(contours = broken)) }
    }

    @Test fun legacyWindowsV1AndV2AreAcceptedWithoutPressurePackets() {
        for (version in 1..3) {
            val stream = ByteBuffer.allocate(128).order(ByteOrder.LITTLE_ENDIAN)
            stream.putInt((0x30 + version shl 24) or 0x004b4349).putInt(1)
            stream.put(ByteArray(16)).put(0).put(0)
            stream.putInt(0xff334455.toInt()).putFloat(2f).put(0).put(96).putInt(1).putInt(0)
            stream.putFloat(0f).put(0)
            if (version >= 2) stream.put(0)
            stream.putInt(1).putFloat(10f).putFloat(30f).putFloat(.4f).putFloat(1.7f).putFloat(8f)
            if (version >= 3) stream.put(1).putFloat(34f).putFloat(-9f)
            val stroke = PdfInkBinary.decode(PdfPayload(stream.array().copyOf(stream.position()))).single()
            val p = stroke.samples.single()
            assertEquals(version == 3, p.hasPressure)
            assertEquals(if (version == 3) 34f else 0f, p.tiltX, .0001f)
            assertEquals(1.7f, p.width, .0001f)
        }
    }

    @Test fun damagedRecordsAreRejectedBeforeStrippingVisibleAnnotations() {
        for (size in windows.indices) {
            assertThrows(Exception::class.java) {
                PdfInkBinary.decode(PdfPayload(windows.copyOf(size)))
            }
        }
        for (invalid in listOf(windows + 0.toByte(), windows.copyOf().also { it[0] = 0 },
                windows.copyOf().also { it[24] = 2 }, windows.copyOf().also { it[6] = 33 })) {
            assertThrows(IllegalArgumentException::class.java) { PdfInkBinary.decode(PdfPayload(invalid)) }
        }
    }
}
