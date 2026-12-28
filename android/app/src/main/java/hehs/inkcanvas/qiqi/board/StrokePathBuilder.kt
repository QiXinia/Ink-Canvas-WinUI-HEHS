package hehs.inkcanvas.qiqi.board

import kotlin.math.abs
import kotlin.math.ceil
import kotlin.math.exp
import kotlin.math.sqrt

/** Produces a stable prefix as input arrives. Only the buffered end is emitted on pen-up. */
internal interface StrokePathBuilder {
    fun add(sample: Sample)
    fun finish()
}

internal class CurvedStrokePath(private val emit: (Sample) -> Unit) : StrokePathBuilder {
    private val buffer = ArrayList<Sample>(4)

    override fun add(sample: Sample) {
        val last = buffer.lastOrNull()
        if (last == null) {
            buffer += sample
            emit(sample)
            return
        }
        if (abs(sample.pos.x - last.pos.x) < .0001f && abs(sample.pos.y - last.pos.y) < .0001f &&
            abs(sample.pressure - last.pressure) < .03f) return
        buffer += sample
        if (buffer.size == 3) {
            val start = buffer[0].pos * 2f - buffer[1].pos
            segment(start, buffer[0], buffer[1], buffer[2].pos)
        } else if (buffer.size == 4) {
            segment(buffer[0].pos, buffer[1], buffer[2], buffer[3].pos)
            buffer.removeAt(0)
        }
    }

    override fun finish() {
        if (buffer.size == 2) emit(buffer[1])
        if (buffer.size == 3) {
            val end = buffer[2].pos * 2f - buffer[1].pos
            segment(buffer[0].pos, buffer[1], buffer[2], end)
        }
        buffer.clear()
    }

    private fun segment(before: Vec, a: Sample, b: Sample, after: Vec) {
        val chord = a.pos.distance(b.pos)
        if (!chord.isFinite() || chord < .0001f) {
            emit(b)
            return
        }
        val d01 = sqrt(maxOf(.0001f, before.distance(a.pos)))
        val d12 = sqrt(maxOf(.0001f, chord))
        val d23 = sqrt(maxOf(.0001f, b.pos.distance(after)))
        val t1 = (b.pos - a.pos) * (1f / d12) - (b.pos - before) * (1f / (d01 + d12)) + (a.pos - before) * (1f / d01)
        val t2 = (b.pos - a.pos) * (1f / d12) - (after - a.pos) * (1f / (d12 + d23)) + (after - b.pos) * (1f / d23)
        val scale = d12 / 3f
        val limit = chord * .65f
        val cp1 = a.pos + limited(t1 * scale, limit)
        val cp2 = b.pos + limited(t2 * -scale, limit)
        val curvature = cp1.distance(mix(a.pos, b.pos, 1f / 3f)) + cp2.distance(mix(a.pos, b.pos, 2f / 3f))
        val steps = ceil((chord + curvature * .5f) / 3f).toInt().coerceIn(1, 10)
        val from = a.preciseTime.toFloat()
        val end = b.preciseTime.toFloat()
        for (i in 1..steps) {
            val t = i.toFloat() / steps
            val u = 1f - t
            val position = a.pos * (u * u * u) + cp1 * (3f * u * u * t) + cp2 * (3f * u * t * t) + b.pos * (t * t * t)
            emit(pathSample(position, interpolate(a.pressure, b.pressure, t), interpolate(from, end, t),
                interpolate(a.tiltX, b.tiltX, t), interpolate(a.tiltY, b.tiltY, t), a.hasPressure || b.hasPressure))
        }
    }

    private fun limited(vector: Vec, max: Float): Vec = if (vector.lengthSquared() > max * max)
        vector * (max / vector.length()) else vector
}

internal class ModeledStrokePath(private val emit: (Sample) -> Unit) : StrokePathBuilder {
    private var target: Sample? = null
    private var position = Vec(0f, 0f)
    private var velocity = position
    private var time = 0f
    private var pressure = 0f
    private var tiltX = 0f
    private var tiltY = 0f
    private var hasPressure = false

    override fun add(sample: Sample) {
        val previous = target
        if (previous == null) {
            start(sample)
            return
        }
        val nextTime = sample.preciseTime.toFloat()
        val delta = nextTime - time
        if (!delta.isFinite() || delta < 0f || delta == 0f && (sample.pos - previous.pos).lengthSquared() < .0001f) return
        val seconds = delta / 1000f
        if (seconds > .5f) {
            start(sample)
            return
        }
        val steps = if (seconds <= 0f) 1 else ceil(seconds / STEP).toInt()
        val dt = if (seconds <= 0f) STEP else seconds / steps
        val response = 1f - exp(-dt / .014f)
        val from = time
        for (i in 1..steps) {
            val t = i.toFloat() / steps
            time = interpolate(from, nextTime, t)
            spring(mix(previous.pos, sample.pos, t), dt)
            pressure += response * (interpolate(previous.pressure, sample.pressure, t) - pressure)
            tiltX += response * (interpolate(previous.tiltX, sample.tiltX, t) - tiltX)
            tiltY += response * (interpolate(previous.tiltY, sample.tiltY, t) - tiltY)
            hasPressure = hasPressure || sample.hasPressure
            emitCurrent()
        }
        target = sample
    }

    override fun finish() {
        val end = target ?: return
        val response = 1f - exp(-STEP / .014f)
        for (i in 0 until 20) {
            if (position.distance(end.pos) <= .05f) break
            time += STEP * 1000f
            spring(end.pos, STEP)
            pressure += response * (end.pressure - pressure)
            tiltX += response * (end.tiltX - tiltX)
            tiltY += response * (end.tiltY - tiltY)
            emitCurrent()
        }
        if ((position - end.pos).lengthSquared() > .0001f || abs(pressure - end.pressure) > .001f ||
            abs(tiltX - end.tiltX) > .01f || abs(tiltY - end.tiltY) > .01f) {
            emit(pathSample(end.pos, end.pressure, time, end.tiltX, end.tiltY, hasPressure))
        }
        target = null
    }

    private fun start(sample: Sample) {
        target = sample
        position = sample.pos
        velocity = Vec(0f, 0f)
        time = sample.preciseTime.toFloat()
        pressure = sample.pressure
        tiltX = sample.tiltX
        tiltY = sample.tiltY
        hasPressure = sample.hasPressure
        emit(sample)
    }

    private fun spring(target: Vec, dt: Float) {
        val acceleration = (target - position) * 2200f - velocity * 94f
        velocity += acceleration * dt
        position += velocity * dt
    }

    private fun emitCurrent() = emit(pathSample(position, pressure, time, tiltX, tiltY, hasPressure))

    companion object { private const val STEP = 1f / 120f }
}

private fun interpolate(a: Float, b: Float, t: Float) = a + (b - a) * t

private fun pathSample(pos: Vec, pressure: Float, time: Float, tiltX: Float, tiltY: Float, hasPressure: Boolean): Sample {
    val whole = time.toLong()
    return Sample(pos, pressure, time = whole, tiltX = tiltX, tiltY = tiltY, hasPressure = hasPressure,
        subMillisecond = time - whole.toFloat())
}
