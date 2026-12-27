package hehs.inkcanvas.qiqi.board

import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.ceil
import kotlin.math.cos
import kotlin.math.exp
import kotlin.math.floor
import kotlin.math.hypot
import kotlin.math.max
import kotlin.math.min
import kotlin.math.pow
import kotlin.math.roundToInt
import kotlin.math.sin

/**
 * Seeded four-band brush shared with Harmony's InkWashGeometry and the Windows
 * calligraphy brush. Dry gaps are clip geometry, never white or erasing strokes.
 */
internal class WashGeometry(private val style: InkStyle) {
    private val brush = style.wash ?: InkWash()
    private val dry = brush.dryness
    private val seed = abs(style.seed % 10_000).toFloat() + 17f
    private val base = max(.05f, style.width) / 2
    private val angle = -brush.angle * PI.toFloat() / 180
    private val nx = cos(angle)
    private val ny = sin(angle)
    private val entry = min(26f, base * 1.9f)
    private val arcs = ArrayList<Float>()
    val stepCount get() = arcs.size - 1

    fun extend(points: List<Sample>) {
        if (arcs.isEmpty()) arcs += 0f
        for (i in arcs.size until points.size) arcs += arcs.last() + points[i].pos.distance(points[i - 1].pos)
    }

    fun frozen(end: Int, stableCount: Int) = end + 2 < stableCount &&
        arcs.last() - arcs[end] > max(24f, base * 3.2f)

    private data class Vertex(
        val pos: Vec, val tx: Float, val ty: Float, val radius: Float,
        val speed: Float, val turn: Float, val arc: Float, val reserve: Float, val column: Float
    ) {
        fun offset(d: Float, width: Float) = Edge(Vec(pos.x - ty * d, pos.y + tx * d), tx, ty, width)
    }

    private data class Edge(val pos: Vec, val tx: Float, val ty: Float, val width: Float)

    private fun speed(points: List<Sample>, index: Int): Float {
        var sum = 0f
        var weight = 0f
        for (i in 0 until min(4, index)) {
            val a = points[index - i - 1]
            val b = points[index - i]
            val dt = max(1L, b.time - a.time)
            sum += min(1.5f, a.pos.distance(b.pos) * .8f / dt) / (i + 1)
            weight += 1f / (i + 1)
        }
        return if (weight > 0f) sum / weight else .14f
    }

    private fun turn(points: List<Sample>, i: Int): Float {
        if (i <= 0 || i >= points.lastIndex) return 0f
        val a = points[i].pos - points[i - 1].pos
        val b = points[i + 1].pos - points[i].pos
        val length = a.length() * b.length()
        return if (length > .0001f) ((a.x * b.y - a.y * b.x) * 1.6f / length).coerceIn(-.42f, .42f) else 0f
    }

    private fun spine(points: List<Sample>, first: Int, end: Int): List<Vertex> {
        val path = ArrayList<Vertex>()
        val length = arcs.last()
        val exit = min(length * .45f, max(24f, base * 3.2f))
        var lastSpeed = speed(points, first)
        var lastTurn = turn(points, first)
        for (i in first until end) {
            val a = points[max(0, i - 1)].pos
            val b = points[i]
            val c = points[i + 1]
            val d = points[min(points.lastIndex, i + 2)].pos
            val speed = speed(points, i + 1)
            val bend = turn(points, i + 1)
            val distance = b.pos.distance(c.pos)
            val steps = ceil(distance / 3f).toInt().coerceIn(1, 128)
            val p1 = c.pos - a
            val p2 = a * 2f - b.pos * 5f + c.pos * 4f - d
            val p3 = b.pos * 3f - a - c.pos * 3f + d
            for (j in (if (i == first) 0 else 1)..steps) {
                val t = j.toFloat() / steps
                val pos = b.pos + (p1 + (p2 + p3 * t) * t) * (.5f * t)
                var delta = (p1 + (p2 * 2f + p3 * (3 * t)) * t) * .5f
                if (delta.length() <= .0001f) delta = if (distance > .0001f) c.pos - b.pos else Vec(1f, 0f)
                val tangent = delta * (1 / delta.length())
                val tx = tangent.x
                val ty = tangent.y
                val turn = mix(lastTurn, bend, t)
                val arc = arcs[i] + t * distance
                val tiltX = mix(b.tiltX, c.tiltX, t)
                val tiltY = mix(b.tiltY, c.tiltY, t)
                val tilt = hypot(tiltX, tiltY)
                val projected = if (tilt > .01f) abs(tiltY * tx - tiltX * ty) / max(75f, tilt) else 0f
                val oblique = hypot(ny * tx - nx * ty, (1 - brush.flatness) * (nx * tx + ny * ty)) *
                    (1 + .35f * projected)
                var envelope = if (arc < entry) .56f + .44f * sin(arc / max(1f, entry) * PI.toFloat() / 2) else 1f
                if (length > 12 && length - arc < exit) {
                    envelope *= max(.05f, (length - arc) / max(1f, exit)).pow(.68f)
                }
                val breath = 1 + (noise(arc / base * .36f, seed * .01f + 3) - .5f) * .07f
                val radius = max(.025f, .5f * mix(max(b.width, .05f), max(c.width, .05f), t) *
                    oblique * envelope * (1 + min(.15f, abs(turn) * .3f)) * breath)
                path += Vertex(pos, tx, ty, radius, mix(lastSpeed, speed, t), turn, arc,
                    .76f + .28f * exp(-arc / (base * 46.67f)), arc / base * 15f * .34f)
            }
            lastSpeed = speed
            lastTurn = bend
        }
        return path
    }

