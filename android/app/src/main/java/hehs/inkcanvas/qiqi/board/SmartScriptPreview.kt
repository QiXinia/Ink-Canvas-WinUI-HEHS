package hehs.inkcanvas.qiqi.board

import android.animation.ValueAnimator
import android.os.SystemClock
import kotlin.math.max
import kotlin.math.min

/** A display-only morph. The committed target is already in the page and its undo history. */
internal class SmartScriptPreview(
    private val invalidate: () -> Unit,
    private val now: () -> Long = SystemClock::uptimeMillis,
    private val enabled: () -> Boolean = ValueAnimator::areAnimatorsEnabled,
) {
    internal data class Frame(val bounds: (Stroke) -> Box?, val samples: (Stroke) -> List<Sample>?,
                              val selectionBounds: (List<Element>, Set<String>) -> Box?)

    private data class Transition(
        val from: List<Vec>, val fromWidths: FloatArray, val target: Stroke, val bounds: Box,
        val started: Long, val duration: Long, val cost: Int,
    ) {
        fun finished(at: Long) = at - started >= duration

        fun position(index: Int, progress: Float) = mix(from[index], target.samples[index].pos, progress)
        fun width(index: Int, progress: Float) = fromWidths[index] + (target.samples[index].width - fromWidths[index]) * progress

        fun progress(at: Long): Float {
            val elapsed = ((at - started).toFloat() / duration).coerceIn(0f, 1f)
            val remaining = 1f - elapsed
            return 1f - remaining * remaining * remaining
        }

        fun drawingBounds(at: Long): Box {
            val progress = progress(at)
            var left = Float.POSITIVE_INFINITY
            var top = Float.POSITIVE_INFINITY
            var right = Float.NEGATIVE_INFINITY
            var bottom = Float.NEGATIVE_INFINITY
            for (i in from.indices) {
                val point = position(i, progress)
                val radius = max(.025f, width(i, progress) * .5f)
                left = min(left, point.x - radius)
                top = min(top, point.y - radius)
                right = max(right, point.x + radius)
                bottom = max(bottom, point.y + radius)
            }
            return Box(left, top, right, bottom)
        }
    }

    private var transitions = emptyMap<String, Transition>()
    private var drawnAt = Long.MIN_VALUE
    private var foreground = true

    fun begin(previous: List<Stroke>, targets: Map<String, Stroke>, automatic: Boolean) {
        if (targets.isEmpty()) return
        if (!foreground || !enabled()) { clear(); return }
        val at = now()
        val updated = LinkedHashMap(transitions.filterValues { !it.finished(at) })
        updated.keys.removeAll(targets.keys)
        if (previous.isNotEmpty() && targets.size <= MAX_STROKES && targets.values.sumOf(::cost) <= MAX_POINTS) {
            val duration = if (automatic) ONLINE_MS else SELECTION_MS
            for (stroke in previous) {
                val target = targets[stroke.id] ?: continue
                if (stroke.samples.size !in 1..MAX_POINTS || target.samples.isEmpty()) continue
                val running = transitions[stroke.id]?.takeIf { it.target === stroke }
                val progress = running?.progress(drawnAt.coerceAtLeast(running.started)) ?: 0f
                val from = if (running != null) {
                    running.from.indices.map { index -> running.position(index, progress) }
                } else stroke.samples.map(Sample::pos)
                val positions = resample(from, target.samples.size)
                val widths = FloatArray(positions.size) { i ->
                    if (positions.size != stroke.samples.size) target.samples[i].width
                    else running?.width(i, progress) ?: stroke.samples[i].width
                }
                if (positions.indices.none { (positions[it] - target.samples[it].pos).lengthSquared() > .16f ||
                        kotlin.math.abs(widths[it] - target.samples[it].width) > .10f }) continue
                var bounds = target.bounds.union(stroke.bounds)
                for (i in positions.indices) bounds = bounds.union(Box.at(positions[i]).inflated(widths[i] / 2))
                updated[stroke.id] = Transition(positions, widths, target, bounds, at, duration, cost(target))
            }
        }
        var budget = updated.values.sumOf(Transition::cost)
        while (updated.size > MAX_STROKES || budget > MAX_POINTS) {
            val oldest = updated.entries.first()
            budget -= oldest.value.cost
            updated.remove(oldest.key)
        }
        val dirty = transitions.isNotEmpty() || updated.isNotEmpty()
        transitions = updated
        if (dirty) invalidate()
    }

    fun frame(): Frame? {
        if (transitions.isEmpty()) return null
        if (!enabled()) { transitions = emptyMap(); return null }
        val at = now()
        if (transitions.values.any { it.finished(at) }) transitions = transitions.filterValues { !it.finished(at) }
        if (transitions.isEmpty()) return null
        drawnAt = at
        val active = transitions
        fun transition(stroke: Stroke) = active[stroke.id]?.takeIf { it.target === stroke }
        invalidate()
        val samples: (Stroke) -> List<Sample>? = { stroke ->
            transition(stroke)?.let { track ->
                val progress = track.progress(at)
                track.target.samples.mapIndexed { i, sample -> sample.copy(pos = track.position(i, progress), width = track.width(i, progress)) }
            }
        }
        return Frame({ stroke -> transition(stroke)?.bounds }, samples) { elements, selected ->
            if (active.keys.none(selected::contains)) null else {
                var bounds: Box? = null
                for (element in elements) if (element.id in selected) {
                    val track = (element as? Stroke)?.let(::transition)
                    val box = track?.drawingBounds(at) ?: element.bounds
                    bounds = bounds?.union(box) ?: box
                }
                bounds
            }
        }
    }

    fun clear() {
        if (transitions.isEmpty()) return
        transitions = emptyMap()
        drawnAt = Long.MIN_VALUE
        invalidate()
    }

    fun setForeground(visible: Boolean) {
        foreground = visible
        if (!visible) clear()
    }

    private fun resample(from: List<Vec>, count: Int): List<Vec> {
        if (from.size == count) return from
        if (from.size == 1 || count == 1) return List(count) { from[0] }
        val arc = FloatArray(from.size)
        for (i in 1 until from.size) arc[i] = arc[i - 1] + from[i - 1].distance(from[i])
        val length = arc.last()
        if (length < .0001f) return List(count) { from[0] }
        var span = 1
        return List(count) { i ->
            val next = length * (i.toFloat() / (count - 1))
            while (span < arc.lastIndex && arc[span] < next) span++
            val t = ((next - arc[span - 1]) / max(.0001f, arc[span] - arc[span - 1])).coerceIn(0f, 1f)
            mix(from[span - 1], from[span], t)
        }
    }

    private fun cost(stroke: Stroke) = stroke.samples.size * if (stroke.style.effectiveTaper == InkTaper.INK_WASH) 4 else 1

    private companion object {
        const val ONLINE_MS = 190L
        const val SELECTION_MS = 220L
        const val MAX_STROKES = 12
        const val MAX_POINTS = 640
    }
}
