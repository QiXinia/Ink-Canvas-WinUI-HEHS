package hehs.inkcanvas.qiqi.geometry

import hehs.inkcanvas.qiqi.geometry.PlotDefinition.Companion.HEIGHT
import hehs.inkcanvas.qiqi.geometry.PlotDefinition.Companion.WIDTH
import java.util.concurrent.CancellationException
import kotlin.math.abs
import kotlin.math.cos
import kotlin.math.max
import kotlin.math.min
import kotlin.math.roundToLong
import kotlin.math.sin

internal data class PlotMesh(
    val paths: List<List<Point>>, val evaluations: Int, val limited: Boolean
) {
    val empty get() = paths.isEmpty()
}

/** Adaptive 640×480 sampling and marching squares use the same budgets and tolerances as PlotSampler.cs. */
internal class PlotSampler(private val definition: PlotDefinition) {
    private val code = definition.compile()
    private val first = code.first.Evaluator()
    private val second = code.second?.Evaluator()
    private val paths = mutableListOf<List<Point>>()
    private val current = mutableListOf<Point>()
    private val segments = mutableListOf<Pair<Point, Point>>()
    private var evaluations = 0
    private var points = 0
    private var limited = false

    private class BudgetExceeded : RuntimeException()

    fun compute(): PlotMesh {
        try {
            when (code.kind) {
                CurveKind.IMPLICIT -> implicit()
                CurveKind.Y -> sample(definition.xMin, definition.xMax)
                CurveKind.X -> sample(definition.yMin, definition.yMax)
                else -> sample(definition.tMin, definition.tMax)
            }
        } catch (_: BudgetExceeded) {
            limited = true
        }
        flush()
        return PlotMesh(paths, evaluations, limited)
    }

    private fun eval(e: MathExpression.Evaluator, x: Double, y: Double, t: Double): Double {
        if ((evaluations and 255) == 0 && Thread.currentThread().isInterrupted) throw CancellationException()
        if (evaluations >= 220_000) throw BudgetExceeded()
        evaluations++
        return e.value(x, y, t, definition.a, definition.b, definition.c)
    }

    private fun sample(start: Double, end: Double) {
        var a = curve(start)
        for (i in 1..128) {
            val next = start + (end - start) * i / 128
            val b = curve(next)
            refine(start + (end - start) * (i - 1) / 128, a, next, b, 0)
            a = b
        }
    }

    private fun curve(t: Double): Point = when (code.kind) {
        CurveKind.Y -> definition.screen(t, eval(first, t, 0.0, 0.0))
        CurveKind.X -> definition.screen(eval(first, 0.0, t, 0.0), t)
        CurveKind.PARAMETRIC -> definition.screen(eval(first, 0.0, 0.0, t), eval(checkNotNull(second), 0.0, 0.0, t))
        else -> {
            val r = eval(first, 0.0, 0.0, t)
            definition.screen(r * cos(t), r * sin(t))
        }
    }

    private fun Point.finite() = x.isFinite() && y.isFinite()

    private fun refine(t0: Double, a: Point, t1: Double, b: Point, depth: Int) {
        val middle = (t0 + t1) * .5
        val c = curve(middle)
        val finite = a.finite() && b.finite() && c.finite()
        if (finite && (maxOf(a.x, b.x, c.x) < -2 || minOf(a.x, b.x, c.x) > WIDTH + 2 ||
            maxOf(a.y, b.y, c.y) < -2 || minOf(a.y, b.y, c.y) > HEIGHT + 2)) {
            flush()
            return
        }
        var error = if (finite) c.distance(a.near(b, .5)) else Double.POSITIVE_INFINITY
        if (finite && error <= .55 && depth == 0) {
            val fraction = .38196601125
            val check = curve(t0 + (t1 - t0) * fraction)
            error = if (check.finite()) max(error, check.distance(a.near(b, fraction))) else Double.POSITIVE_INFINITY
        }
        if (!finite || error > .55) {
            if (depth < 10) {
                refine(t0, a, middle, c, depth + 1)
                refine(middle, c, t1, b, depth + 1)
            } else {
                if (finite) limited = true
                flush()
            }
            return
        }
        clipped(a, b)
    }

