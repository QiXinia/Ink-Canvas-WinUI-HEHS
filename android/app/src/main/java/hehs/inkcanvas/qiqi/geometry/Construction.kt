package hehs.inkcanvas.qiqi.geometry

import hehs.inkcanvas.qiqi.board.Affine
import hehs.inkcanvas.qiqi.board.Box
import hehs.inkcanvas.qiqi.board.Vec
import java.util.ArrayDeque
import kotlin.math.abs
import kotlin.math.hypot
import kotlin.math.max
import kotlin.math.min
import kotlin.math.round
import org.json.JSONArray
import org.json.JSONObject

/** Provider names and the serialized definition are shared with the Windows and Harmony editors. */
internal const val CONSTRUCTION_PROVIDER = "inkcanvas.harmony.geometry-construction"
internal const val PLOT_PROVIDER = "inkcanvas.analytic-geometry"
internal const val MAX_DEFINITION = 16_000
internal const val LIMIT = 1e8
internal const val EPS = 1e-8

internal data class Point(val x: Double, val y: Double) {
    operator fun plus(p: Point) = Point(x + p.x, y + p.y)
    operator fun minus(p: Point) = Point(x - p.x, y - p.y)
    operator fun times(n: Double) = Point(x * n, y * n)
    fun dot(p: Point) = x * p.x + y * p.y
    fun cross(p: Point) = x * p.y - y * p.x
    fun normal() = Point(-y, x)
    fun length() = hypot(x, y)
    fun unit() = this * (1 / length())
    fun distance(p: Point) = hypot(x - p.x, y - p.y)
    fun near(p: Point, t: Double) = this + (p - this) * t
    fun valid() = abs(x) <= LIMIT && abs(y) <= LIMIT
    fun rounded() = Point(round(x * 1000) / 1000, round(y * 1000) / 1000)
    fun vec() = Vec(x.toFloat(), y.toFloat())
    companion object { val ZERO = Point(0.0, 0.0) }
}

/** Use Double up to the final ink coordinates so translated GeoGebra data retains small offsets. */
internal data class Placement(
    val a: Double, val b: Double, val c: Double, val d: Double, val x: Double, val y: Double
) {
    operator fun invoke(p: Point) = Point(a * p.x + c * p.y + x, b * p.x + d * p.y + y)
    fun after(frame: Affine?) = if (frame == null) this else Placement(
        a * frame.a + b * frame.c, a * frame.b + b * frame.d,
        c * frame.a + d * frame.c, c * frame.b + d * frame.d,
        x * frame.a + y * frame.c + frame.x, x * frame.b + y * frame.d + frame.y)
    fun valid() = listOf(a, b, c, d, x, y).all { abs(it) < 1e14 } && abs(a * d - b * c) >= 1e-16
    fun json(): JSONArray = JSONArray(listOf(a, b, c, d, x, y))
    fun affine() = Affine(a.toFloat(), b.toFloat(), c.toFloat(), d.toFloat(), x.toFloat(), y.toFloat())

    companion object {
        fun fit(bounds: Bounds, target: Box, fraction: Double, invertY: Boolean): Placement {
            val sx = target.width * fraction / max(4.0, bounds.right - bounds.left)
            val sy = target.height * fraction / max(4.0, bounds.high - bounds.low)
            val scale = min(sx, sy)
            val vertical = if (invertY) -scale else scale
            return Placement(scale, 0.0, 0.0, vertical, target.center.x - bounds.center.x * scale,
                target.center.y - bounds.center.y * vertical)
        }
        fun from(m: Affine) = Placement(m.a.toDouble(), m.b.toDouble(), m.c.toDouble(),
            m.d.toDouble(), m.x.toDouble(), m.y.toDouble())
    }
}

internal data class Bounds(val left: Double, val low: Double, val right: Double, val high: Double) {
    val center get() = Point((left + right) / 2, (low + high) / 2)
    val extent get() = max(4.0, hypot(right - left, high - low)) * 1.2
    fun include(p: Point, r: Double) = Bounds(min(left, p.x - r), min(low, p.y - r),
        max(right, p.x + r), max(high, p.y + r))
}

internal data class GeoItem(
    val label: String, val kind: String, val inputs: List<String> = emptyList(),
    val visible: Boolean = true, val pos: Point = Point.ZERO, val branch: Int = 0
) {
    val free get() = kind == "point" && inputs.isEmpty()
    val point get() = kind in pointKinds
    companion object {
        private val pointKinds = setOf("point", "center", "midpoint", "intersection", "centroid",
            "closest", "reflect", "translate", "rotate", "dilate")
    }
}

