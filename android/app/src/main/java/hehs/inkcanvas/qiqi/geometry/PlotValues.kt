package hehs.inkcanvas.qiqi.geometry

import kotlin.math.*

/** Tabulate the same compiled equations used by the plotter, including implicit residuals. */
internal class PlotValues(private val def: PlotDefinition) {
    private val program = def.compile()
    private val first = program.first.Evaluator()
    private val second = program.second?.Evaluator()
    private val kind get() = program.kind
    val variable get() = when (kind) {
        CurveKind.X -> "y"
        CurveKind.Y, CurveKind.IMPLICIT -> "x"
        else -> "t"
    }
    val implicit get() = kind == CurveKind.IMPLICIT
    val min get() = when (variable) { "x" -> def.xMin; "y" -> def.yMin; else -> def.tMin }
    val max get() = when (variable) { "x" -> def.xMax; "y" -> def.yMax; else -> def.tMax }

    private fun MathExpression.Evaluator.at(x: Double = 0.0, y: Double = 0.0, t: Double = 0.0) =
        value(x, y, t, def.a, def.b, def.c)

    fun sample(n: Double, y: Double = 0.0) = when (kind) {
        CurveKind.X -> Point(first.at(y = n), n)
        CurveKind.Y -> Point(n, first.at(x = n))
        CurveKind.PARAMETRIC -> Point(first.at(t = n), checkNotNull(second).at(t = n))
        CurveKind.POLAR -> Point(cos(n), sin(n)) * first.at(t = n)
        CurveKind.IMPLICIT -> Point(n, first.at(n, y))
    }

    fun table(start: Double, stop: Double, step: Double, y: Double): List<Pair<Double, Point>> {
        require(listOf(start, stop, step, y).all { abs(it) <= LIMIT * 2 })
        require(stop >= start && step > 0)
        val count = floor((stop - start) / step + 1e-9)
        require(count < 256)
        return List(1 + count.toInt()) {
            val n = start + it * step
            n to sample(n, y)
        }
    }

    /** Return the nearest sampled parameter for plots with no unique x -> t mapping. */
    fun probe(p: Point): String {
        val position = "x = " + number(p.x) + "   y = " + number(p.y)
        return when (kind) {
            CurveKind.Y -> "x = " + number(p.x) + "   y = " + number(sample(p.x).y)
            CurveKind.X -> "y = " + number(p.y) + "   x = " + number(sample(p.y).x)
            CurveKind.IMPLICIT -> position + "   F = " + number(first.at(p.x, p.y))
            else -> {
                val target = def.screen(p.x, p.y)
                var nearest = Double.POSITIVE_INFINITY
                var t = def.tMin
                for (i in 0..320) {
                    val v = def.tMin + i * (def.tMax - def.tMin) / 320
                    val q = sample(v)
                    val distance = def.screen(q.x, q.y).distance(target)
                    if (distance < nearest) { nearest = distance; t = v }
                }
                if (!nearest.isFinite()) position else {
                    val q = sample(t)
                    "t ≈ " + number(t, 6) + "  (" + number(q.x, 6) + ", " + number(q.y, 6) + ")"
                }
            }
        }
    }
}
