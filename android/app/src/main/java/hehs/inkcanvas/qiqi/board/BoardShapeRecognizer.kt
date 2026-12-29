package hehs.inkcanvas.qiqi.board

import kotlin.math.abs
import kotlin.math.max
import kotlin.math.sqrt

/** Kind numbers match RecognitionResult in InkCanvas.Core and parity/vectors/recognizer.json. */
internal enum class FittedKind(val wire: Int, val tool: InkTool) {
    LINE(1, InkTool.LINE), CIRCLE(2, InkTool.CENTER_CIRCLE), ELLIPSE(3, InkTool.ELLIPSE),
    TRIANGLE(4, InkTool.TRIANGLE), RECTANGLE(5, InkTool.RECTANGLE),
    PARALLELOGRAM(6, InkTool.PARALLELOGRAM), CUBE(7, InkTool.CUBE), AXES(8, InkTool.COORDINATE_BOTH),
}

internal data class FittedShape(
    val kind: FittedKind, val center: Vec, val confidence: Double, val corners: List<Vec> = emptyList(),
    val radiusX: Float = 0f, val radiusY: Float = 0f,
)

internal data class InkToShapeOptions(
    val enabled: Boolean = true, val holdMillis: Int = 450, val roundShapes: Boolean = true,
    val polygons: Boolean = true, val cube: Boolean = true, val axes: Boolean = true,
    val autoAlign: Boolean = false, val angle: Int = 5,
) {
    fun permits(kind: FittedKind) = enabled && when (kind) {
        FittedKind.LINE -> true
        FittedKind.CIRCLE, FittedKind.ELLIPSE -> roundShapes
        FittedKind.TRIANGLE, FittedKind.RECTANGLE, FittedKind.PARALLELOGRAM -> polygons
        FittedKind.CUBE -> cube
        FittedKind.AXES -> axes
    }
}

internal object BoardShapeRecognizer {
    const val MIN_SIZE = 40f
    // A dwell can run on the UI thread. A long or excessively complex trace stays ordinary ink.
    const val MAX_SAMPLES = 4096

    fun recognize(strokes: List<List<Vec>>, roundOnly: Boolean = false): FittedShape? {
        if (strokes.isEmpty() || strokes.size > 13 || strokes.sumOf { it.size.toLong() } !in 8L..MAX_SAMPLES.toLong()) return null
        val points = if (strokes.size == 1) strokes.first() else strokes.flatten()
        if (points.any { !it.valid() }) return null
        var arc = 0f
        for (stroke in strokes) for (i in 1 until stroke.size) arc += stroke[i - 1].distance(stroke[i])
        if (arc < MIN_SIZE) return null
        val closed = points.first().distance(points.last()) < max(12f, arc * .18f)
        if (!closed && (roundOnly || strokes.size != 1)) return null
        val bounds = enclosing(points)
        if (max(bounds.width, bounds.height) < MIN_SIZE) return null
        val center = centroid(points)
        if (strokes.size == 1) line(points, center)?.let { return if (roundOnly) null else it }
        if (!closed) return null
        round(points, center, bounds)?.let { return it }
        if (roundOnly) return null
        val simplified = simplify(points, 6f) ?: return null
        val corners = mutableListOf<Vec>()
        for (i in 1 until simplified.lastIndex) {
            val p = simplified[i]
            if (cosAngle(p - simplified[i - 1], simplified[i + 1] - p) < .70710678f &&
                (corners.isEmpty() || corners.last().distance(p) > 20f)) corners += p
        }
        val kind = when (corners.size) {
            3 -> FittedKind.TRIANGLE
            4 -> FittedKind.RECTANGLE
            else -> return null
        }
        return FittedShape(kind, center, .8, corners)
    }

    fun held(points: List<Vec>): FittedShape? {
        if (points.size !in 2..MAX_SAMPLES || points.any { !it.valid() }) return null
        val sampled = sampleByDistance(points) ?: return null
        if (sampled.size < 8) return null
        val bounds = enclosing(sampled)
        if (max(bounds.width, bounds.height) < MIN_SIZE) return null
        val center = centroid(sampled)
        line(sampled, center)?.let { return it }
        if (sampled.first().distance(sampled.last()) > max(10f, (bounds.width + bounds.height) * .08f)) return null
        fittedPolygon(sampled, bounds)?.let { return it }
        return round(sampled, center, bounds)?.copy(center = bounds.center)
    }

