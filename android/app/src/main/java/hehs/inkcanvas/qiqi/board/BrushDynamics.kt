package hehs.inkcanvas.qiqi.board

import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.exp
import kotlin.math.max
import kotlin.math.min
import kotlin.math.pow

/** Same per-contact filter and pressure curves as InkCanvas.Core.Ink. */
internal class BrushDynamics(
    val style: InkStyle, private val filterPositions: Boolean = true,
    private val tailPoints: Int = 10, private val headPoints: Int = 4, private val tipRatio: Float = .2f
) {
    private val kind = style.effectiveTaper
    private val base = style.width
    private val points = ArrayList<Sample>()
    private val filter = if (filterPositions && kind >= InkTaper.SMOOTH && style.writing.path != StrokePathMode.MODELED)
        OneEuroFilter() else null
    private val path = when (style.writing.path) {
        StrokePathMode.SIMPLE -> null
        StrokePathMode.CURVED -> CurvedStrokePath(::append)
        StrokePathMode.MODELED -> ModeledStrokePath(::append)
    }
    private var pressure: DevicePressure? = null
    private val simulated = if (kind >= InkTaper.SMOOTH) SimulatedTaper(kind, base, style.writing) else null
    private var completed = false
    var lastInputPressure = .5f
        private set
    val samples: List<Sample> get() = points
    /** Only for legacy records that did not store widths or a device-pressure flag. */
    fun restoreLegacyPressure(): List<Sample> {
        if (kind !in InkTaper.SMOOTH..InkTaper.CALLIGRAPHY) return points
        return points.map {
            val scale = if (it.pressure <= .5f) .45f + 1.1f * it.pressure else 1 + .7f * (it.pressure - .5f)
            it.copy(width = it.width * scale)
        }
    }

    val stableCount: Int get() = when {
        completed || pressure != null -> points.size
        kind == InkTaper.TAIL -> max(0, points.size - max(2, tailPoints))
        kind >= InkTaper.NATURAL -> checkNotNull(simulated).stable
        else -> points.size
    }

    fun add(packet: Sample) {
        if (completed || points.size > MAX_POINTS) return
        lastInputPressure = packet.pressure
        val point = packet.copy(
            pos = filter?.update(packet.pos, packet.time) ?: packet.pos,
            pressure = if (packet.pressure.isFinite()) packet.pressure.coerceIn(0f, 1f) else .5f,
            hasPressure = packet.hasPressure && packet.pressure.isFinite(), width = 0f,
            tiltX = packet.tiltX.takeIf(Float::isFinite)?.coerceIn(-89f, 89f) ?: 0f,
            tiltY = packet.tiltY.takeIf(Float::isFinite)?.coerceIn(-89f, 89f) ?: 0f,
        )
        if (path == null) append(point) else path.add(point)
    }

    fun complete() {
        if (completed) return
        path?.finish()
        completed = true
    }

    private fun append(point: Sample) {
        if (points.size > MAX_POINTS) return
        if (point.hasPressure && pressure == null) pressure = DevicePressure(style)
        val hardware = pressure
        if (hardware != null) {
            // Once the device reports pressure it remains authoritative, even across missing packets.
            points.add(point.copy(width = hardware.update(point)))
            return
        }

        points.add(point)
        val tip = points.lastIndex
        when (kind) {
            InkTaper.NONE -> settle(points, tip, base)
            InkTaper.TAIL -> {
                val n = max(2, tailPoints)
                for (i in max(0, tip - n + 1)..tip) {
                    settle(points, i, base * (tipRatio + (1 - tipRatio) * (tip - i) / (n - 1)))
                }
                if (tip < headPoints) {
                    settle(points, tip, base * (tipRatio + (1 - tipRatio) * (tip + 1) / (headPoints + 1)))
                }
            }
            InkTaper.VELOCITY -> {
                val speed = if (tip < 2) .1f else {
                    val p = points[tip - 1].pos
                    (points[tip - 2].pos.distance(p) + p.distance(point.pos)) / 20f
                }
                val ratio = when {
                    speed >= .25f -> 1f - .6f * (min(speed, 1.5f) - .3f) / 1.2f
                    speed < .05f -> 1f + .8f * (.05f - speed) / .05f
                    else -> 1f
                }
                settle(points, tip, base * ratio.coerceIn(.15f, 1.8f))
            }
            else -> checkNotNull(simulated).apply(points)
        }
    }
}

private fun settle(points: MutableList<Sample>, index: Int, width: Float) {
    val p = points[index]
    if (width > p.width) points[index] = p.copy(width = width)
}

private class OneEuroFilter {
    private var previous = Vec(0f, 0f)
    private var filtered = previous
    private var velocity = previous
    private var time: Long? = null

    fun update(pos: Vec, millis: Long): Vec {
        val elapsed = millis - (time ?: millis)
        time = millis
        if (elapsed !in 1..200) {
            previous = pos
            velocity = Vec(0f, 0f)
            filtered = pos
            return pos
        }
        val seconds = elapsed * .001f
        fun alpha(cutoff: Float) = (1 / (1 + 1 / (2 * PI * cutoff * seconds))).toFloat()
        velocity += ((pos - previous) * (1 / seconds) - velocity) * alpha(4f)
        filtered += (pos - filtered) * alpha(3f + .04f * velocity.length())
        val error = pos - filtered
        val distance = error.length()
        if (distance > 2.5f) filtered = pos - error * (2.5f / distance)
        previous = pos
        return filtered
    }
}