    private fun clipped(a: Point, b: Point) {
        val d = b - a
        var enter = 0.0
        var exit = 1.0
        fun clip(direction: Double, offset: Double): Boolean {
            if (abs(direction) < 1e-15) return offset >= 0.0
            val ratio = offset / direction
            if (direction < 0) enter = max(enter, ratio) else exit = min(exit, ratio)
            return enter <= exit
        }
        if (!clip(-d.x, a.x) || !clip(d.x, WIDTH - a.x) || !clip(-d.y, a.y) || !clip(d.y, HEIGHT - a.y)) {
            flush()
            return
        }
        val first = a.near(b, enter)
        val last = a.near(b, exit)
        val delta = current.lastOrNull()?.minus(first)
        if (delta == null || delta.dot(delta) > .001) {
            flush()
            append(first)
        }
        val span = last - current.last()
        if (span.dot(span) > 1e-10) append(last)
        if (exit < 1.0) flush()
    }

    private fun append(point: Point) {
        if (points >= 32_000) throw BudgetExceeded()
        points++
        current += point
    }

    private fun flush() {
        if (current.size > 1) paths += current.toList()
        current.clear()
    }

    private fun field(u: Double, v: Double) = eval(first, definition.xMin + u * definition.xRange / WIDTH,
        definition.yMax - v * definition.yRange / HEIGHT, 0.0)

    private fun implicit() {
        val columns = 256
        val rows = 192
        val step = WIDTH / columns
        var previous = DoubleArray(columns + 1) { field(it * step, 0.0) }
        val crossings = ArrayList<Point>(4)
        val values = DoubleArray(4)
        for (j in 0 until rows) {
            val top = j * step
            val bottom = top + step
            val next = DoubleArray(columns + 1) { field(it * step, bottom) }
            for (i in 0 until columns) {
                values[0] = previous[i]
                values[1] = previous[i + 1]
                values[2] = next[i + 1]
                values[3] = next[i]
                val sign = values[0] >= 0
                if ((values[1] >= 0) == sign && (values[2] >= 0) == sign && (values[3] >= 0) == sign) continue
                val x = i * step
                val corners = arrayOf(Point(x, top), Point(x + step, top), Point(x + step, bottom), Point(x, bottom))
                crossings.clear()
                for (edge in 0..3) {
                    val other = (edge + 1) % 4
                    val a = values[edge]
                    val b = values[other]
                    if (!a.isFinite() || !b.isFinite() || (a >= 0) == (b >= 0)) continue
                    root(corners[edge], a, corners[other], b)?.let { crossings += it }
                }
                if (crossings.size == 2) segment(crossings[0], crossings[1])
                if (crossings.size == 4) {
                    if ((field(x + step / 2, top + step / 2) >= 0) == sign) {
                        segment(crossings[0], crossings[1])
                        segment(crossings[2], crossings[3])
                    } else {
                        segment(crossings[0], crossings[3])
                        segment(crossings[1], crossings[2])
                    }
                }
            }
            previous = next
        }
        stitch()
    }

    private fun root(p: Point, fp: Double, q: Point, fq: Double): Point? {
        val tolerance = max(1e-10, min(abs(fp), abs(fq)) * 1e-5)
        var a = p
        var b = q
        var fa = fp
        var fb = fq
        repeat(12) { attempt ->
            val guard = if (attempt > 2) .05 else 0.0
            val point = a.near(b, (fa / (fa - fb)).coerceIn(guard, 1 - guard))
            val f = field(point.x, point.y)
            if (!f.isFinite()) return null
            if (abs(f) <= tolerance) return point
            if ((f >= 0) == (fa >= 0)) {
                a = point
                fa = f
            } else {
                b = point
                fb = f
            }
        }
        return null
    }

    private fun segment(a: Point, b: Point) {
        if (segments.size >= 16_000) throw BudgetExceeded()
        if (a.distance(b) > 1e-6) segments += a to b
    }

    private fun key(p: Point) = ((p.x * 1024).roundToLong() shl 32) or (p.y * 1024).roundToLong()
    private fun stitch() {
        val adjacent = linkedMapOf<Long, MutableList<Int>>()
        for ((i, segment) in segments.withIndex()) {
            adjacent.getOrPut(key(segment.first)) { ArrayList() }.add(i)
            adjacent.getOrPut(key(segment.second)) { ArrayList() }.add(i)
        }
        val used = BooleanArray(segments.size)
        fun trace(first: Int, start: Long) {
            var i = first
            var cursor = start
            while (!used[i]) {
                used[i] = true
                val pair = segments[i]
                val forward = key(pair.first) == cursor
                val point = if (forward) pair.second else pair.first
                if (current.isEmpty()) append(if (forward) pair.first else pair.second)
                append(point)
                cursor = key(point)
                if (cursor == start) break
                i = adjacent[cursor]?.firstOrNull { !used[it] } ?: break
            }
            flush()
        }
        for ((key, list) in adjacent) if (list.size != 2) for (i in list) if (!used[i]) trace(i, key)
        for (i in segments.indices) if (!used[i]) trace(i, key(segments[i].first))
    }
}
