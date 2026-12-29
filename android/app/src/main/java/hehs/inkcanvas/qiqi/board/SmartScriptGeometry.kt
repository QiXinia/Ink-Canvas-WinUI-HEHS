package hehs.inkcanvas.qiqi.board

import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.atan2
import kotlin.math.sqrt
import kotlin.math.tan

internal object SmartScriptGeometry {
    private val savitzkyGolay = floatArrayOf(-2f, 3f, 6f, 7f, 6f, 3f, -2f).map { it / 21f }.toFloatArray()
    private val axisAngle = (12 * PI / 180).toFloat()
    private const val MAX_CORNER_SEARCH_POINTS = 2048

    fun refine(raw: List<Vec>, width: Float, strength: Float, straighten: Boolean, cjk: Boolean,
               horizontalLift: Float = 0f, roundCorners: Boolean = false): List<Vec> {
        if (raw.size < 4 || strength <= 0f) return raw
        val protectFolds = cjk && !roundCorners
        val snapAxes = straighten && !roundCorners
        val passes = if (roundCorners) 4 else 3
        val denoised = denoise(raw, width, protectFolds, roundCorners)
        val unique = ArrayList<Vec>(denoised.size).apply {
            for (point in denoised) if (isEmpty() || (last() - point).lengthSquared() > 1e-4f) add(point)
        }
        if (unique.size < 3) return denoised
        // The local filter still protects corners on unusually dense strokes without a quadratic RDP search.
        if (unique.size > MAX_CORNER_SEARCH_POINTS) return blendByArc(raw, denoised, strength)
        val bounds = smartBounds(denoised, width)
        val tolerance = (maxOf(bounds.width, bounds.height) * .045f).coerceIn(.8f, 3.2f)
        val corners = reduceCorners(unique, tolerance)
        if (corners.size < 3) {
            val line = if (corners.size == 2 && snapAxes) straighten(denoised, width, strength, keepEnds = false, horizontalLift = horizontalLift) else null
            // Test the full trace for backtracking, then blend to one line so its tips follow the interior angle.
            if (line != null) return blendByArc(raw, listOf(line.first(), line.last()), strength, keepEnds = false)
            return blendByArc(raw, denoised, strength)
        }

        val minFold = maxOf(6f, width * 2.2f)
        val cuts = mutableListOf(0)
        for (i in 1 until corners.lastIndex) {
            if (preserveTurn(corners[i] - corners[i - 1], corners[i + 1] - corners[i], minFold, protectFolds, roundCorners)) cuts += i
        }
        cuts += corners.lastIndex
        val closed = corners.size > 4 && cuts.size == 2 && corners.last().distance(corners.first()) < tolerance * 2.5f &&
            !preserveTurn(corners.first() - corners[corners.lastIndex - 1], corners[1] - corners.first(), minFold, false, roundCorners)

        val smooth = ArrayList<Vec>(raw.size * 2)
        if (closed) smooth.addAll(catmullRom(chaikin(corners.dropLast(1), closed = true, passes = passes)))
        else for (k in 0 until cuts.lastIndex) {
            val piece = corners.subList(cuts[k], cuts[k + 1] + 1)
            val straight = if (snapAxes) straighten(piece, width, strength, keepEnds = cuts.size > 2, horizontalLift = horizontalLift) else null
            val segment = straight ?: catmullRom(chaikin(piece, closed = false, passes = passes))
            smooth.addAll(if (k == 0) segment else segment.subList(1, segment.size))
        }
        return blendByArc(raw, smooth, strength)
    }

    private fun straighten(piece: List<Vec>, width: Float, strength: Float, keepEnds: Boolean,
                           horizontalLift: Float): List<Vec>? {
        val arc = arcLengths(piece)
        val incoming = piece.first()
        val outgoing = piece.last()
        val delta = outgoing - incoming
        val chord = delta.length()
        if (arc.last() < 1e-4f || chord < maxOf(10f, width * 3f) || chord / arc.last() < .93f) return null
        val angle = abs(atan2(delta.y, delta.x))
        val horizontal = angle <= axisAngle || angle >= PI.toFloat() - axisAngle
        val vertical = abs(angle - PI.toFloat() * .5f) <= axisAngle
        if (!horizontal && !vertical) return null

        val middle = (incoming + outgoing) * .5f
        val slope = if (horizontal && delta.x >= 0f) tan(horizontalLift) else 0f
        fun endpoint(point: Vec): Vec {
            if (keepEnds) return point
            val axis = if (horizontal) Vec(point.x, middle.y + (point.x - middle.x) * slope) else Vec(middle.x, point.y)
            return mix(point, axis, .65f * strength)
        }
        val start = endpoint(incoming)
        val end = endpoint(outgoing)
        return List(piece.size) { i ->
            when (i) {
                0 -> start
                piece.lastIndex -> end
                else -> mix(piece[i], mix(start, end, (arc[i] / arc.last()).coerceIn(0f, 1f)), .72f * strength)
            }
        }
    }

