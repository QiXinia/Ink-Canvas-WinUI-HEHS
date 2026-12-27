package hehs.inkcanvas.qiqi.board

import java.io.File
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

internal fun projectRoot(): File = generateSequence(File("").absoluteFile) { it.parentFile }
    .first { File(it, "parity/vectors").isDirectory }

class BrushParityTest {
    @Test fun windowsHardwarePressure() = runVector("hardware")
    @Test fun windowsPositionAndStablePoints() = runVector("stroke")
    @Test fun windowsSimulatedTapers() = runVector("simulated")
    @Test fun windowsTail() = runVector("tail")
    @Test fun windowsVelocity() = runVector("velocity")
    @Test fun legacyPressureWithoutHardwareFlag() = runVector("device-pressure")

    private fun runVector(name: String) {
        val file = File(projectRoot(), "parity/vectors/taper-" + name + ".json")
        val cases = JSONObject(file.readText()).getJSONArray("cases")
        assertTrue(cases.length() > 0)
        for (index in 0 until cases.length()) {
            val vector = cases.getJSONObject(index)
            val input = vector.getJSONArray("input")
            val options = input.optJSONObject(3)
            val points = input.getJSONArray(1)
            val direct = vector.getString("fn") == "effectiveWidths"
            val profile = BrushDynamics(
                InkStyle(width = input.number(0), taper = InkTaper.entries[input.getInt(2)],
                    highlighter = input.optBoolean(3)),
                filterPositions = !direct, tailPoints = options?.optInt("TailPoints") ?: 10,
                headPoints = options?.optInt("HeadPoints") ?: 4, tipRatio = options?.numeric("TipRatio", .2f) ?: .2f
            )
            val expected = vector.optJSONObject("expected")
            val label = vector.getString("id")
            val tolerance = vector.getDouble("tolerance")
            fun checkValue(values: JSONArray?, i: Int, actual: Float) {
                if (values != null) assertEquals(label + " sample " + i, values.getDouble(i), actual.toDouble(), tolerance)
            }
            for (i in 0 until points.length()) {
                val packet = points.getJSONObject(i)
                profile.add(Sample(Vec(packet.numeric("X", 0f), packet.numeric("Y", 0f)),
                    packet.numeric("Pressure", .5f), time = packet.optLong("TimeMs"),
                    hasPressure = packet.optBoolean("HasPressure")))
                val value = profile.samples.last()
                checkValue(expected?.optJSONArray("widths"), i, value.width)
                checkValue(expected?.optJSONArray("x"), i, value.pos.x)
                checkValue(expected?.optJSONArray("y"), i, value.pos.y)
                checkValue(expected?.optJSONArray("stable"), i, profile.stableCount.toFloat())
            }
            val output = if (name == "device-pressure") profile.restoreLegacyPressure() else profile.samples
            val widths = if (direct) vector.getJSONArray("expected") else expected?.optJSONArray("final")
            if (widths != null) assertEquals(label, widths.length(), output.size)
            output.forEachIndexed { i, sample -> checkValue(widths, i, sample.width) }
        }
    }
}
