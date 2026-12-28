package hehs.inkcanvas.qiqi.board

import java.io.File
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class InkWritingReferenceTest {
    private val vectors = JSONObject(File(projectRoot(), "shared/mobile/ink-reference.json").readText())

    @Test fun windowsPressureCurvesAndCalibrationMatchReference() {
        val pressure = vectors.getJSONObject("pressure")
        val input = pressure.getJSONArray("inputs")
        for (key in listOf("cases", "calibrationCases")) {
            val cases = pressure.getJSONArray(key)
            for (i in 0 until cases.length()) {
                val data = cases.getJSONObject(i)
                val curve = PressureCurve.entries[data.getInt("wireValue")]
                val calibration = data.optJSONObject("calibration").calibration()
                val expected = data.getJSONArray("expected")
                data.optJSONObject("normalized")?.let { reference ->
                    val result = calibration.normalized()
                    near("minimum", reference.getDouble("min"), result.min.toDouble())
                    near("maximum", reference.getDouble("max"), result.max.toDouble())
                    near("sensitivity", reference.getDouble("sensitivity"), result.sensitivity.toDouble())
                }
                for (j in 0 until input.length()) near("${curve.name} sample $j", expected.getDouble(j),
                    curve.evaluate(input.optDouble(j, Double.NaN).toFloat(), calibration).toDouble())
            }
        }
    }

    @Test fun windowsPathsAndBrushesMatchProgressiveOutputAndPenUp() {
        val strokes = vectors.getJSONArray("strokes")
        for (i in 0 until strokes.length()) {
            val vector = strokes.getJSONObject(i)
            val id = vector.getString("id")
            val style = vector.getJSONObject("style")
            val profile = BrushDynamics(InkStyle(width = style.numeric("baseWidth", 3f),
                taper = InkTaper.entries[style.getInt("taperKind")], highlighter = style.getBoolean("isHighlighter"),
                writing = InkWritingOptions(StrokePathMode.entries[style.getInt("pathMode")],
                    PressureCurve.entries[style.getInt("pressureCurve")], style.optJSONObject("calibration").calibration())))
            val samples = vector.getJSONArray("samples")
            val expected = vector.getJSONObject("expected")
            for (j in 0 until samples.length()) {
                val row = samples.getJSONArray(j)
                profile.add(Sample(Vec(row.number(0), row.number(1)), row.number(2), tiltX = row.number(5),
                    tiltY = row.number(6), hasPressure = row.getBoolean(4)).atTime(row.getDouble(3)))
                assertEquals("$id settled count at input $j", expected.getJSONArray("counts").getInt(j), profile.samples.size)
                assertEquals("$id stable count at input $j", expected.getJSONArray("stable").getInt(j), profile.stableCount)
            }
            checkSamples(id, expected.getJSONArray("beforeComplete"), profile.samples)
            profile.complete()
            profile.complete()
            assertEquals("$id finished stable count", expected.getInt("stableAfterComplete"), profile.stableCount)
            checkSamples(id, expected.getJSONArray("points"), profile.samples)
        }
    }

    @Test fun oldStrokeJsonRemainsStableAndNewTimeKeepsSubMilliseconds() {
        val legacy = Stroke(listOf(Sample(Vec(1f, 2f), .4f, 2.5f, 21), Sample(Vec(7f, 4f), .7f, 3.2f, 39)),
            InkStyle(taper = InkTaper.SOFT))
        val original = StrokeJson.write(legacy)
        assertTrue(!original.has("PathMode") && !original.has("PressureCurve") && !original.has("PressureCalibration"))
        assertEquals(legacy, StrokeJson.read(original))
        val newer = legacy.copy(samples = legacy.samples.map { it.atTime(it.time + .375) },
            style = legacy.style.copy(writing = InkWritingOptions(StrokePathMode.MODELED, PressureCurve.SQUARE_ROOT,
                PressureCalibration(.08f, .84f, 1.6f))))
        assertEquals(newer, StrokeJson.read(StrokeJson.write(newer)))
    }

    private fun checkSamples(id: String, expected: JSONArray, actual: List<Sample>) {
        assertEquals("$id point count", expected.length(), actual.size)
        for ((i, point) in actual.withIndex()) {
            val row = expected.getJSONArray(i)
            val fields = listOf(point.pos.x.toDouble(), point.pos.y.toDouble(), point.pressure.toDouble(),
                point.width.toDouble(), point.preciseTime, 0.0, point.tiltX.toDouble(), point.tiltY.toDouble())
            for (j in fields.indices) {
                if (j == 5) assertEquals("$id point $i pressure available", row.getBoolean(j), point.hasPressure)
                else near("$id point $i column $j", row.getDouble(j), fields[j])
            }
        }
    }

    private fun JSONObject?.calibration() = if (this == null) PressureCalibration.DEFAULT else
        PressureCalibration(numeric("min", 0f), numeric("max", 1f), numeric("sensitivity", 1f))

    private fun near(label: String, expected: Double, actual: Double) = assertEquals(label, expected, actual, .002)
}
