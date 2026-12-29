package hehs.inkcanvas.qiqi.board

import java.io.File
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test

class BoardPinchTest {
    @Test fun transformCentersMatchTheSevenWindowsAndHarmonyCases() {
        val cases = JSONObject(File(projectRoot(), "parity/vectors/pivot.json").readText()).getJSONArray("cases")
        assertTrue(cases.length() >= 7)
        for (i in 0 until cases.length()) {
            val case = cases.getJSONObject(i)
            val input = case.getJSONArray("input")
            val expected = case.getJSONObject("expected")
            fun point(n: Int) = Vec(input.getDouble(n).toFloat(), input.getDouble(n + 1).toFloat())
            val pivot = BoardTransformCenter.from(input.getInt(0))
            val got = pivot.resolve(point(1), point(3), point(5), input.getBoolean(7))
            assertEquals(case.getString("id"), Vec(expected.getDouble("X").toFloat(), expected.getDouble("Y").toFloat()), got)
        }
        val center = Vec(150f, 80f)
        assertEquals(center, BoardTransformCenter.CONTENT.resolve(center, Vec(0f, 0f), null, true))
        assertEquals(center, BoardTransformCenter.from(22).resolve(center, Vec(5f, 10f), Vec(20f, 30f), true))
    }

    @Test fun translatedScaledRotatedCanvasKeepsTheChosenPointAndNeverWritesIntoThePage() {
        val start = Affine.rotate(.2f).then(Affine.scale(1.25f)).then(Affine(x = 50f, y = 20f))
        val fit = Affine.scale(2f).then(Affine(x = 10f, y = 15f))
        val point = Vec(94f, 51f)
        val pixel = start.then(fit)(point)
        val pinch = BoardPinch(start, fit, pixel, Vec(100f, 150f), Vec(100f, 0f), 4f,
            zoom = true, translate = true, rotate = true)
        val result = pinch.transform(Vec(110f, 42f), Vec(110f, 242f))
        val shown = result.then(fit)(point)
        assertEquals(pixel.x + 10, shown.x, .001f)
        assertEquals(pixel.y - 8, shown.y, .001f)
        assertEquals(2.5f, result.scale, .001f)
        assertEquals(-2 * start.b, result.a, .001f)
        assertEquals(2 * start.a, result.b, .001f)
        val collapsed = pinch.transform(Vec(110f, 142f), Vec(110f, 142f))
        assertEquals(result, collapsed)
    }

    @Test fun pinchFlagsAreIndependentAndProtectZoomLimits() {
        val center = Vec(100f, 100f)
        fun pinch(zoom: Boolean, pan: Boolean, rotate: Boolean) =
            BoardPinch(Affine.IDENTITY, Affine.IDENTITY, center, center, Vec(100f, 0f), 1f, zoom, pan, rotate)
        val a = Vec(120f, 40f)
        val b = Vec(120f, 240f)
        assertEquals(Affine.IDENTITY, pinch(false, false, false).transform(a, b))
        assertEquals(Affine(x = 20f, y = 40f), pinch(false, true, false).transform(a, b))
        assertEquals(1f, pinch(false, false, true).transform(a, b).b, .0001f)
        assertEquals(Affine.about(center, Affine.scale(2f)), pinch(true, false, false).transform(a, b))
        assertEquals(32f, pinch(true, false, false).transform(a, Vec(5000f, 40f)).scale, .0001f)
        assertEquals(.05f, pinch(true, false, false).transform(a, Vec(121f, 40f)).scale, .0001f)
    }
}
