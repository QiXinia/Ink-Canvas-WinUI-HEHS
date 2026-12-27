package hehs.inkcanvas.qiqi.geometry

import java.io.File
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test

class PlotParityTest {
    private fun vectors(name: String, action: (String, JSONArray, Any, Double) -> Unit) {
        val root = generateSequence(File("").absoluteFile) { it.parentFile }
            .first { File(it, "parity/vectors").isDirectory }
        val cases = JSONObject(File(root, "parity/vectors/" + name + ".json").readText()).getJSONArray("cases")
        assertTrue(cases.length() > 0)
        for (i in 0 until cases.length()) {
            val vector = cases.getJSONObject(i)
            action(vector.getString("id"), vector.getJSONArray("input"), vector.get("expected"),
                vector.optDouble("tolerance", 0.0))
        }
    }

    private fun JSONArray.plot() = PlotDefinition(PlotKind.entries[getInt(0)], getString(1), getString(2),
        getDouble(3), getDouble(4), getDouble(5), getDouble(6), getDouble(7), getDouble(8), getDouble(9),
        getDouble(10), getDouble(11))

    @Test fun expressionLanguage() = vectors("math-expression") { id, args, expected, tolerance ->
        val source = args.getString(0)
        when {
            expected is String && expected.startsWith("ERROR:") ->
                assertThrows(id, IllegalArgumentException::class.java) { MathExpression.compile(source) }
            expected is String -> assertEquals(id, expected, MathExpression.normalize(source))
            else -> {
                val expression = MathExpression.compile(source).Evaluator()
                val actual = expression.value(args.getDouble(1), args.getDouble(2), args.getDouble(3),
                    args.getDouble(4), args.getDouble(5), args.getDouble(6))
                assertEquals(id, (expected as Number).toDouble(), actual, tolerance)
            }
        }
    }

    @Test fun coordinateSystems() = vectors("plot-compile") { id, args, expected, _ ->
        val plot = args.plot()
        if (expected is String) {
            assertTrue(expected.startsWith("ERROR:"))
            assertThrows(id, IllegalArgumentException::class.java) { plot.compile() }
        } else {
            expected as JSONObject
            val actual = plot.compile()
            assertEquals(id, expected.getInt("Kind"), actual.kind.ordinal)
            assertEquals(id, expected.getJSONArray("Variables").toString(), JSONArray(actual.first.variables).toString())
            assertEquals(id, expected.optJSONArray("SecondVariables")?.toString(),
                actual.second?.let { JSONArray(it.variables).toString() })
        }
    }

    @Test fun pathCountsBoundsAndDiscontinuities() = vectors("plot-sampler") { id, args, expected, tolerance ->
        expected as JSONObject
        val plot = args.plot()
        val mesh = PlotSampler(plot).compute()
        assertEquals(id, expected.getInt("Paths"), mesh.paths.size)
        assertEquals(id, expected.getInt("PointCount"), mesh.paths.sumOf { it.size })
        assertEquals(id, expected.optBoolean("Limited"), mesh.limited)
        fun compare(p: Point, key: String) {
            val coords = expected.getJSONArray(key)
            assertEquals(id + key + " x", coords.getDouble(0), p.x, tolerance)
            assertEquals(id + key + " y", coords.getDouble(1), p.y, tolerance)
        }
        compare(mesh.paths.first().first(), "FirstPoint")
        compare(mesh.paths.last().last(), "LastPoint")
        assertTrue(mesh.evaluations <= 220_000)
        assertTrue(mesh.paths.all { path -> path.all { it.x in -1e-6..640.000001 && it.y in -1e-6..480.000001 } })
    }

    @Test fun formulaEditingAndParameterChangesAreSafe() {
        for (example in PlotDefinition.examples) {
            assertEquals(example, PlotDefinition.parse(example.json()))
            val mesh = PlotSampler(example).compute()
            assertTrue(example.formula, !mesh.empty && !mesh.limited)
        }
        val anchor = Point(215.0, 307.0)
        val first = PlotDefinition()
        val zoomed = first.viewport(anchor, anchor, 3.0)
        assertEquals(first.unproject(anchor).x, zoomed.unproject(anchor).x, 1e-9)
        assertEquals(first.unproject(anchor).y, zoomed.unproject(anchor).y, 1e-9)
        assertThrows(IllegalArgumentException::class.java) { MathExpression.compile("a+".repeat(600) + "1") }
        assertThrows(IllegalArgumentException::class.java) { MathExpression.compile("window.open(3)") }
        assertThrows(IllegalArgumentException::class.java) { MathExpression.compile("1e20000") }
        val mesh = PlotSampler(PlotDefinition(formula = "sin(5000*x)+sin(2300*y)")).compute()
        assertTrue(mesh.limited)
    }
}
