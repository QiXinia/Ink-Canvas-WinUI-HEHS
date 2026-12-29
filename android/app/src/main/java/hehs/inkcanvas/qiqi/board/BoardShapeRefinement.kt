package hehs.inkcanvas.qiqi.board

import hehs.inkcanvas.qiqi.board.BoardShapeRecognizer.cross
import hehs.inkcanvas.qiqi.board.BoardShapeRecognizer.dot
import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.atan2
import kotlin.math.cos
import kotlin.math.max
import kotlin.math.round
import kotlin.math.sin

/** Always drag from the original fit, so returning to the hold point restores the preview exactly. */
internal fun FittedShape.adjusted(anchor: Vec, pointer: Vec): FittedShape {
    if (anchor == pointer || !pointer.valid()) return this
    val delta = pointer - anchor
    if (kind == FittedKind.CIRCLE || kind == FittedKind.ELLIPSE) {
        val ratio = (pointer.distance(center) / max(1f, anchor.distance(center))).coerceIn(.1f, 10f)
        return copy(radiusX = radiusX * ratio, radiusY = radiusY * ratio)
    }
    val points = corners.toMutableList()
    val nearest = corners.indices.minBy { corners[it].distance(anchor) }
    when (kind) {
        FittedKind.LINE, FittedKind.TRIANGLE -> {
            points[nearest] += delta
            if (kind == FittedKind.LINE && points[0].distance(points[1]) < 1f) return this
            if (kind == FittedKind.TRIANGLE && abs(cross(points[1] - points[0], points[2] - points[0])) < 1f) return this
        }
        FittedKind.RECTANGLE, FittedKind.PARALLELOGRAM -> {
            val opposite = (nearest + 2) % 4
            val pivot = points[opposite]
            val i = (opposite + 1) % 4
            val j = (opposite + 3) % 4
            val u = points[i] - pivot
            val v = points[j] - pivot
            val target = points[nearest] + delta - pivot
            val det = cross(u, v)
            if (abs(det) < 1e-5f) return this
            val x = (cross(target, v) / det).coerceIn(.1f, 10f)
            val y = (cross(u, target) / det).coerceIn(.1f, 10f)
            points[i] = pivot + u * x
            points[j] = pivot + v * y
            points[nearest] = points[i] + v * y
            return copy(corners = points, center = (pivot + points[nearest]) * .5f)
        }
        FittedKind.AXES, FittedKind.CUBE -> {
            val box = BoardShapeRecognizer.enclosing(corners)
            val pivot = Vec(if (anchor.x > box.center.x) box.left else box.right,
                if (anchor.y > box.center.y) box.top else box.bottom)
            val before = anchor - pivot
            val scale = (dot(pointer - pivot, before) / max(1f, dot(before, before))).coerceIn(.1f, 10f)
            return copy(corners = points.map { pivot + (it - pivot) * scale }, center = pivot + (center - pivot) * scale)
        }
        else -> return this
    }
    return copy(corners = points)
}

private fun InkToShapeOptions.align(from: Vec, to: Vec, screen: Affine): Vec {
    if (!autoAlign || abs(screen.determinant) < 1e-8f) return to
    // Orient in display space, ignoring translation so a panned canvas cannot change the angle.
    val linear = screen.copy(x = 0f, y = 0f)
    val v = linear(to - from)
    val radians = atan2(v.y, v.x).toDouble()
    val target = round(radians / (PI / 4)) * (PI / 4)
    if (abs(radians - target) > angle.coerceIn(1, 12) * PI / 180) return to
    return from + linear.inverse()(Vec(cos(target).toFloat(), sin(target).toFloat()) * v.length())
}

/** The displayed paths are also the paths committed and exported to the other platforms. */
internal fun FittedShape.paths(options: InkToShapeOptions, screen: Affine, width: Float): List<List<Vec>> {
    val paths = when (kind) {
        FittedKind.LINE -> listOf(listOf(corners[0], options.align(corners[0], corners[1], screen)))
        FittedKind.CIRCLE -> shapePaths(kind.tool, center, center + Vec(radiusX, 0f), width)
        FittedKind.ELLIPSE -> {
            val radius = Vec(radiusX, radiusY)
            shapePaths(kind.tool, center - radius, center + radius, width)
        }
        FittedKind.CUBE -> buildList {
            for (mask in 0..7) for (axis in 0..2) {
                val bit = 1 shl axis
                if (mask and bit == 0) add(listOf(corners[mask], corners[mask or bit]))
            }
        }
        FittedKind.AXES -> listOf(0, 2).flatMap { i ->
            val end = options.align(corners[i], corners[i + 1], screen)
            shapePaths(InkTool.ARROW, corners[i], end, width)
        }
        FittedKind.TRIANGLE -> listOf(corners + corners.first())
        FittedKind.PARALLELOGRAM, FittedKind.RECTANGLE -> {
            val end = options.align(corners[0], corners[1], screen)
            val aligned = if (end == corners[1]) corners else {
                val a = corners[1] - corners[0]
                val b = end - corners[0]
                val rotate = Affine.about(center, Affine.rotate(atan2(b.y, b.x) - atan2(a.y, a.x)))
                corners.map { rotate(it) }
            }
            listOf(aligned + aligned.first())
        }
    }
    return if (paths.all { it.size >= 2 && it.all(Vec::valid) }) paths else emptyList()
}
