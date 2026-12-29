package hehs.inkcanvas.qiqi.board

import java.io.File
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test

class PalmCalibrationTest {
    private val hardware = TouchScreenProfile("fixture", 0, 720, 1280, 320)

    @Test fun sharedMeasurementAndThresholdFixturesMatchTheDesktop() {
        val paths = listOf("shared/mobile/palm-calibration.json", "../../shared/mobile/palm-calibration.json")
        val fixture = JSONObject(paths.map(::File).first(File::isFile).readText())
        val measurements = fixture.getJSONArray("measurements")
        assertEquals(9, measurements.length())
        for (index in 0 until measurements.length()) {
            val entry = measurements.getJSONObject(index)
            val result = PalmCalibration.measure(entry.getDouble("width").toFloat(), entry.getDouble("height").toFloat(),
                entry.getBoolean("quad"))
            if (entry.isNull("size")) assertNull(entry.getString("id"), result)
            else assertEquals(entry.getString("id"), entry.getDouble("size").toFloat(), result!!, .0001f)
        }
        val thresholds = fixture.getJSONArray("thresholds")
        assertEquals(12, thresholds.length())
        for (index in 0 until thresholds.length()) {
            val entry = thresholds.getJSONObject(index)
            val result = PalmCalibration.threshold(entry.getJSONArray("fingers").floats(), entry.getJSONArray("palms").floats())
            assertEquals(entry.getString("id"), entry.getDouble("threshold").toFloat(), result ?: 0f, .0001f)
        }
    }

    @Test fun aRestingPalmJitterAndStaleOrMismatchedContactsDoNotArmTheEraser() {
        val calibration = PalmCalibration(hardware, 20f)
        val hand = TouchContact(hardware, 33f, 25f)
        val issue = TouchContact(hardware.copy(densityDpi = 240), 33f, 25f)
        assertFalse(calibration.isPalm(null))
        assertFalse(calibration.isPalm(issue))
        assertFalse(calibration.isPalm(TouchContact(hardware, 20f, 12f)))
        assertNull(PalmCalibration.measure(Float.NaN, 16f))
        assertNull(PalmCalibration.measure(32f, Float.POSITIVE_INFINITY))

        val candidate = PalmEraseCandidate(calibration, Vec(100f, 200f), 100L, 2f)
        assertFalse(candidate.confirm(hand, Vec(116f, 200f), 140L))
        assertFalse(candidate.confirm(hand, Vec(116f, 200f), 140L))
        assertFalse(candidate.confirm(hand, Vec(108f, 200f), 180L))
        assertTrue(candidate.confirm(hand, Vec(114f, 200f), 200L))

        val invalid = PalmEraseCandidate(calibration, Vec(100f, 200f), 100L, 2f)
        assertFalse(invalid.confirm(issue, Vec(120f, 200f), 170L))
        assertFalse(invalid.confirm(hand, Vec(120f, 200f), 210L))
        assertFalse(invalid.confirm(hand, Vec(130f, 200f), 250L))
        val expired = PalmEraseCandidate(calibration, Vec(100f, 200f), 100L, 2f)
        assertFalse(expired.confirm(hand, Vec(120f, 200f), 180L))
        assertFalse(expired.confirm(hand, Vec(120f, 200f), 851L))
    }

    private fun JSONArray.floats() = List(length()) { getDouble(it).toFloat() }
}
