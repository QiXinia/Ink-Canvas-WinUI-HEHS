package hehs.inkcanvas.qiqi

import org.junit.Assert.*
import org.junit.Test

class OfficeDeviceMetricsTest {
    private val side = OfficeDeviceMetrics.EDGE
    private fun frame(color: Int, shift: Int = 0, width: Int = 400): OfficeDeviceMetrics.Frame {
        val pixels = IntArray(side * side) { -1 }
        for (row in 32..63) for (col in 72..168) pixels[row * side + col + shift] = color
        return OfficeDeviceMetrics.frame(width, 300, pixels)
    }

    private fun compare(actual: OfficeDeviceMetrics.Frame) = OfficeDeviceMetrics.compare(
        frame(0xff2060e0.toInt()), actual, "课堂 02", "课堂-０２", 4.0 / 3
    )

    @Test fun textIncludesRepeatedCellsAndNormalizesFullWidthCharacters() {
        assertEquals(1.0, OfficeDeviceMetrics.textRecall("课堂 ０２ · A", "课堂02a"), .00001)
        assertEquals(1.0, OfficeDeviceMetrics.textRecall("字", "文字"), .00001)
        assertEquals(0.0, OfficeDeviceMetrics.textRecall("十", "九"), .00001)
        assertEquals(.5, OfficeDeviceMetrics.textRecall("aaaaa", "aaa"), .00001)
        assertEquals(.0, OfficeDeviceMetrics.textRecall("A B", "B A"), .00001)
    }

    @Test fun toleranceAcceptsSmallOffsetsAndRejectsBlankOrMisplacedContent() {
        val blue = 0xff2060e0.toInt()
        val same = compare(frame(blue))
        assertTrue(same.passed)
        assertEquals(1.0, same.layout, .00001)
        assertTrue(compare(frame(blue, 8)).passed)
        assertFalse(compare(frame(blue, 100)).passed)
        assertFalse(compare(frame(-1)).passed)
        assertFalse(compare(frame(blue, width = 600)).passed)
    }

    @Test fun aGrayscaleOrWrongHueSubstitutionFailsForColorPages() {
        val gray = frame(0xff505050.toInt())
        assertFalse(compare(gray).passed)
        assertFalse(compare(frame(0xffe02020.toInt())).passed)
        assertTrue(OfficeDeviceMetrics.compare(gray, gray, "x", "x", 4.0 / 3).passed)
        assertFalse(OfficeDeviceMetrics.compare(gray, gray, "x", "y", 4.0 / 3).passed)
    }

    @Test fun invalidFrameDimensionsAndEmptyPagePairsFail() {
        assertThrows(IllegalArgumentException::class.java) { OfficeDeviceMetrics.frame(0, 10, IntArray(side * side)) }
        assertThrows(IllegalArgumentException::class.java) { OfficeDeviceMetrics.frame(1, 1, IntArray(2)) }
        val empty = frame(-1)
        assertFalse(OfficeDeviceMetrics.compare(empty, empty, "", "", 4.0 / 3).passed)
    }
}