    /** Output layer 4 contains holes. The callback consumes one consistently wound polygon at a time. */
    fun emit(points: List<Sample>, first: Int, end: Int, output: (Int, FloatArray) -> Unit) {
        val path = spine(points, first, end)
        if (path.size < 2) return
        val start = first == 0
        val tip = end == points.lastIndex
        val wet = path.map { it.offset(0f, it.radius * max(.58f, .94f - dry * .26f * (.4f + .6f * it.speed))) }
        output(0, ribbon(wet, start, tip, .95f, .76f, nx, ny))
        if (dry > 0) for (i in GREY.indices) band(path, i, true, start, tip, output)
        for (i in FINGERS.indices) band(path, i, false, start, tip, output)
        if (dry > .08f) gaps(path, output)
    }

    private fun band(path: List<Vertex>, index: Int, grey: Boolean, start: Boolean,
                     end: Boolean, output: (Int, FloatArray) -> Unit) {
        val track = if (grey) seed * .059f + index * 23.1f else seed * .031f + index * 17.3f
        val core = !grey && index in 1..3
        val eta = if (grey) GREY[index] + (hash(track) - .5f) * .12f else
            FINGERS[index][0] + (hash(track) - .5f) * .09f
        val row = PaperRow(eta, seed)
        val layer = if (grey) 1 else if (core) 3 else 2
        val segment = ArrayList<Edge>()
        var cap = false
        for ((i, p) in path.withIndex()) {
            val tooth = row.tooth(p.column)
            val touching: Boolean
            val spread: Float
            val width: Float
            if (grey) {
                touching = p.speed > .24f || dry > .25f
                spread = eta * .96f - p.turn * .16f
                width = .125f * (1.12f - .44f * abs(eta)) * (.55f + .65f * tooth) * dry
            } else {
                val load = p.reserve - dry * FINGERS[index][2] * (.34f + .5f * p.speed) + (tooth - .5f) * .32f
                touching = core || p.arc < entry || load >= .46f
                spread = eta * (.86f + .18f * (.35f + .65f * p.speed)) - p.turn * .2f
                width = FINGERS[index][1] * max(.38f, 1.04f - dry * .36f * p.speed + (tooth - .5f) * .22f)
            }
            if (touching) {
                if (segment.isEmpty()) cap = start && i == 0
                segment += p.offset(p.radius * spread, p.radius * width)
            }
            if (!touching || i == path.lastIndex) {
                val tip = end && touching
                if (segment.size >= 2) {
                    if (tip) {
                        val ext = if (grey) min(22f, base * .92f * (.58f + .42f * hash(track + 11)) * (.5f + .5f * p.speed))
                            else min(20f, base * .82f * FINGERS[index][3] * (.45f + .55f * p.speed))
                        if (ext > 2f) segment += Edge(segment.last().pos + Vec(p.tx, p.ty) * ext, p.tx, p.ty,
                            if (grey) .16f else .2f)
                    }
                    output(layer, ribbon(segment, cap, tip, if (grey) 1.3f else 1.18f, if (grey) .28f else .48f))
                }
                segment.clear()
            }
        }
    }

    private fun gaps(path: List<Vertex>, output: (Int, FloatArray) -> Unit) {
        val count = (7 + dry * 8).roundToInt()
        val segment = ArrayList<Edge>()
        for (i in 0 until count) {
            val track = seed * .083f + i * 31.7f
            val eta = (i * 2f / (count - 1) - 1) * .88f + (hash(track) - .5f) / count
            val row = PaperRow(eta, seed)
            for ((j, p) in path.withIndex()) {
                if (p.arc < entry * .95f) continue
                val tooth = row.tooth(p.column)
                val streak = noise(p.arc * .07f, track + 19)
                val score = dry * (.36f + .58f * p.speed + .24f * abs(eta) + .18f * (1 - p.reserve)) +
                    (.5f - tooth) * .56f + (streak - .5f) * .28f
                if (score > .48f) {
                    val width = min(.17f, (.045f + .10f * dry * (.4f + .6f * p.speed)) * (.6f + .7f * (1 - tooth)))
                    segment += p.offset(p.radius * (eta * .92f - p.turn * .18f), p.radius * width)
                }
                if (score <= .48f || j == path.lastIndex) {
                    if (segment.size >= 2) output(4, ribbon(segment, false, false, 1.35f, .16f))
                    segment.clear()
                }
            }
        }
    }

