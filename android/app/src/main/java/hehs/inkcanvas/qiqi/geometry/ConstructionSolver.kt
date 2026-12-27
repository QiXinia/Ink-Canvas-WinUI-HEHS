package hehs.inkcanvas.qiqi.geometry

import java.util.ArrayDeque
import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.cos
import kotlin.math.max
import kotlin.math.min
import kotlin.math.sin
import kotlin.math.sqrt

internal data class GeoPath(val kind: String, val vertices: List<Point>, val radius: Double = 0.0) {
    val start get() = vertices[0]
    val end get() = vertices[1]
    val delta get() = end - start
    val linear get() = kind == "line" || kind == "ray" || kind == "segment" || kind == "vector"
    private fun constrain(t: Double) = when (kind) {
        "line" -> t
        "ray" -> max(0.0, t)
        else -> t.coerceIn(0.0, 1.0)
    }

    fun project(p: Point) = (p - start).dot(delta) / delta.dot(delta)
    fun onPath(t: Double) = abs(constrain(t) - t) < EPS
    fun closest(p: Point): Point? = when {
        linear -> start.near(end, constrain(project(p)))
        kind == "circle" && p.distance(start) > EPS -> start.near(p, radius / p.distance(start))
        else -> null
    }

    fun centroid(): Point? {
        if (kind != "polygon") return null
        var twiceArea = 0.0
        var weighted = Point.ZERO
        for (i in 1 until vertices.lastIndex) {
            val a = vertices[i]
            val b = vertices[i + 1]
            val cross = (a - start).cross(b - start)
            twiceArea += cross
            weighted += (start + a + b) * cross
        }
        return if (abs(twiceArea) > EPS) weighted * (1 / (3 * twiceArea)) else null
    }

    /** Infinite-line extension and arrow heads are drawing details, never dependencies. */
    fun paths(extent: Double): List<List<Point>> = when (kind) {
        "circle" -> listOf(List(97) {
            val a = 2 * PI * (it % 96) / 96
            start + Point(cos(a), sin(a)) * radius
        })
        "polygon" -> listOf(vertices + start)
        "segment", "polyline" -> listOf(vertices)
        "vector" -> {
            val head = delta.unit() * min(delta.length() * .25, extent * .045)
            val wing = head.normal() * .45
            listOf(vertices, listOf(end - head + wing, end, end - head - wing))
        }
        else -> {
            val extension = delta.unit() * extent
            listOf(listOf(if (kind == "ray") start else start - extension, start + extension))
        }
    }
}

internal data class GeometryScene(
    val points: Map<String, Point>, val paths: Map<String, GeoPath>, val unresolved: Int, val bounds: Bounds
) {
    val contours by lazy { paths.mapValues { it.value.paths(bounds.extent) } }
}

internal object ConstructionSolver {
    /** A failed prerequisite never becomes an implied point at (0,0). Cycles stay unresolved. */
    fun solve(model: Construction): GeometryScene {
        val points = mutableMapOf<String, Point>()
        val shapes = mutableMapOf<String, GeoPath>()
        val waiting = mutableMapOf<String, MutableList<Int>>()
        val pending = IntArray(model.nodes.size)
        val ready = ArrayDeque<Int>()
        for ((i, node) in model.nodes.withIndex()) {
            for (name in node.inputs) {
                if (!model.names.containsKey(name)) continue
                waiting.getOrPut(name) { ArrayList() }.add(i)
                pending[i]++
            }
            if (pending[i] == 0) ready.addLast(i)
        }
        var bounds = Bounds(Double.POSITIVE_INFINITY, Double.POSITIVE_INFINITY,
            Double.NEGATIVE_INFINITY, Double.NEGATIVE_INFINITY)
        while (ready.isNotEmpty()) {
            val item = model.nodes[ready.removeFirst()]
            if (item.point) {
                val p = point(item, points, shapes)?.takeIf(Point::valid) ?: continue
                points[item.label] = p
                if (item.visible) bounds = bounds.include(p, 0.0)
            } else {
                val path = shape(item, points, shapes)?.takeIf { it.vertices.all(Point::valid) } ?: continue
                shapes[item.label] = path
                if (item.visible) for (p in path.vertices) bounds = bounds.include(p, path.radius)
            }
            for (index in waiting[item.label].orEmpty()) if (--pending[index] == 0) ready += index
        }
        if (!bounds.left.isFinite()) bounds = Bounds(0.0, 0.0, 0.0, 0.0)
        return GeometryScene(points, shapes, model.nodes.size - points.size - shapes.size, bounds)
    }

    private fun line(a: Point, b: Point, kind: String = "line") =
        if (a.distance(b) > EPS) GeoPath(kind, listOf(a, b)) else null

    private fun circle(origin: Point, radius: Double) =
        if (radius > EPS && radius <= LIMIT) GeoPath("circle", listOf(origin), radius) else null

    private fun circumcircle(a: Point, b: Point, c: Point): GeoPath? {
        val x = b - a
        val y = c - a
        val cross = 2 * x.cross(y)
        if (abs(cross) <= EPS * x.length() * y.length()) return null
        val v = (x.normal() * y.dot(y) - y.normal() * x.dot(x)) * (1 / cross)
        return circle(a + v, v.length())
    }

