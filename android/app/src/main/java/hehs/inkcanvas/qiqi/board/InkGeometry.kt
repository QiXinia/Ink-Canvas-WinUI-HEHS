package hehs.inkcanvas.qiqi.board

import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.ceil
import kotlin.math.cos
import kotlin.math.max
import kotlin.math.min
import kotlin.math.sin
import kotlin.math.sqrt

internal val InkTool.isShape get() = this in InkTool.LINE..InkTool.ARROW

internal fun shapePoints(tool: InkTool, from: Vec, to: Vec, width: Float): List<Sample> {
    val rect = Box.between(from, to)
    val center = rect.center
    val path = when (tool) {
        InkTool.LINE -> listOf(from, to)
        InkTool.RECTANGLE -> rect.corners().let { it + it.first() }
        InkTool.TRIANGLE -> listOf(Vec(center.x, rect.top), Vec(rect.right, rect.bottom),
            Vec(rect.left, rect.bottom), Vec(center.x, rect.top))
        InkTool.ELLIPSE -> {
            val count = ceil(PI * (rect.width + rect.height) / 8).toInt().coerceIn(48, 512)
            List(count + 1) { i ->
                val angle = (i % count) * (PI.toFloat() * 2 / count)
                center + Vec(cos(angle) * rect.width / 2, sin(angle) * rect.height / 2)
            }
        }
        InkTool.ARROW -> {
            val delta = to - from
            val distance = max(.01f, delta.length())
            val back = delta * min(.4f, max(12f, width * 4f) / distance)
            val wing = Vec(-back.y, back.x) * .48f
            listOf(from, to, to - back + wing, to, to - back - wing)
        }
        else -> emptyList()
    }
    return path.mapIndexed { i, p -> Sample(pos = p, width = width, time = i * 8L) }
}

private fun Vec.dot(other: Vec) = x * other.x + y * other.y
private fun Vec.cross(other: Vec) = x * other.y - y * other.x

internal fun segmentDistance(p: Vec, a: Vec, b: Vec): Float {
    val segment = b - a
    val len2 = segment.dot(segment)
    if (len2 < 1e-8f) return p.distance(a)
    val t = ((p - a).dot(segment) / len2).coerceIn(0f, 1f)
    return p.distance(a + segment * t)
}

private fun segmentsCross(a: Vec, b: Vec, c: Vec, d: Vec): Boolean {
    if (!Box.between(a, b).intersects(Box.between(c, d))) return false
    val ab = b - a
    val cd = d - c
    return ab.cross(c - a) * ab.cross(d - a) <= 0f && cd.cross(a - c) * cd.cross(b - c) <= 0f
}

internal fun inside(point: Vec, polygon: List<Vec>): Boolean {
    if (polygon.size < 3) return false
    var inside = false
    var previous = polygon.last()
    for (next in polygon) {
        if ((next.y > point.y) != (previous.y > point.y) &&
            point.x < (previous.x - next.x) * (point.y - next.y) / (previous.y - next.y) + next.x) {
            inside = !inside
        }
        previous = next
    }
    return inside
}

private fun Stroke.insideFill(point: Vec): Boolean {
    val contours = source?.contours ?: return false
    var filled = false
    var offset = 0
    for (count in contours) {
        if (inside(point, samples.subList(offset, offset + count).map { it.pos })) filled = !filled
        offset += count
    }
    return filled
}

/** Filled shapes have separate closed contours. No line connects the loops of a glyph. */
private inline fun Stroke.anySegment(test: (Sample, Sample) -> Boolean): Boolean {
    val counts = source?.contours
    if (counts.isNullOrEmpty()) {
        var previous = samples.first()
        for (point in samples) {
            if (test(previous, point)) return true
            previous = point
        }
    } else {
        var offset = 0
        for (count in counts) {
            var previous = samples[offset + count - 1]
            for (i in offset until offset + count) {
                val point = samples[i]
                if (test(previous, point)) return true
                previous = point
            }
            offset += count
        }
    }
    return false
}

internal fun Element.hit(point: Vec, tolerance: Float): Boolean {
    if (point !in bounds.inflated(tolerance)) return false
    return when (this) {
        is BoardObject -> transform.inverse()(point) in rect.inflated(tolerance / transform.scale)
        is Stroke -> insideFill(point) || anySegment { a, b ->
            segmentDistance(point, a.pos, b.pos) <= tolerance + .5f * max(a.width, b.width)
        }
    }
}

internal fun Element.inLasso(lasso: List<Vec>, lassoBox: Box): Boolean {
    if (!bounds.intersects(lassoBox)) return false
    val path = when (this) {
        is BoardObject -> rect.corners().map { transform(it) }.let { it + it.first() }
        is Stroke -> samples.map { it.pos }
    }
    if (path.any { it in lassoBox && inside(it, lasso) } || hit(lasso.first(), 0f)) return true
    for (i in 1 until path.size) {
        if (!Box.between(path[i - 1], path[i]).intersects(lassoBox)) continue
        var previous = lasso.last()
        for (p in lasso) {
            if (segmentsCross(path[i - 1], path[i], previous, p)) return true
            previous = p
        }
    }
    return false
}

