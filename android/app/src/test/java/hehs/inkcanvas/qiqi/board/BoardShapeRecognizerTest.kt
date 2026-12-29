package hehs.inkcanvas.qiqi.board

import java.io.File
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class BoardShapeRecognizerTest {
    private fun points(values: JSONArray) = List(values.length()) { index ->
        val p = values.getJSONObject(index)
        Vec(p.getDouble("X").toFloat(), p.getDouble("Y").toFloat())
    }

    @Test fun desktopVectorsIncludeLocationsConfidenceAndRejections() {
        val cases = JSONObject(File(projectRoot(), "parity/vectors/recognizer.json").readText()).getJSONArray("cases")
        assertTrue(cases.length() >= 11)
        for (i in 0 until cases.length()) {
            val c = cases.getJSONObject(i)
            val id = c.getString("id")
            val input = c.getJSONArray("input").getJSONArray(0)
            val strokes = when (c.getString("fn")) {
                "recognize" -> listOf(points(input))
                "recognizeStrokes" -> List(input.length()) { points(input.getJSONArray(it)) }
                else -> error(id)
            }
            val actual = BoardShapeRecognizer.recognize(strokes)
            val e = c.getJSONObject("expected")
            val tolerance = c.getDouble("tolerance")
            assertEquals(id, e.getInt("kind"), actual?.kind?.wire ?: 0)
            if (actual == null) continue
            assertEquals(id, e.getDouble("confidence"), actual.confidence, tolerance)
            assertEquals(id, e.getDouble("centerX"), actual.center.x.toDouble(), tolerance)
            assertEquals(id, e.getDouble("centerY"), actual.center.y.toDouble(), tolerance)
            assertEquals(id, e.getDouble("radiusX"), actual.radiusX.toDouble(), tolerance)
            assertEquals(id, e.getDouble("radiusY"), actual.radiusY.toDouble(), tolerance)
            val expected = points(e.getJSONArray("corners"))
            assertEquals(id, expected.size, actual.corners.size)
            for (j in expected.indices) {
                assertEquals(id, expected[j].x, actual.corners[j].x, tolerance.toFloat())
                assertEquals(id, expected[j].y, actual.corners[j].y, tolerance.toFloat())
            }
        }
    }

    @Test fun heldStrokesMatchDesktopWireframesAndDwellFixtures() {
        val root = JSONObject(File(projectRoot(), "shared/mobile/held-shapes.json").readText())
        assertEquals(1, root.getInt("version"))
        val cases = root.getJSONArray("cases")
        assertTrue(cases.length() >= 20)
        for (i in 0 until cases.length()) {
            val c = cases.getJSONObject(i)
            val input = c.getJSONArray("strokes")
            val strokes = List(input.length()) { n ->
                val path = input.getJSONArray(n)
                List(path.length()) { j ->
                    val point = path.getJSONArray(j)
                    Vec(point.getDouble(0).toFloat(), point.getDouble(1).toFloat())
                }
            }
            val fit = if (strokes.size == 1) BoardShapeRecognizer.held(strokes.single())
                else BoardWireframe.match(strokes)?.takeIf { it.count == strokes.size }?.shape
            assertEquals(c.getString("id"), c.getInt("kind"), fit?.kind?.wire ?: 0)
        }
    }

    @Test fun dwellPacketsDoNotShiftCentersOrDropSparseCorners() {
        val p = Vec(40f, 40f)
        val q = Vec(190f, 40f)
        val r = Vec(190f, 160f)
        val s = Vec(40f, 160f)
        fun held(vararg vertices: Vec) = BoardShapeRecognizer.held(vertices.toList() + List(200) { vertices.last() })
        assertEquals(FittedKind.LINE, held(p, q)?.kind)
        assertEquals(FittedKind.LINE, held(s, p)?.kind)
        assertEquals(FittedKind.TRIANGLE, held(p, q, r, p)?.kind)
        assertEquals(FittedKind.RECTANGLE, held(p, q, r, s, p)?.kind)
        assertEquals(FittedKind.PARALLELOGRAM, held(p, q, Vec(230f, 160f), Vec(80f, 160f), p)?.kind)
        assertEquals(Vec(115f, 100f), held(p, q, r, s, p)?.center)
    }

    @Test fun refinementUsesOriginalOppositeCornerAndKeepsOrthogonalEdges() {
        val p = Vec(40f, 40f)
        val r = Vec(190f, 160f)
        val fit = BoardShapeRecognizer.held(listOf(p, Vec(190f, 40f), r, Vec(40f, 160f), p))!!
        val resized = fit.adjusted(p, Vec(80f, 20f))
        assertEquals(r, resized.corners[2])
        assertEquals(Vec(80f, 20f), resized.corners.first())
        val (a, b, c) = resized.corners
        assertEquals(0f, BoardShapeRecognizer.dot(b - a, c - b), .01f)
        val path = resized.paths(InkToShapeOptions(), Affine.IDENTITY, 2f).single()
        assertEquals(path.first(), path.last())
        assertEquals(fit, fit.adjusted(p, p))
    }

    @Test fun alignmentUsesDisplayAxesAfterRotationScaleAndPan() {
        val screen = Affine.rotate(Math.toRadians(42.0).toFloat()).then(Affine.scale(2f)).then(Affine(x = -500f, y = 170f))
        val fit = BoardShapeRecognizer.held(listOf(Vec(50f, 25f), Vec(200f, 25f)))!!
        fun screenDelta(angle: Int): Vec {
            val path = fit.paths(InkToShapeOptions(autoAlign = true, angle = angle), screen, 4f).single()
            return screen(path.last()) - screen(path.first())
        }
        assertEquals(screenDelta(5).x, screenDelta(5).y, .001f)
        assertEquals(300f, screenDelta(5).length(), .001f)
        assertTrue(screenDelta(2).x - screenDelta(2).y > 10f)
        assertEquals(Vec(50f, 25f), fit.adjusted(Vec(200f, 25f), Vec(140f, 60f)).corners.first())
    }

    @Test fun ellipseResizesAboutItsCenterAndWireframesKeepAllPaths() {
        val e = FittedShape(FittedKind.ELLIPSE, Vec(60f, 60f), 1.0, radiusX = 40f, radiusY = 20f)
        val grown = e.adjusted(Vec(100f, 60f), Vec(140f, 60f))
        assertEquals(80f, grown.radiusX, .001f)
        assertEquals(40f, grown.radiusY, .001f)
        assertEquals(e.center, grown.center)
        val strokes = listOf(listOf(Vec(0f, 50f), Vec(150f, 50f)), listOf(Vec(80f, 100f), Vec(80f, 0f)))
        val axes = BoardWireframe.match(strokes)!!.shape
        assertEquals(2, axes.paths(InkToShapeOptions(), Affine.IDENTITY, 2f).size)
        assertNull(BoardWireframe.match(strokes, InkToShapeOptions(axes = false)))
        assertNull(BoardWireframe.match(strokes + listOf(listOf(Vec(80f, 100f), Vec(81f, 99f)))))
    }

    @Test fun badSamplesAndExcessivePathsRemainFreehand() {
        val a = Vec(10f, 10f)
        val b = Vec(250f, 10f)
        assertNull(BoardShapeRecognizer.held(listOf(a, b, a)))
        assertNull(BoardShapeRecognizer.held(listOf(a, b, Vec(Float.NaN, 0f))))
        assertNull(BoardShapeRecognizer.held(listOf(a, Vec(1_000_000f, 0f))))
        assertNull(BoardShapeRecognizer.held(List(4097) { a } + b))
        assertNull(BoardShapeRecognizer.held(listOf(a, b, Vec(265f, 30f))))
        assertNull(BoardShapeRecognizer.held(listOf(a, Vec(40f, 30f))))
    }
}
