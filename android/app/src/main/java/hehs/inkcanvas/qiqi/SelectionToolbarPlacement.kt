package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.board.Box
import hehs.inkcanvas.qiqi.board.Vec
import kotlin.math.max
import kotlin.math.min

/** Canvas, selection, and toolbar measurements all use the same window-local pixels. */
internal fun placeSelectionToolbar(work: Box, selection: Box, handles: List<Vec>, obstacles: List<Box>,
                                   size: Vec, gap: Float, handleRadius: Float): Box? {
    if (size.x <= 0f || size.y <= 0f || size.x > work.width || size.y > work.height) return null
    val x = selection.center.x - size.x / 2f
    val y = selection.center.y - size.y / 2f
    val protected = handles.map { Box.at(it).inflated(handleRadius) }
    val guarded = protected.fold(selection, Box::union)
    val candidates = buildList {
        add(Vec(x, selection.bottom + gap))
        add(Vec(x, selection.top - size.y - gap))
        add(Vec(selection.right + gap, y))
        add(Vec(selection.left - size.x - gap, y))
        if (protected.isNotEmpty()) {
            add(Vec(x, guarded.bottom + gap))
            add(Vec(x, guarded.top - size.y - gap))
            add(Vec(guarded.right + gap, y))
            add(Vec(guarded.left - size.x - gap, y))
        }
        for (obstacle in obstacles) {
            add(Vec(x, obstacle.top - size.y - gap))
            add(Vec(x, obstacle.bottom + gap))
        }
        add(Vec(work.left, work.top))
        add(Vec(work.right - size.x, work.top))
        add(Vec(work.left, work.bottom - size.y))
        add(Vec(work.right - size.x, work.bottom - size.y))
    }
    fun overlap(a: Box, b: Box) = max(0f, min(a.right, b.right) - max(a.left, b.left)) *
        max(0f, min(a.bottom, b.bottom) - max(a.top, b.top))
    val selected = selection.inflated(gap)
    val occupied = obstacles.map { it.inflated(gap * .5f) }
    var best: Box? = null
    var bestScore = Double.POSITIVE_INFINITY
    for ((index, position) in candidates.withIndex()) {
        val left = position.x.coerceIn(work.left, work.right - size.x)
        val top = position.y.coerceIn(work.top, work.bottom - size.y)
        val bounds = Box(left, top, left + size.x, top + size.y)
        if (protected.any { overlap(bounds, it) > 0f } || occupied.any { overlap(bounds, it) > 0f }) continue
        val distance = bounds.center.distance(selection.center).toDouble()
        val score = overlap(bounds, selected) * 100.0 + distance * distance * .001 + index * .01
        if (score < bestScore) {
            best = bounds
            bestScore = score
        }
    }
    return best
}
