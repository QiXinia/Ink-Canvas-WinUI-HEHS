package hehs.inkcanvas.qiqi.board

import hehs.inkcanvas.qiqi.board.BoardShapeRecognizer.MIN_SIZE
import hehs.inkcanvas.qiqi.board.BoardShapeRecognizer.centroid
import hehs.inkcanvas.qiqi.board.BoardShapeRecognizer.cosAngle
import hehs.inkcanvas.qiqi.board.BoardShapeRecognizer.cross
import hehs.inkcanvas.qiqi.board.BoardShapeRecognizer.simplify
import kotlin.math.abs
import kotlin.math.max

/** Only combine a suffix of recent pen strokes. A corner in handwriting must not become axes. */
internal object BoardWireframe {
    data class Match(val shape: FittedShape, val count: Int)
    private data class Segment(val a: Vec, val b: Vec)

    fun match(strokes: List<List<Vec>>, options: InkToShapeOptions = InkToShapeOptions()): Match? {
        if (!options.enabled || (!options.axes && !options.cube) || strokes.size !in 2..13) return null
        val segments = mutableListOf<Segment>()
        var total = 0
        for (index in strokes.indices.reversed()) {
            val points = strokes[index]
            if (points.size !in 2..BoardShapeRecognizer.MAX_SAMPLES || points.any { !it.valid() }) return null
            total += points.size
            if (total > 8192) return null
            val simple = simplify(points, 4f, 30) ?: return null
            // Do not absorb a dot, short mark or unrelated curved text alongside earlier edges.
            val parts = simple.zipWithNext().filter { (u, v) -> u.distance(v) >= MIN_SIZE }
            if (parts.isEmpty() || parts.size != simple.lastIndex) return null
            segments.addAll(0, parts.map { (a, b) -> Segment(a, b) })
            if (segments.size > 30) return null
            if (index == strokes.lastIndex) continue
            val result = when {
                options.axes && segments.size == 2 -> axes(segments.first(), segments.last())
                options.cube && segments.size >= 12 -> cube(segments)
                else -> null
            }
            if (result != null) return Match(result, strokes.size - index)
        }
        return null
    }

    private fun axes(a: Segment, b: Segment): FittedShape? {
        val u = a.b - a.a
        val v = b.b - b.a
        if (abs(cosAngle(u, v)) > .15f) return null
        val diff = b.a - a.a
        val t = cross(diff, v) / cross(u, v)
        val s = cross(diff, u) / cross(u, v)
        if (t !in 0.12f..0.88f || s !in 0.12f..0.88f) return null
        return FittedShape(FittedKind.AXES, a.a + u * t, .95, listOf(a.a, a.b, b.a, b.b))
    }

    private fun cube(segments: List<Segment>): FittedShape? {
        val vertices = mutableListOf<Vec>()
        fun vertex(p: Vec): Int {
            val index = vertices.indexOfFirst { it.distance(p) < 8f }
            if (index >= 0) return index
            vertices += p
            return vertices.lastIndex
        }
        fun edge(a: Int, b: Int) = minOf(a, b) to maxOf(a, b)
        val edges = segments.mapTo(linkedSetOf()) { edge(vertex(it.a), vertex(it.b)) }
        if (vertices.size != 8 || edges.size != 12) return null
        if (vertices.indices.any { i -> edges.count { (a, b) -> i == a || i == b } != 3 }) return null
        // Three independent edge directions generate the ideal projection. Validate every edge,
        // not just the eight positions, before replacing any of the input strokes.
        val basis = edges.filter { it.first == 0 }.map { vertices[it.second] - vertices[0] }
        val ideal = List(8) { mask ->
            var point = vertices[0]
            for (axis in 0..2) if (mask and (1 shl axis) != 0) point += basis[axis]
            point
        }
        val tolerance = max(7f, basis.minOf { it.length() } * .12f)
        val mapping = ideal.map { p -> vertices.indexOfFirst { it.distance(p) < tolerance } }
        if (-1 in mapping || mapping.toSet().size != 8) return null
        for (mask in 0..7) for (axis in 0..2) {
            if (edge(mapping[mask], mapping[mask xor (1 shl axis)]) !in edges) return null
        }
        return FittedShape(FittedKind.CUBE, centroid(vertices), .93, ideal)
    }
}
