package hehs.inkcanvas.qiqi.board

import java.io.File
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test

class BoardAdvancedSelectionTest {
    @Test fun referenceTransformsMatchTheSharedDesktopCases() {
        val fixture = generateSequence(File(".").absoluteFile) { it.parentFile }
            .map { File(it, "shared/mobile/selection-transforms.json") }.first(File::isFile)
        val cases = JSONObject(fixture.readText()).getJSONArray("cases")
        for (i in 0 until cases.length()) {
            val case = cases.getJSONObject(i)
            val name = case.getString("name")
            val mode = when (case.getString("mode")) {
                "rotate" -> AdvancedSelectionMode.ROTATE
                "point" -> AdvancedSelectionMode.POINT_REFLECTION
                "axis" -> AdvancedSelectionMode.AXIS_REFLECTION
                else -> error(name)
            }
            fun point(key: String) = case.optJSONArray(key)?.let { Vec(it.getDouble(0).toFloat(), it.getDouble(1).toFloat()) }
            val state = AdvancedSelectionTransform(mode, point("first"), point("second"), case.optDouble("angle", 0.0).toFloat())
            assertEquals(name, case.getBoolean("canApply"), state.canApply)
            val expected = case.getJSONArray("matrix")
            val m = state.matrix
            val actual = listOf(m.a, m.b, m.c, m.d, m.x, m.y)
            for ((component, value) in actual.withIndex()) assertEquals(name, expected.getDouble(component), value.toDouble(), .0001)
        }
    }

    @Test fun rotatingAVisibleHandleCanBeSnappedAndCanceledWithoutChangingTheReference() {
        val mode = BoardAdvancedSelection(AdvancedSelectionMode.ROTATE, Box(100f, 100f, 150f, 150f), setOf("ink"), 1)
        val view = Affine.scale(1.5f).then(Affine.translate(Vec(22f, 43f)))
        val density = 1.5f
        mode.useCenter()
        val pivot = checkNotNull(mode.transform.first)
        val screenPivot = view(pivot)
        val start = checkNotNull(mode.rotationHandle(view, density))
        assertTrue(mode.begin(start, view, density))
        val radius = screenPivot.distance(start)
        mode.move(screenPivot + Vec(radius, 4f), view, density, snap = true)
        assertEquals(90f, mode.transform.degrees, .001f)
        assertFalse(mode.canApply)
        mode.end(cancel = true)
        assertEquals(pivot, mode.transform.first)
        assertEquals(0f, mode.transform.degrees, 0f)
        assertFalse(mode.canApply)
        mode.setAngle(21f)
        assertTrue(mode.canApply)
    }

    @Test fun reflectionAcceptsTwoTapsAndAnAxisDragKeepsTheLastCommittedEndpointsOnCancel() {
        val selection = BoardAdvancedSelection(AdvancedSelectionMode.AXIS_REFLECTION, Box(20f, 30f, 80f, 110f), setOf("ink"), 1)
        val view = Affine.IDENTITY
        val left = Vec(110f, 147f)
        val right = Vec(214f, 147f)
        assertTrue(selection.begin(left, view, 1f))
        selection.end(cancel = false)
        assertFalse(selection.canApply)
        assertTrue(selection.begin(right, view, 1f))
        selection.end(cancel = false)
        assertTrue(selection.canApply)
        val middle = (left + right) * .5f
        val offset = Vec(18f, 59f)
        assertTrue(selection.begin(middle, view, 1f))
        selection.move(middle + offset, view, 1f, snap = false)
        assertEquals(left + offset, selection.transform.first)
        assertEquals(right + offset, selection.transform.second)
        selection.end(cancel = true)
        assertEquals(left, selection.transform.first)
        assertEquals(right, selection.transform.second)
        assertTrue(selection.canApply)
    }
}
