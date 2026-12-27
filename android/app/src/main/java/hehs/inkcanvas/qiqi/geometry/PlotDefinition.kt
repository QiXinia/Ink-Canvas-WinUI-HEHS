package hehs.inkcanvas.qiqi.geometry

import kotlin.math.PI
import kotlin.math.abs
import org.json.JSONObject

internal enum class PlotKind(val key: String) {
    CARTESIAN("cartesian"), PARAMETRIC("parametric"), POLAR("polar")
}
internal enum class CurveKind { Y, X, IMPLICIT, PARAMETRIC, POLAR }

internal data class PlotDefinition(
    val kind: PlotKind = PlotKind.CARTESIAN, val formula: String = "y=a*x^2+b*x+c",
    val second: String = "sin(t)", val xMin: Double = -10.0, val xMax: Double = 10.0,
    val yMin: Double = -7.5, val yMax: Double = 7.5, val tMin: Double = 0.0, val tMax: Double = 2 * PI,
    val a: Double = 1.0, val b: Double = 0.0, val c: Double = 0.0, val axes: Boolean = true
) {
    val xRange get() = xMax - xMin
    val yRange get() = yMax - yMin
    fun unproject(point: Point) = Point(xMin + point.x * xRange / WIDTH, yMax - point.y * yRange / HEIGHT)
    fun screen(x: Double, y: Double) = Point((x - xMin) * WIDTH / xRange, (yMax - y) * HEIGHT / yRange)
    fun axes(): List<List<Point>> {
        if (!axes) return emptyList()
        val result = mutableListOf<List<Point>>()
        if (0.0 in xMin..xMax) result += listOf(screen(0.0, yMax), screen(0.0, yMin))
        if (0.0 in yMin..yMax) result += listOf(screen(xMin, 0.0), screen(xMax, 0.0))
        return result
    }

    fun viewport(start: Point, end: Point, scale: Double): PlotDefinition {
        val from = unproject(start)
        val to = unproject(end)
        fun at(x: Double, origin: Double, target: Double) = origin + (x - target) / scale
        return copy(xMin = at(xMin, from.x, to.x), xMax = at(xMax, from.x, to.x),
            yMin = at(yMin, from.y, to.y), yMax = at(yMax, from.y, to.y))
    }

    fun validate() {
        require(formula.isNotBlank() && formula.length <= 2048 && second.length <= 2048)
        require(listOf(xMin, xMax, yMin, yMax, tMin, tMax, a, b, c).all { abs(it) <= LIMIT })
        require(xRange >= 1e-7 && yRange >= 1e-7 && tMax - tMin >= 1e-7)
    }

    fun compile(): PlotProgram {
        validate()
        fun expression(text: String) = MathExpression.compile(text).also { expr ->
            if (kind == PlotKind.CARTESIAN) require("t" !in expr.variables)
            else require("x" !in expr.variables && "y" !in expr.variables)
        }
        fun withoutPrefix(form: String, variable: String): String {
            val split = form.split('=')
            if (split.size == 1) return form
            val left = split.first().filterNot(Char::isWhitespace)
            require(split.size == 2 && (left == variable || left == variable + "(t)"))
            return split[1]
        }
        val main = MathExpression.normalize(formula).trim()
        if (kind == PlotKind.POLAR) return PlotProgram(CurveKind.POLAR, expression(withoutPrefix(main, "r")))
        if (kind == PlotKind.PARAMETRIC) return PlotProgram(CurveKind.PARAMETRIC, expression(withoutPrefix(main, "x")),
            expression(withoutPrefix(MathExpression.normalize(second), "y")))
        val parts = main.split('=')
        require(parts.size <= 2 && parts.none(String::isBlank))
        if (parts.size == 1) {
            val first = expression(main)
            return PlotProgram(if ("y" in first.variables) CurveKind.IMPLICIT else CurveKind.Y, first)
        }
        val right = expression(parts[1])
        if (parts[0].trim() == "y" && "y" !in right.variables) return PlotProgram(CurveKind.Y, right)
        if (parts[0].trim() == "x" && "x" !in right.variables) return PlotProgram(CurveKind.X, right)
        return PlotProgram(CurveKind.IMPLICIT, expression("(" + parts[0] + ")-(" + parts[1] + ")"))
    }

    fun json() = JSONObject().put("Kind", kind.ordinal).put("Formula", formula).put("SecondFormula", second)
        .put("XMin", xMin).put("XMax", xMax).put("YMin", yMin).put("YMax", yMax)
        .put("TMin", tMin).put("TMax", tMax).put("A", a).put("B", b).put("C", c)
        .put("IncludeAxes", axes).toString()

    companion object {
        const val WIDTH = 640.0
        const val HEIGHT = 480.0
        val frame = Bounds(0.0, 0.0, WIDTH, HEIGHT)
        fun parse(text: String): PlotDefinition {
            require(text.length in 1..MAX_DEFINITION && text.count { it == '{' || it == '[' } == 1)
            val root = JSONObject(text)
            return PlotDefinition(PlotKind.entries[root.getInt("Kind")], root.getString("Formula"),
                root.optString("SecondFormula", ""), root.getDouble("XMin"), root.getDouble("XMax"),
                root.getDouble("YMin"), root.getDouble("YMax"), root.optDouble("TMin", 0.0),
                root.optDouble("TMax", 2 * PI), root.optDouble("A", 1.0),
                root.optDouble("B", 0.0), root.optDouble("C", 0.0), root.optBoolean("IncludeAxes", true))
                .also { it.validate() }
        }
        val examples by lazy {
            listOf(PlotDefinition(), PlotDefinition(formula = "y=a*sin(x+b)+c", a = 3.0),
                PlotDefinition(formula = "y=a/x", a = 5.0), PlotDefinition(formula = "x²+y²=a²", a = 5.0),
                PlotDefinition(formula = "x=y²-a", a = 4.0),
                PlotDefinition(PlotKind.PARAMETRIC, "x=a*cos(t)", "y=b*sin(t)", a = 7.0, b = 4.0),
                PlotDefinition(PlotKind.PARAMETRIC, "x=5*sin(3t)", "y=5*sin(4t)"),
                PlotDefinition(PlotKind.POLAR, "r=a*(1+cos(t))", a = 4.0),
                PlotDefinition(PlotKind.POLAR, "r=a*cos(b*t)", a = 6.0, b = 3.0))
        }
    }
}

internal data class PlotProgram(val kind: CurveKind, val first: MathExpression, val second: MathExpression? = null)