internal data class Construction(
    val nodes: List<GeoItem> = emptyList(), val skipped: Int = 0, val placement: Placement? = null
) {
    val names by lazy { nodes.associateBy { it.label } }
    val scene by lazy { ConstructionSolver.solve(this) }

    fun json(): String {
        val points = JSONArray()
        val shapes = JSONArray()
        for (item in nodes) {
            val value = JSONObject().put("label", item.label).put("inputs", JSONArray(item.inputs)).put("visible", item.visible)
            if (item.point) {
                value.put("x", item.pos.x).put("y", item.pos.y)
                if (!item.free) value.put("kind", item.kind)
                if (item.branch != 0) value.put("branch", item.branch)
                points.put(value)
            } else shapes.put(value.put("kind", item.kind))
        }
        val root = JSONObject().put("points", points).put("shapes", shapes).put("skipped", skipped)
        if (placement != null) root.put("placement", placement.json())
        return root.toString()
    }

    fun nextLabel(point: Boolean): String {
        for (i in 0..nodes.size) {
            val name = ((if (point) 'A' else 'a') + i % 26).toString() + if (i < 26) "" else (i / 26).toString()
            if (name !in names) return name
        }
        error("No free geometry label")
    }

    fun move(label: String, to: Point): Construction {
        if (!to.valid() || names[label]?.free != true) return this
        return copy(nodes = nodes.map { if (it.label == label) it.copy(pos = to) else it })
    }

    fun toggle(label: String) = copy(nodes = nodes.map {
        if (it.label == label) it.copy(visible = !it.visible) else it
    })

    fun without(label: String): Construction {
        val removed = mutableSetOf(label)
        do {
            val count = removed.size
            for (item in nodes) if (item.inputs.any(removed::contains)) removed += item.label
        } while (removed.size > count)
        return copy(nodes = nodes.filterNot { it.label in removed })
    }

    companion object {
        fun triangle() = Construction(listOf(
            GeoItem("A", "point", pos = Point(-2.0, -1.0)), GeoItem("B", "point", pos = Point(2.0, -1.0)),
            GeoItem("C", "point", pos = Point(0.0, 2.0)), GeoItem("M", "midpoint", listOf("A", "B")),
            GeoItem("ABC", "polygon", listOf("A", "B", "C")), GeoItem("CM", "segment", listOf("C", "M"))
        ))

        private fun label(value: Any): String {
            require(value is String && value.isNotBlank() && value.length <= 128 && value.none { it.isISOControl() })
            return value
        }

        fun parse(text: String, frame: Affine? = null): Construction {
            require(text.length in 1..MAX_DEFINITION)
            // Definitions can originate in another application's document. Check the maximum
            // container depth before letting the recursive Android JSON parser read it.
            var level = 0
            var quoted = false
            var escaped = false
            for (ch in text) {
                if (escaped) escaped = false
                else if (quoted && ch == '\\') escaped = true
                else if (ch == '"') quoted = !quoted
                else if (!quoted) when (ch) {
                    '[', '{' -> require(++level <= 8)
                    ']', '}' -> require(--level >= 0)
                    '\'', '#', '/' -> throw IllegalArgumentException("Malformed geometry JSON")
                }
            }
            require(!quoted && level == 0)
            val obj = JSONObject(text)
            val points = obj.getJSONArray("points")
            val shapes = obj.getJSONArray("shapes")
            val skipped = (obj.get("skipped") as Number).toDouble()
            require(skipped in 0.0..Int.MAX_VALUE.toDouble() && skipped % 1 == 0.0)
            require(points.length() > 0 && points.length() + shapes.length() <= 1500)
            val nodes = ArrayList<GeoItem>()
            val names = HashSet<String>()
            fun read(items: JSONArray, point: Boolean) {
                for (i in 0 until items.length()) {
                    val value = items.getJSONObject(i)
                    val key = label(value.get("label"))
                    val visible = value.get("visible")
                    require(names.add(key) && visible is Boolean)
                    val array = value.getJSONArray("inputs")
                    require(array.length() <= 128)
                    val inputs = List(array.length()) { label(array.get(it)) }
                    val kind = if (point && !value.has("kind")) {
                        if (inputs.isEmpty()) "point" else "midpoint"
                    } else label(value.get("kind"))
                    val branch = if (value.has("branch")) (value.get("branch") as Number).toDouble() else 0.0
                    require(branch == 0.0 || branch == 1.0)
                    val pos = if (point) Point((value.get("x") as Number).toDouble(),
                        (value.get("y") as Number).toDouble()) else Point.ZERO
                    require(pos.valid())
                    val item = GeoItem(key, kind, inputs, visible, pos, branch.toInt())
                    require(item.point == point)
                    nodes.add(item)
                }
            }
            read(points, true)
            read(shapes, false)
            val placement = if (!obj.has("placement")) null else {
                val values = obj.getJSONArray("placement")
                require(values.length() == 6)
                fun n(i: Int) = (values.get(i) as Number).toDouble()
                Placement(n(0), n(1), n(2), n(3), n(4), n(5)).also { require(it.valid()) }
                    .after(frame).also { require(it.valid()) }
            }
            return Construction(nodes, skipped.toInt(), placement)
        }
    }
}

/** Immutable models make a whole point drag or slider gesture one history entry. */
internal class GeometryHistory<T>(initial: T) {
    private val back = ArrayDeque<T>()
    private val forward = ArrayDeque<T>()
    private var saved = initial
    var value = initial
        private set
    val dirty get() = value != saved
    val canUndo get() = back.isNotEmpty()
    val canRedo get() = forward.isNotEmpty()
    fun markSaved(model: T) { if (value == model) saved = model }
    fun reset(next: T) {
        back.clear()
        forward.clear()
        value = next
        saved = next
    }
    fun commit(next: T) {
        if (next == value) return
        back.addLast(value)
        if (back.size > 32) back.removeFirst()
        value = next
        forward.clear()
    }
    fun undo() {
        if (canUndo) { forward.addLast(value); value = back.removeLast() }
    }
    fun redo() {
        if (canRedo) { back.addLast(value); value = forward.removeLast() }
    }
}