private class DevicePressure(style: InkStyle) {
    private val soft = style.effectiveTaper.let {
        it == InkTaper.SOFT || it == InkTaper.CALLIGRAPHY || it == InkTaper.INK_WASH
    }
    private val minimum = if (style.highlighter) .3f else if (soft) .04f else .12f
    private val maximum = if (style.highlighter) 1.4f else if (soft) 2f else 1.75f
    private val width = style.width
    private val curve = style.writing.curve
    private val calibration = style.writing.calibration.normalized()
    private val linear = curve == PressureCurve.LINEAR && calibration.isDefault
    private var previous = 0f
    private var filtered = 0f
    private var time: Float? = null

    fun update(p: Sample): Float {
        if (p.hasPressure) previous = p.pressure
        val now = p.preciseTime.toFloat()
        val elapsed = time?.let { now - it }
        val delta = previous - filtered
        val change = abs(delta)
        val response = when {
            elapsed == 0f -> .5f
            elapsed != null && elapsed > 0f && elapsed < 100f -> {
                val tau = if (delta < 0f && change < .12f) 6f + 10f * (1f - change) else 4f + 8f * (1f - change)
                1f - exp(-elapsed / tau)
            }
            else -> 1f
        }
        filtered += response * delta
        time = now
        if (curve == PressureCurve.CONSTANT) return max(.05f, width)
        val unit = (if (linear) filtered else curve.evaluate(filtered, calibration)) * 2f
        val ratio = if (unit <= 1f) {
            minimum + (1 - minimum) * if (soft) unit * unit else unit
        } else {
            1 + (maximum - 1) * (unit - 1)
        }
        return max(.05f, width * ratio)
    }
}

private class SimulatedTaper(private val kind: InkTaper, private val base: Float, writing: InkWritingOptions) {
    private val curve = writing.curve
    private val calibration = writing.calibration.normalized()
    private val linear = curve == PressureCurve.LINEAR && calibration.isDefault
    private val widths = FloatArray(64)
    private val distances = FloatArray(64)
    private var travelled = 0f
    private var headDistance = 0f
    private var speed: Float? = null
    private var ratio = 0f
    var stable = 0
        private set

    fun apply(points: MutableList<Sample>) {
        val i = points.lastIndex
        val current = points[i]
        val last = points.getOrNull(i - 1) ?: current
        val dist = current.pos.distance(last.pos)
        val dt = current.preciseTime.toFloat() - last.preciseTime.toFloat()
        val timed = dt > 0f && dt <= 200f
        travelled += dist
        if (timed) {
            val v = dist / dt
            speed = speed?.let { it + (1 - exp(-dt / 35f)) * (v - it) } ?: v
        }
        val unit = speed?.let { ((it - .03f) / (1.8f + base * .04f)).coerceIn(0f, 1f) } ?: .35f
        val virtualPressure = 1f - smooth(unit)
        val simulated = if (linear) virtualPressure else curve.evaluate(virtualPressure, calibration)
        var target = if (curve == PressureCurve.CONSTANT) 1f else when (kind) {
            InkTaper.SMOOTH -> .82f + .18f * simulated
            InkTaper.SOFT -> .42f + .66f * simulated.pow(.85f)
            InkTaper.CALLIGRAPHY -> .24f + 1.05f * simulated.pow(1.25f)
            InkTaper.INK_WASH -> .45f + .75f * simulated.pow(.85f)
            else -> .38f + .72f * simulated
        }
        val wash = kind == InkTaper.INK_WASH
        val brush = wash || kind == InkTaper.CALLIGRAPHY
        if (brush && i > 1) {
            val a = last.pos - points[i - 2].pos
            val b = current.pos - last.pos
            if (a.length() > .1f && dist > .1f) {
                val dot = (a.x * b.x + a.y * b.y) / (a.length() * dist)
                target *= 1 + .09f * (1 - dot)
            }
        }
        val response = if (timed) 1 - exp(-dt / 22f) else 1f
        ratio += response * (target - ratio)
        if (kind == InkTaper.SMOOTH || kind == InkTaper.SOFT) {
            settle(points, i, base * ratio)
            return
        }
        val tip = if (brush) .09f else .18f
        val headLength = if (wash) 6f else max(5f, base * 1.6f)
        if (headDistance < headLength) headDistance = max(headDistance, current.pos.distance(points[0].pos))
        val head = tip + (1 - tip) * smooth((headDistance / headLength).coerceIn(0f, 1f))
        widths[i % 64] = base * ratio * head
        distances[i % 64] = travelled
        val tailLength = if (wash) 12f else max(10f, base * if (brush) 4f else 2.5f)
        stable = max(stable, i - 63)
        for (j in stable..i) {
            val progress = ((travelled - distances[j % 64]) / tailLength).coerceIn(0f, 1f)
            val cubic = 1 - (1 - progress).pow(3)
            settle(points, j, widths[j % 64] * (tip + (1 - tip) * cubic))
            if (progress >= 1) stable = j + 1
        }
    }

    private fun smooth(v: Float) = v * v * (3 - 2 * v)
}