    private fun shape(item: GeoItem, points: Map<String, Point>, paths: Map<String, GeoPath>): GeoPath? {
        val args = item.inputs
        val first = args.firstOrNull() ?: return null
        val second = args.getOrNull(1)
        val b = points[second]
        if (item.kind == "bisector") {
            val segment = if (args.size == 1) paths[first]?.takeIf { it.kind == "segment" } else null
            val start = segment?.start ?: points[first] ?: return null
            val end = segment?.end ?: b ?: return null
            val mid = start.near(end, .5)
            return line(mid, mid + (end - start).normal())
        }
        val a = points[first] ?: return null
        val c = points[args.getOrNull(2)]
        return when (item.kind) {
            "circle" -> if (args.size == 3) circumcircle(a, b ?: return null, c ?: return null) else {
                val segment = paths[second]?.takeIf { it.kind == "segment" }
                val radius = segment?.delta?.length() ?: b?.distance(a) ?: second?.let(::coordinate) ?: return null
                circle(a, radius)
            }
            "polygon", "polyline" -> {
                if (args.size < if (item.kind == "polygon") 3 else 2) return null
                GeoPath(item.kind, args.map { points[it] ?: return null })
            }
            "angleBisector" -> {
                if (b == null || c == null || min(b.distance(a), b.distance(c)) <= EPS) return null
                line(b, b + (a - b).unit() + (c - b).unit())
            }
            "line", "parallel", "perpendicular" -> {
                if (item.kind == "line" && b != null) return line(a, b)
                val base = paths[second]?.takeIf { it.linear } ?: return null
                val delta = if (item.kind == "perpendicular") base.delta.normal() else base.delta
                line(a, a + delta)
            }
            "vector" -> if (args.size == 1) line(Point.ZERO, a, "vector") else line(a, b ?: return null, "vector")
            "segment", "ray" -> line(a, b ?: return null, item.kind)
            else -> null
        }
    }

    private fun point(item: GeoItem, points: Map<String, Point>, paths: Map<String, GeoPath>): Point? {
        val args = item.inputs
        if (item.free) return item.pos
        val first = args.firstOrNull() ?: return null
        val second = args.getOrNull(1)
        val a = points[first]
        val b = points[second]
        val path = paths[first]
        val other = paths[second]
        return when (item.kind) {
            "midpoint" -> if (args.size == 1 && path?.kind == "segment") path.start.near(path.end, .5)
                else a?.near(b ?: return null, .5)
            "center" -> path?.takeIf { it.kind == "circle" }?.start
            "centroid" -> path?.centroid()
            "intersection" -> intersect(path ?: return null, other ?: return null, item.branch)
            "closest" -> path?.closest(b ?: return null)
            "translate" -> if (other?.kind == "vector") a?.plus(other.delta) else null
            "reflect" -> {
                if (a == null) return null
                val foot = b ?: other?.takeIf { it.linear }?.let { it.start.near(it.end, it.project(a)) } ?: return null
                a.near(foot, 2.0)
            }
            "rotate", "dilate" -> {
                if (a == null || second == null) return null
                val center = if (args.size > 2) points[args[2]] ?: return null else Point.ZERO
                val degrees = item.kind == "rotate" && second.endsWith('°')
                val n = coordinate(if (degrees) second.dropLast(1) else second) ?: return null
                if (item.kind == "dilate") return center.near(a, n)
                val angle = if (degrees) n * PI / 180 else n
                val delta = a - center
                center + delta * cos(angle) + delta.normal() * sin(angle)
            }
            else -> null
        }
    }

    private fun intersect(left: GeoPath, right: GeoPath, branch: Int): Point? {
        val a = left.start
        val c = right.start
        if (left.linear && right.linear) {
            val cross = left.delta.cross(right.delta)
            if (branch > 0 || abs(cross) < EPS * left.delta.length() * right.delta.length()) return null
            val t = (c - a).cross(right.delta) / cross
            val u = (c - a).cross(left.delta) / cross
            return if (left.onPath(t) && right.onPath(u)) a.near(left.end, t) else null
        }
        if (left.kind == "circle" && right.linear) return intersect(right, left, branch)
        if (right.kind != "circle") return null
        val r = right.radius
        if (left.linear) {
            val t = left.project(c)
            val dist = left.start.near(left.end, t).distance(c)
            if (dist > r + EPS || (branch > 0 && abs(dist - r) <= EPS)) return null
            val d = sqrt(max(0.0, (r - dist) * (r + dist))) / left.delta.length()
            val k = if (branch == 0) t - d else t + d
            return if (left.onPath(k)) left.start.near(left.end, k) else null
        }
        if (left.kind != "circle") return null
        val d = a.distance(c)
        val s = left.radius
        if (d <= EPS || d > s + r + EPS || d < abs(s - r) - EPS) return null
        val axial = (d * d + (s - r) * (s + r)) / (2 * d)
        val height = sqrt(max(0.0, (s + axial) * (s - axial)))
        if (branch > 0 && height <= EPS) return null
        val k = if (branch == 0) height / d else -height / d
        return a.near(c, axial / d) + (c - a).normal() * k
    }

    private val decimal = Regex("[+-]?(?:[0-9]+[.]?[0-9]*|[.][0-9]+)(?:[Ee][+-]?[0-9]+)?")
    fun coordinate(text: String): Double? {
        val value = text.trim()
        if (value.length > 128 || !decimal.matches(value)) return null
        return value.toDoubleOrNull()?.takeIf { abs(it) <= LIMIT }
    }
}