    private fun line(points: List<Vec>, center: Vec): FittedShape? {
        var xx = 0.0
        var xy = 0.0
        var yy = 0.0
        for (p in points) {
            val dx = p.x.toDouble() - center.x
            val dy = p.y.toDouble() - center.y
            xx += dx * dx
            xy += dx * dy
            yy += dy * dy
        }
        val half = (xx + yy) / 2
        val disc = sqrt(max(0.0, half * half - xx * yy + xy * xy))
        val major = half + disc
        val length = 2 * sqrt(major / points.size)
        if (length < MIN_SIZE) return null
        val ratio = sqrt(max(0.0, half - disc) / points.size) / length
        if (ratio > .035) return null
        // Use the longer eigenvector to avoid losing nearly horizontal or vertical lines.
        val axis = if (xx > yy) Vec((major - yy).toFloat(), xy.toFloat()) else Vec(xy.toFloat(), (major - xx).toFloat())
        val unit = axis * (1f / axis.length()) * (if (xx > yy && xy < 0) -1f else 1f)
        var low = Float.POSITIVE_INFINITY
        var high = Float.NEGATIVE_INFINITY
        var deviation = 0f
        var progress = points.first()
        var path = 0f
        for (p in points) {
            val relative = p - center
            val t = dot(relative, unit)
            low = minOf(low, t)
            high = maxOf(high, t)
            deviation = max(deviation, abs(cross(relative, unit)))
            val step = progress.distance(p)
            if (step >= 3f) {
                path += step
                progress = p
            }
        }
        path += progress.distance(points.last())
        if (deviation > max(2.5f, (high - low) * .02f) || path <= 0f ||
            points.first().distance(points.last()) / path < .97f) return null
        return FittedShape(FittedKind.LINE, center, 1 - ratio, listOf(center + unit * low, center + unit * high))
    }

    private fun round(points: List<Vec>, center: Vec, bounds: Box): FittedShape? {
        if (bounds.height <= .01f || bounds.width <= .01f) return null
        val aspect = bounds.width / bounds.height
        if (aspect > .82f && aspect < 1.22f) circle(points, center)?.let { return it }
        val rx = max(1f, bounds.width * .5f)
        val ry = max(1f, bounds.height * .5f)
        var error = 0.0
        for (p in points) {
            val u = (p.x.toDouble() - center.x) / rx
            val v = (p.y.toDouble() - center.y) / ry
            val diff = sqrt(u * u + v * v) - 1
            error += diff * diff
        }
        val rms = sqrt(error / points.size)
        if (rms >= .14) return null
        return FittedShape(FittedKind.ELLIPSE, center, 1 - rms, radiusX = rx, radiusY = ry)
    }

    // Kåsa fit. Centering the normal equations eliminates their constant column.
    private fun circle(points: List<Vec>, center: Vec): FittedShape? {
        var xx = 0.0
        var xy = 0.0
        var yy = 0.0
        var xz = 0.0
        var yz = 0.0
        val mx = points.sumOf { it.x.toDouble() } / points.size
        val my = points.sumOf { it.y.toDouble() } / points.size
        for (p in points) {
            val x = p.x - mx
            val y = p.y - my
            val z = x * x + y * y
            xx += x * x
            xy += x * y
            yy += y * y
            xz += x * z
            yz += y * z
        }
        val divisor = 2 * (xx * yy - xy * xy)
        if (abs(divisor) < 1e-12) return null
        val cx = (yy * xz - xy * yz) / divisor
        val cy = (xx * yz - xy * xz) / divisor
        val radius = sqrt(cx * cx + cy * cy + (xx + yy) / points.size)
        if (!radius.isFinite() || radius <= 1) return null
        var error = 0.0
        for (p in points) {
            val x = p.x - mx - cx
            val y = p.y - my - cy
            val diff = sqrt(x * x + y * y) - radius
            error += diff * diff
        }
        val rms = sqrt(error / points.size) / radius
        if (rms >= .10) return null
        return FittedShape(FittedKind.CIRCLE, center, 1 - rms, radiusX = radius.toFloat(), radiusY = radius.toFloat())
    }

