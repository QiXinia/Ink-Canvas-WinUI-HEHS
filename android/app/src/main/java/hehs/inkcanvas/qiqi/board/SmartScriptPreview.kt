package hehs.inkcanvas.qiqi.board

import android.animation.ValueAnimator
import android.os.SystemClock
import kotlin.math.abs

/** A short display-only transition. The document and history already contain the final strokes. */
internal class SmartScriptPreview(private val invalidate: () -> Unit) {
    private data class Transition(val from: Stroke, val target: Stroke)
    private var transitions = emptyMap<String, Transition>()
    private var started = 0L
    private var duration = 190L

    fun begin(previous: List<Stroke>, targets: Map<String, Stroke>, automatic: Boolean) {
        if (!ValueAnimator.areAnimatorsEnabled()) return
        transitions = buildMap {
            for (from in previous) {
                val target = targets[from.id] ?: continue
                if (from.samples.size != target.samples.size) continue
                if (from.samples.indices.any { i ->
                        val a = from.samples[i]
                        val b = target.samples[i]
                        (a.pos - b.pos).lengthSquared() > .16f || abs(a.width - b.width) > .25f
                    }) put(from.id, Transition(from, target))
            }
        }
        if (transitions.isEmpty()) return
        started = SystemClock.uptimeMillis()
        duration = if (automatic) 190L else 220L
        invalidate()
    }

    fun frame(): ((Stroke) -> List<Sample>?)? {
        if (transitions.isEmpty()) return null
        val t = (SystemClock.uptimeMillis() - started).toFloat() / duration
        if (t >= 1f) {
            clear()
            return null
        }
        val rest = 1f - t
        val eased = 1f - rest * rest * rest
        val active = transitions
        invalidate()
        return { stroke -> active[stroke.id]?.takeIf { it.target === stroke }?.let { track ->
            track.target.samples.mapIndexed { i, end ->
                val start = track.from.samples[i]
                end.copy(pos = mix(start.pos, end.pos, eased), width = start.width + (end.width - start.width) * eased)
            }
        } }
    }

    fun clear() { transitions = emptyMap() }
}