    private fun preserveTurn(entering: Vec, leaving: Vec, minFold: Float, cjk: Boolean,
                             roundCorners: Boolean): Boolean {
        val a = entering.length()
        val b = leaving.length()
        val denom = a * b
        if (denom < 1e-6f) return false
        val dot = entering.smartDot(leaving)
        val sharp = if (roundCorners) -.71f else -.35f
        return dot <= sharp * denom || cjk && a >= minFold && b >= minFold && dot <= .25f * denom
    }

    private fun denoise(raw: List<Vec>, width: Float, cjk: Boolean, roundCorners: Boolean): List<Vec> {
        if (raw.size < 5) return raw
        val pinned = BooleanArray(raw.size)
        pinned[0] = true
        pinned[raw.lastIndex] = true
        val span = (raw.size / 6).coerceIn(2, 4)
        val minFold = maxOf(6f, width * 2.2f)
        val limit = raw.size - span
        fun cosine(i: Int): Float {
            val entering = raw[i] - raw[i - span]
            val leaving = raw[i + span] - raw[i]
            return entering.smartDot(leaving) / maxOf(1e-6f, entering.length() * leaving.length())
        }
        for (i in span until limit) {
            if (!preserveTurn(raw[i] - raw[i - span], raw[i + span] - raw[i], minFold, cjk, roundCorners)) continue
            val angle = cosine(i)
            pinned[i] = (i == span || cosine(i - 1) >= angle) && (i + 1 == limit || cosine(i + 1) >= angle)
        }
        val result = raw.toMutableList()
        var start = 0
        for (end in 1..raw.lastIndex) {
            if (!pinned[end]) continue
            for (i in start + 1 until end) {
                var x = 0f
                var y = 0f
                for (k in savitzkyGolay.indices) {
                    val point = raw[(i + k - 3).coerceIn(start, end)]
                    x += point.x * savitzkyGolay[k]
                    y += point.y * savitzkyGolay[k]
                }
                result[i] = Vec(x, y)
            }
            start = end
        }
        return result
    }

    private fun reduceCorners(points: List<Vec>, tolerance: Float): List<Vec> {
        val keep = BooleanArray(points.size)
        keep[0] = true
        keep[points.lastIndex] = true
        val pending = ArrayDeque<Pair<Int, Int>>()
        pending.addLast(0 to points.lastIndex)
        while (pending.isNotEmpty()) {
            val (start, end) = pending.removeLast()
            val axis = points[end] - points[start]
            val lenSq = axis.lengthSquared()
            var furthest = -1
            var maximum = tolerance * tolerance
            for (i in start + 1 until end) {
                val offset = points[i] - points[start]
                val projected = if (lenSq > 1e-6f) (offset.smartDot(axis) / lenSq).coerceIn(0f, 1f) else 0f
                val distance = (offset - axis * projected).lengthSquared()
                if (distance > maximum) {
                    maximum = distance
                    furthest = i
                }
            }
            if (furthest >= 0) {
                keep[furthest] = true
                if (furthest - start > 1) pending.addLast(start to furthest)
                if (end - furthest > 1) pending.addLast(furthest to end)
            }
        }
        return points.filterIndexed { i, _ -> keep[i] }
    }

    private fun chaikin(points: List<Vec>, closed: Boolean, passes: Int): List<Vec> {
        var curve = points
        repeat(passes) {
            if (curve.size > 2) {
                val edges = if (closed) curve.size else curve.lastIndex
                val next = ArrayList<Vec>(edges * 2)
                for (i in 0 until edges) {
                    val a = curve[i]
                    val b = curve[(i + 1) % curve.size]
                    next += a * .75f + b * .25f
                    next += a * .25f + b * .75f
                }
                if (!closed) {
                    next[0] = curve.first()
                    next[next.lastIndex] = curve.last()
                }
                curve = next
            }
        }
        return if (closed) curve + curve.first() else curve
    }

    private fun catmullRom(points: List<Vec>): List<Vec> {
        if (points.size < 3) return points
        val result = ArrayList<Vec>(points.lastIndex * 3 + 1)
        result += points.first()
        for (i in 0 until points.lastIndex) {
            val a = points[i]
            val b = points[i + 1]
            val first = points.getOrNull(i - 1) ?: a * 2f - b
            val last = points.getOrNull(i + 2) ?: b * 2f - a
            val t1 = sqrt(maxOf(1e-6f, first.distance(a)))
            val t2 = t1 + sqrt(maxOf(1e-6f, a.distance(b)))
            val t3 = t2 + sqrt(maxOf(1e-6f, b.distance(last)))
            for (sample in 1..3) {
                val t = t1 + (t2 - t1) * (sample / 3f)
                val a1 = arcMix(first, a, 0f, t1, t)
                val a2 = arcMix(a, b, t1, t2, t)
                val a3 = arcMix(b, last, t2, t3, t)
                result += arcMix(arcMix(a1, a2, 0f, t2, t), arcMix(a2, a3, t1, t3, t), t1, t2, t)
            }
        }
        return result
    }

