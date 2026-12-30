package hehs.inkcanvas.qiqi.board

import kotlin.math.abs
import kotlin.math.atan2
import kotlin.math.round

internal enum class AdvancedSelectionMode { ROTATE, POINT_REFLECTION, AXIS_REFLECTION }

internal data class AdvancedSelectionTransform(
    val mode: AdvancedSelectionMode,
    val first: Vec? = null,
    val second: Vec? = null,
    val degrees: Float = 0f,
) {
    val ready: Boolean get() {
        val anchor = first?.takeIf(Vec::valid) ?: return false
        return when (mode) {
            AdvancedSelectionMode.ROTATE -> degrees.isFinite()
            AdvancedSelectionMode.POINT_REFLECTION -> true
            AdvancedSelectionMode.AXIS_REFLECTION -> second?.let { it.valid() && it.distance(anchor) > 1e-6f } == true
        }
    }
    val canApply get() = ready && (mode != AdvancedSelectionMode.ROTATE || abs(degrees) >= .001f)
    val matrix: Affine
        get() {
            if (!ready) return Affine.IDENTITY
            val anchor = checkNotNull(first)
            val local = when (mode) {
                AdvancedSelectionMode.ROTATE -> Affine.rotate(Math.toRadians(degrees.toDouble()).toFloat())
                AdvancedSelectionMode.POINT_REFLECTION -> Affine.scale(-1f)
                AdvancedSelectionMode.AXIS_REFLECTION -> {
                    val span = checkNotNull(second) - anchor
                    val unit = span * (1f / span.length())
                    val diagonal = unit.x * unit.x - unit.y * unit.y
                    val cross = 2f * unit.x * unit.y
                    Affine(a = diagonal, b = cross, c = cross, d = -diagonal)
                }
            }
            return Affine.about(anchor, local)
        }
}

/** Owns temporary reference points and the preview matrix. Applying them is a host command. */
internal class BoardAdvancedSelection(
    mode: AdvancedSelectionMode, private val sourceBounds: Box, val ids: Set<String>, val revision: Long,
) {
    private enum class Part { FIRST, SECOND, MOVE_FIRST, MOVE_SECOND, NEW_AXIS, AXIS, ANGLE }
    private data class Drag(val part: Part, val position: Vec, val before: AdvancedSelectionTransform)
    private var drag: Drag? = null
    var transform = AdvancedSelectionTransform(mode)
        private set
    val adjusting get() = drag != null
    val canApply get() = !adjusting && transform.canApply

    fun useCenter() {
        if (!adjusting && transform.mode == AdvancedSelectionMode.ROTATE)
            transform = transform.copy(first = sourceBounds.center)
    }

    fun setAngle(degrees: Float) {
        if (!adjusting && transform.mode == AdvancedSelectionMode.ROTATE && degrees.isFinite())
            transform = transform.copy(degrees = normalized(degrees))
    }

    fun rotationHandle(view: Affine, dp: Float): Vec? {
        val state = transform
        val pivot = state.first ?: return null
        if (state.mode != AdvancedSelectionMode.ROTATE) return null
        val center = view(pivot)
        var offset = view(sourceBounds.center) - center
        if (offset.length() < 24f * dp) offset = Vec(0f, -56f * dp)
        val length = offset.length()
        if (length <= 0f || !length.isFinite()) return null
        val handle = center + offset * (length.coerceIn(48f * dp, 104f * dp) / length)
        return view(state.matrix(view.inverse()(handle)))
    }

    fun begin(screen: Vec, view: Affine, dp: Float): Boolean {
        if (adjusting) return false
        val world = view.inverse()(screen)
        if (!world.valid()) return false
        val state = transform
        val first = state.first?.let(view::invoke)
        val second = state.second?.let(view::invoke)
        fun near(point: Vec) = point.distance(screen) <= 16f * dp
        val part = if (state.mode == AdvancedSelectionMode.AXIS_REFLECTION) {
            when {
                first != null && second != null -> when {
                    near(first) || near(second) -> if (first.distance(screen) <= second.distance(screen)) Part.MOVE_FIRST else Part.MOVE_SECOND
                    segmentDistance(screen, first, second) <= 10f * dp -> Part.AXIS
                    else -> Part.NEW_AXIS
                }
                first != null -> if (near(first)) Part.MOVE_FIRST else Part.SECOND
                else -> Part.NEW_AXIS
            }
        } else when {
            rotationHandle(view, dp)?.let(::near) == true -> Part.ANGLE
            first?.let(::near) == true -> Part.MOVE_FIRST
            else -> Part.FIRST
        }
        drag = Drag(part, world, state)
        move(screen, view, dp, snap = false)
        return true
    }

    fun move(screen: Vec, view: Affine, dp: Float, snap: Boolean) {
        val active = drag ?: return
        val world = view.inverse()(screen)
        if (!world.valid()) return
        val before = active.before
        val offset = world - active.position
        val moved = when (active.part) {
            Part.FIRST -> before.copy(first = world)
            Part.SECOND -> before.copy(second = world)
            Part.MOVE_FIRST -> before.copy(first = checkNotNull(before.first) + offset)
            Part.MOVE_SECOND -> before.copy(second = checkNotNull(before.second) + offset)
            Part.NEW_AXIS -> before.copy(first = active.position, second = world)
            Part.AXIS -> before.copy(first = checkNotNull(before.first) + offset, second = checkNotNull(before.second) + offset)
            Part.ANGLE -> before.copy(degrees = dragAngle(active, world, snap))
        }
        val first = moved.first
        val second = moved.second
        if (first?.valid() == false || second?.valid() == false) return
        transform = if (moved.mode == AdvancedSelectionMode.AXIS_REFLECTION && first != null && second != null &&
            view(first).distance(view(second)) < 8f * dp) {
            if (active.part == Part.NEW_AXIS) moved.copy(second = null) else before
        } else moved
    }

    fun end(cancel: Boolean) {
        val active = drag ?: return
        drag = null
        if (cancel) transform = active.before
    }

    private fun dragAngle(active: Drag, world: Vec, snap: Boolean): Float {
        val pivot = checkNotNull(active.before.first)
        val a = active.position - pivot
        val b = world - pivot
        if (a.length() < .01f || b.length() < .01f) return active.before.degrees
        val change = atan2(a.x * b.y - a.y * b.x, a.x * b.x + a.y * b.y)
        val next = active.before.degrees + Math.toDegrees(change.toDouble()).toFloat()
        return normalized(if (snap) round(next / 15f) * 15f else next)
    }

    private fun normalized(angle: Float) = Math.IEEEremainder(angle.toDouble(), 360.0).toFloat()
}
