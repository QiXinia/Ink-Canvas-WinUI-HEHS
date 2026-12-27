package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.board.EraserSweep
import hehs.inkcanvas.qiqi.board.MAX_ELEMENTS
import hehs.inkcanvas.qiqi.board.MAX_POINTS
import hehs.inkcanvas.qiqi.board.Stroke

/** Keep split fragments in paint order. A failed cut aborts the whole gesture, even across pages. */
internal fun EraserSweep.erasePage(ink: List<Stroke>, whole: Boolean): List<Stroke>? {
    // A geometry definition can span several strokes, for example a curve and its axes.
    var groups: MutableSet<String>? = null
    for (stroke in ink) {
        val group = stroke.group ?: continue
        if (groups?.contains(group) != true && hits(stroke)) {
            if (groups == null) groups = mutableSetOf()
            groups.add(group)
        }
    }
    var result: ArrayList<Stroke>? = null
    var samples = 0
    for ((index, stroke) in ink.withIndex()) {
        // A generated shape belongs to its definition. Cutting the outline would make
        // that definition invalid. Preserve the existing whole-object behaviour for it.
        val group = stroke.group
        val keep = when {
            group != null -> if (groups?.contains(group) == true) emptyList() else null
            !mayHit(stroke) -> null
            whole || stroke.shape || stroke.source != null -> if (hits(stroke)) emptyList() else null
            else -> {
                val parts = cut(stroke, MAX_ELEMENTS - (result?.size ?: index)) ?: return null
                parts.takeUnless { it.singleOrNull() === stroke }
            }
        }
        if (keep == null) {
            result?.add(stroke)
            samples += stroke.samples.size
        } else {
            if (result == null) result = ArrayList(ink.subList(0, index))
            samples += keep.sumOf { it.samples.size }
            result.addAll(keep)
        }
        if (samples > MAX_POINTS || (result?.size ?: 0) > MAX_ELEMENTS) return null
    }
    return result ?: ink
}