    private fun arcMix(a: Vec, b: Vec, t0: Float, t1: Float, t: Float): Vec {
        val span = t1 - t0
        return if (span < 1e-6f) a else a * ((t1 - t) / span) + b * ((t - t0) / span)
    }

    private fun blendByArc(raw: List<Vec>, refined: List<Vec>, strength: Float, keepEnds: Boolean = true): List<Vec> {
        val rawArc = arcLengths(raw)
        val refinedArc = arcLengths(refined)
        if (rawArc.last() < 1e-4f || refinedArc.last() < 1e-4f) return raw
        val sampler = SmartArcSampler(refined, refinedArc)
        return raw.mapIndexed { i, point ->
            if (keepEnds && (i == 0 || i == raw.lastIndex)) point
            else mix(point, sampler.at(rawArc[i] / rawArc.last() * refinedArc.last()), strength)
        }
    }

    /** Optically settles turns and tapers simulated pressure only. Hardware samples stay intact. */
    fun widthScale(points: List<Vec>, width: Float, strength: Float): FloatArray? {
        if (points.size < 3 || width <= 1.35f) return null
        val arc = arcLengths(points)
        val total = arc.last()
        if (total <= width * 3f) return null
        val reach = minOf(width * 2.8f, total * .24f)
        val ramp = smartSmooth((total / maxOf(1f, width) - 3f) / 5f)
        val back = SmartArcSampler(points, arc)
        val ahead = SmartArcSampler(points, arc)
        return FloatArray(points.size) { i ->
            val s = arc[i]
            val entering = points[i] - back.at(maxOf(0f, s - reach))
            val leaving = ahead.at(minOf(total, s + reach)) - points[i]
            val norm = entering.length() * leaving.length()
            val turn = if (norm > 1e-3f) (1f - entering.smartDot(leaving) / norm).coerceIn(0f, 1f) else 0f
            val entry = smartSmooth(s / (1.6f * reach))
            val exit = smartSmooth((total - s) / (2f * reach))
            val load = .07f * (1f - entry) + .10f * turn - .06f * entry * exit * (1f - turn) - .24f * (1f - exit)
            (1f + strength * ramp * load).coerceIn(.74f, 1.18f)
        }
    }

    /** Refined contour width follows the original stylus pressure and keeps its endpoints. */
    fun hardwareWidths(samples: List<Sample>, strength: Float): FloatArray {
        val blend = (.38f * strength).coerceIn(0f, .45f)
        return FloatArray(samples.size) { i ->
            val center = samples[i].width
            if (i == 0 || i == samples.lastIndex) center else {
                val first = samples[maxOf(0, i - 2)].width
                val second = samples[i - 1].width
                val fourth = samples[i + 1].width
                val last = samples[minOf(samples.lastIndex, i + 2)].width
                val gaussian = (first + 4f * second + 6f * center + 4f * fourth + last) / 16f
                maxOf(.25f, center + (gaussian - center) * blend)
            }
        }
    }
}

internal class SmartArcSampler(private val points: List<Vec>, private val arc: FloatArray) {
    private var from = 0
    fun at(distance: Float): Vec {
        while (from < points.lastIndex - 1 && arc[from + 1] < distance) from++
        val span = arc[from + 1] - arc[from]
        val t = if (span > 1e-6f) ((distance - arc[from]) / span).coerceIn(0f, 1f) else 0f
        return mix(points[from], points[from + 1], t)
    }
}

internal fun smartSmooth(value: Float): Float {
    val t = value.coerceIn(0f, 1f)
    return t * t * (3f - 2f * t)
}

internal fun Vec.smartDot(other: Vec) = x * other.x + y * other.y
internal fun Vec.lengthSquared() = smartDot(this)

internal fun smartBounds(points: List<Vec>, baseWidth: Float): Box {
    var left = points.first().x
    var right = left
    var top = points.first().y
    var bottom = top
    for (point in points) {
        left = minOf(left, point.x)
        right = maxOf(right, point.x)
        top = minOf(top, point.y)
        bottom = maxOf(bottom, point.y)
    }
    return Box(left, top, right, bottom).inflated(maxOf(.5f, baseWidth * .5f))
}

internal fun arcLengths(points: List<Vec>): FloatArray {
    val lengths = FloatArray(points.size)
    for (i in 1 until points.size) lengths[i] = lengths[i - 1] + points[i - 1].distance(points[i])
    return lengths
}