    private fun sampleByDistance(points: List<Vec>): List<Vec>? {
        val out = mutableListOf(points.first())
        var remaining = 3f
        for (i in 1 until points.size) {
            var from = points[i - 1]
            val end = points[i]
            var distance = from.distance(end)
            while (distance >= remaining) {
                if (out.size >= MAX_SAMPLES) return null
                from += (end - from) * (remaining / distance)
                out += from
                distance -= remaining
                remaining = 3f
            }
            remaining -= distance
        }
        if (out.last().distance(points.last()) > .1f) out += points.last()
        return out
    }

    /** Iterative RDP, with a vertex bound for sawtooth traces. */
    fun simplify(points: List<Vec>, epsilon: Float, limit: Int = 64): List<Vec>? {
        if (points.size < 3) return points
        val keep = BooleanArray(points.size)
        keep[0] = true
        keep[points.lastIndex] = true
        var count = 2
        val ranges = ArrayDeque<IntRange>()
        ranges.add(0..points.lastIndex)
        while (ranges.isNotEmpty()) {
            val span = ranges.removeLast()
            var best = epsilon
            var split = -1
            for (i in span.first + 1 until span.last) {
                val d = segmentDistance(points[i], points[span.first], points[span.last])
                if (d > best) {
                    split = i
                    best = d
                }
            }
            if (split < 0) continue
            if (++count > limit) return null
            keep[split] = true
            ranges.add(span.first..split)
            ranges.add(split..span.last)
        }
        return points.filterIndexed { index, _ -> keep[index] }
    }

    private fun fittedPolygon(points: List<Vec>, bounds: Box): FittedShape? {
        val split = points.indices.maxBy { points[it].distance(points.first()) }
        if (split == 0) return null
        val epsilon = max(3f, (bounds.width + bounds.height) * .015f)
        val first = simplify(points.subList(0, split + 1), epsilon, 12) ?: return null
        val last = simplify(points.subList(split, points.size), epsilon, 12) ?: return null
        val loop = first.dropLast(1).toMutableList()
        loop.addAll(last)
        if (loop.first().distance(loop.last()) < 2 * epsilon) loop.removeAt(loop.lastIndex)
        val n = loop.size
        if (n !in 3..10) return null
        val corners = loop.filterIndexed { i, p ->
            cosAngle(p - loop[(i + n - 1) % n], loop[(i + 1) % n] - p) < .866f
        }
        if (corners.size !in 3..4) return null
        val (p, q, r) = corners
        val a = q - p
        val b = r - q
        val area2 = cross(a, r - p)
        if (corners.size == 3) return if (abs(area2) > 800f)
            FittedShape(FittedKind.TRIANGLE, bounds.center, .9, corners) else null
        val s = corners[3]
        val c = s - r
        val d = p - s
        if (minOf(a.length(), b.length(), c.length(), d.length()) < 20f ||
            cosAngle(a, c) > -.96f || cosAngle(b, d) > -.96f || abs(area2 + cross(r - p, s - p)) < 1600f) return null
        val center = centroid(corners)
        val u = (a - c) * .25f
        var v = (b - d) * .25f
        val right = abs(cosAngle(u, v)) < .16f
        if (right) {
            val normal = Vec(-u.y, u.x) * (1f / u.length())
            v = normal * dot(v, normal)
        }
        val kind = if (right) FittedKind.RECTANGLE else FittedKind.PARALLELOGRAM
        return FittedShape(kind, bounds.center, .9, listOf(center - u - v, center + u - v, center + u + v, center - u + v))
    }

    fun centroid(points: List<Vec>) = Vec((points.sumOf { it.x.toDouble() } / points.size).toFloat(),
        (points.sumOf { it.y.toDouble() } / points.size).toFloat())
    fun enclosing(points: List<Vec>) = Box(points.minOf { it.x }, points.minOf { it.y },
        points.maxOf { it.x }, points.maxOf { it.y })
    fun dot(u: Vec, v: Vec) = u.x * v.x + u.y * v.y
    fun cross(u: Vec, v: Vec) = u.x * v.y - u.y * v.x
    fun cosAngle(u: Vec, v: Vec) = dot(u, v) / (u.length() * v.length())
}
