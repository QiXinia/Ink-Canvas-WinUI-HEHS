package hehs.inkcanvas.qiqi.livescan

import kotlin.math.pow
import org.junit.Assert.*
import org.junit.Test

class LabCameraMeasurementTest {
    @Test fun photoMeasuresOnlyCenterAndUsesLinearAndCircularMeans() {
        var reads = 0
        val measured = requireNotNull(LabCameraMeasurement.photo(100, 100) { x, y ->
            assertTrue(x in 40..59 && y in 40..59)
            reads++
            if (x < 50) 0xffff0010.toInt() else 0xffff1000.toInt()
        })
        val minor = 16.0 / 255 / 2
        assertEquals(256, reads)
        assertArrayEquals(doubleArrayOf(.2126 + (.7152 + .0722) * minor, 1.0, minor, minor, 0.0, 1.0, 1.0),
            measured.values, 1e-8)
        val minorLinear = ((16.0 / 255 + .055) / 1.055).pow(2.4) / 2
        assertArrayEquals(doubleArrayOf(1.0, minorLinear, minorLinear), measured.linearMean, 1e-8)
        assertTrue(measured.linearMean[1] < measured.values[2])
    }

    @Test fun spectroscopyKeepsActualColumnPositionsAndMeasuredChannels() {
        var reads = 0
        val result = requireNotNull(LabCameraMeasurement.spectrum(100, 100) { x, y ->
            assertTrue(x in 40..59 && y in 40..59)
            reads++
            if (x < 50) 0xffff0000.toInt() else 0xff00ff00.toInt()
        })
        assertEquals(20 * 16, reads)
        assertArrayEquals(DoubleArray(20) { 40.0 + it }, result.positions, 0.0)
        assertArrayEquals(DoubleArray(20) { if (it < 10) 1.0 else 0.0 }, result.red, 1e-8)
        assertArrayEquals(DoubleArray(20) { if (it >= 10) 1.0 else 0.0 }, result.green, 1e-8)
        assertArrayEquals(DoubleArray(20), result.blue, 1e-8)
    }

    @Test fun respectsFrameAndBucketBudgetsAndRejectsWeakColumns() {
        var reads = 0
        val grouped = requireNotNull(LabCameraMeasurement.spectrum(1400, 600) { _, _ -> reads++; -1 })
        assertEquals(256, grouped.positions.size)
        assertTrue(grouped.positions.asList().zipWithNext().all { (a, b) -> a < b })
        assertTrue(reads <= 4096)
        assertTrue(grouped.red.all { it in .999999999..1.000000001 })
        assertNull(LabCameraMeasurement.spectrum(100, 16) { _, _ -> -1 })
        assertNull(LabCameraMeasurement.spectrum(100, 100) { x, _ -> if (x == 53) 0 else -1 })
        assertNull(LabCameraMeasurement.photo(100, 100) { _, _ -> 0 })
        assertNull(LabCameraMeasurement.photo(Int.MAX_VALUE, Int.MAX_VALUE) { _, _ -> error("oversized") })
    }
}