/** Segment against the swept disk of an eraser, including the gaps between packets. */
internal class EraserSweep(private val from: Vec, private val to: Vec, private val radius: Float) {
    private val bounds = Box.between(from, to).inflated(radius)
    private val axis = to - from
    private val length = axis.length()

    fun mayHit(stroke: Stroke) = stroke.bounds.intersects(bounds)

    fun hits(stroke: Stroke): Boolean {
        if (!mayHit(stroke)) return false
        if (stroke.insideFill(from) || stroke.insideFill(to)) return true
        return stroke.anySegment { a, b -> range(a, b) != null }
    }

    /** Keep the exact entry/exit samples and interpolate their width, timing, pressure and tilt. */
    fun cut(stroke: Stroke): List<Stroke> = checkNotNull(cut(stroke, Int.MAX_VALUE))

    /** A long zigzag can yield more segments than the document model can hold in one gesture. */
    fun cut(stroke: Stroke, maxFragments: Int): List<Stroke>? {
        if (!mayHit(stroke)) return listOf(stroke)
        if (stroke.samples.size == 1 || stroke.source != null) return if (hits(stroke)) emptyList() else listOf(stroke)
        val fragments = ArrayList<Stroke>()
        val remaining = ArrayList<Sample>()
        var changed = false
        fun finish() {
            if (remaining.isNotEmpty()) {
                fragments += stroke.copy(id = newId(), samples = remaining.toList(), frame = null)
                remaining.clear()
            }
        }
        var a = stroke.samples.first()
        for (index in 1 until stroke.samples.size) {
            val b = stroke.samples[index]
            val t = range(a, b)
            if (t == null) {
                if (remaining.isEmpty()) remaining += a
                remaining += b
            } else {
                changed = true
                if (t.start > 1e-5f) {
                    if (remaining.isEmpty()) remaining += a
                    remaining += between(a, b, t.start)
                }
                finish()
                if (fragments.size > maxFragments) return null
                if (t.endInclusive < .99999f) {
                    remaining += between(a, b, t.endInclusive)
                    remaining += b
                }
            }
            a = b
        }
        if (!changed) return listOf(stroke)
        finish()
        return fragments.takeIf { it.size <= maxFragments }
    }

    private fun between(a: Sample, b: Sample, t: Float) = Sample(
        a.pos + (b.pos - a.pos) * t, a.pressure + (b.pressure - a.pressure) * t,
        a.width + (b.width - a.width) * t, (a.time + (b.time - a.time) * t.toDouble()).toLong(),
        a.tiltX + (b.tiltX - a.tiltX) * t, a.tiltY + (b.tiltY - a.tiltY) * t,
        a.hasPressure || b.hasPressure
    )

    private fun range(a: Sample, b: Sample): ClosedFloatingPointRange<Float>? {
        val half = .5f * max(a.width, b.width)
        if (!Box.between(a.pos, b.pos).inflated(half).intersects(bounds)) return null
        val r = radius + half
        val segment = b.pos - a.pos
        val squared = segment.dot(segment)
        if (squared < 1e-8f) return if (segmentDistance(a.pos, from, to) <= r) 0f..1f else null
        var start = 1f
        var end = 0f
        fun include(low: Float, high: Float) {
            if (high < 0f || low > 1f || low >= high) return
            start = min(start, max(0f, low))
            end = max(end, min(1f, high))
        }
        // The capsule is convex. The union of the end disks and central strip is one interval.
        fun disk(center: Vec) {
            val t = (center - a.pos).dot(segment) / squared
            val offset = center - a.pos - segment * t
            val remaining = r * r - offset.dot(offset)
            if (remaining <= 0) return
            val delta = sqrt(remaining / squared)
            include(t - delta, t + delta)
        }
        disk(from)
        if (length > .0001f) {
            disk(to)
            var low = 0f
            var high = 1f
            fun clip(origin: Float, slope: Float, lower: Float, upper: Float): Boolean {
                if (abs(slope) < 1e-8f) return origin in lower..upper
                val t1 = (lower - origin) / slope
                val t2 = (upper - origin) / slope
                low = max(low, min(t1, t2))
                high = min(high, max(t1, t2))
                return low < high
            }
            val offset = a.pos - from
            if (clip(offset.dot(axis), segment.dot(axis), 0f, length * length) &&
                clip(offset.cross(axis), segment.cross(axis), -r * length, r * length)) include(low, high)
        }
        return if (start < end) start..end else null
    }
}