    private fun ribbon(points: List<Edge>, start: Boolean, end: Boolean, tip: Float,
                       rounding: Float, nx: Float = 0f, ny: Float = 0f): FloatArray {
        val n = points.size
        val offset = if (start) 1 else 0
        val right = offset + n + if (end) 1 else 0
        val path = FloatArray((right + n) * 2)
        if (start) {
            val first = points.first()
            val delta = points[1].pos - first.pos
            val r = min(5f, first.width * (.5f + rounding * .55f)) / max(.0001f, delta.length())
            path[0] = first.pos.x - delta.x * r
            path[1] = first.pos.y - delta.y * r
        }
        for ((i, p) in points.withIndex()) {
            var taper = when {
                start && i == 0 -> rounding
                start && i == 1 && n >= 4 -> min(1f, rounding + .44f)
                else -> 1f
            }
            if (end && i == n - 1) taper *= .08f
            else if (end && i == n - 2 && n >= 4) taper *= .5f
            val w = max(.001f, p.width * taper)
            val slant = if (start && i < 3) (nx * p.tx + ny * p.ty) * w * .55f * (3 - i) / 3 else 0f
            val dx = -p.ty * w + p.tx * slant
            val dy = p.tx * w + p.ty * slant
            val a = 2 * (offset + i)
            val b = 2 * (right + n - 1 - i)
            path[a] = p.pos.x + dx
            path[a + 1] = p.pos.y + dy
            path[b] = p.pos.x - dx
            path[b + 1] = p.pos.y - dy
        }
        if (end) {
            val last = points.last()
            val delta = last.pos - points[n - 2].pos
            val r = min(9.5f, last.width * 2.3f * tip) / max(.0001f, delta.length())
            path[2 * (offset + n)] = last.pos.x + delta.x * r
            path[2 * (offset + n) + 1] = last.pos.y + delta.y * r
        }
        var area = 0.0
        var previous = path.size - 2
        for (index in path.indices step 2) {
            area += path[previous].toDouble() * path[index + 1] - path[index].toDouble() * path[previous + 1]
            previous = index
        }
        if (area < 0) for (i in 0 until path.size / 2 step 2) {
            val j = path.size - 2 - i
            val x = path[i]
            val y = path[i + 1]
            path[i] = path[j]
            path[i + 1] = path[j + 1]
            path[j] = x
            path[j + 1] = y
        }
        return path
    }

    private class PaperRow(eta: Float, seed: Float) {
        private val y = (eta * 16 + seed) * .34f
        private val j = floor(y).toInt()
        private val top = (j and 63) * 64
        private val bottom = ((j + 1) and 63) * 64
        fun tooth(x: Float): Float {
            val i = floor(x).toInt()
            val a = i and 63
            val b = (i + 1) and 63
            return mix(mix(paper[top + a], paper[top + b], x - i),
                mix(paper[bottom + a], paper[bottom + b], x - i), y - j)
        }
    }

    companion object {
        const val CHUNK = 24
        val OPACITY = intArrayOf(184, 77, 199, 240)
        private val GREY = floatArrayOf(-.84f, -.50f, -.16f, .18f, .52f, .86f)
        private val FINGERS = arrayOf(floatArrayOf(-.68f, .24f, .92f, .76f),
            floatArrayOf(-.32f, .34f, .50f, .98f), floatArrayOf(.02f, .38f, .35f, 1.15f),
            floatArrayOf(.34f, .32f, .56f, .90f), floatArrayOf(.69f, .22f, 1f, .66f))
        private fun mix(a: Float, b: Float, t: Float) = a + (b - a) * t
        private fun smooth(t: Float) = t * t * (3 - 2 * t)
        private fun hash(x: Float, y: Float = 1f): Float {
            val n = sin(x * 127.1f + y * 311.7f) * 43758.5453f
            return n - floor(n)
        }
        private fun noise(x: Float, seed: Float): Float {
            val i = floor(x)
            val shift = seed * 57.3f
            return mix(hash(i + shift), hash(i + 1 + shift), smooth(x - i))
        }
        private fun grain(x: Float, y: Float): Float {
            val i = floor(x)
            val j = floor(y)
            val sx = smooth(x - i)
            return mix(mix(hash(i, j), hash(i + 1, j), sx), mix(hash(i, j + 1), hash(i + 1, j + 1), sx), smooth(y - j))
        }
        private val paper by lazy {
            FloatArray(64 * 64) {
                val x = it % 64
                val y = it / 64
                0.62f * grain(x / 4f, y / 4f) + .38f * grain(x / 2f, y / 2f)
            }
        }
    }
}
