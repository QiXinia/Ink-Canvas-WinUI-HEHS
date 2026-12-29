package hehs.inkcanvas.qiqi.board

import java.util.TreeMap
import kotlin.math.abs

/** Recognize an open crossbar for glyph placement while leaving contact and point protection separate. */
internal object SmartScriptCrossbars {
    private const val AMBIGUOUS_GAP = .75f
    private const val SEARCH_LIMIT = 16_000
    private data class Axis(val first: Vec, val last: Vec, val extent: Float, val vertical: Boolean)
    private data class Tip(val glyph: SmartGlyph, val stroke: SmartScriptStroke, val point: Vec,
                           val top: Boolean, val extent: Float, val support: Axis)
    private data class Offer(val bar: SmartGlyph, val tip: Tip, val gap: Float)

    fun merge(groups: MutableList<SmartGlyph>) {
        val axes = groups.flatMap(SmartGlyph::strokes).associateWith(::axis)
        val tips = TreeMap<Float, MutableList<Tip>>()
        for (glyph in groups) {
            if (glyph.strokes.size !in 2..12) continue
            for (stem in glyph.strokes) {
                val axis = axes[stem]?.takeIf(Axis::vertical) ?: continue
                val top = support(stem, axis, glyph, axes, top = true)
                val bottom = support(stem, axis, glyph, axes, top = false)
                val point = when {
                    top != null && bottom == null -> axis.last
                    bottom != null && top == null -> axis.first
                    else -> continue
                }
                tips.getOrPut(point.x) { mutableListOf() }.add(Tip(glyph, stem, point, bottom != null,
                    axis.extent, top ?: checkNotNull(bottom)))
            }
        }
        if (tips.isEmpty()) return
        val byTip = HashMap<Tip, MutableList<Offer>>()
        var budget = SEARCH_LIMIT
        for (glyph in groups) {
            val bar = glyph.strokes.singleOrNull() ?: continue
            val axis = axes[bar]?.takeUnless(Axis::vertical) ?: continue
            val left = axis.first.x + .20f * axis.extent
            val right = axis.first.x + .80f * axis.extent
            for (column in tips.subMap(left, true, right, true).values) for (tip in column) {
                if (--budget < 0) return
                if (!samePen(tip.stroke, bar) || axis.extent !in .35f * tip.extent..1.5f * tip.extent ||
                    !aligned(tip.support, axis)) continue
                val gap = gap(tip.point, tip.top, axis) ?: continue
                if (gap <= 0f || gap > minOf(24f, maxOf(2.5f, .22f * tip.extent))) continue
                byTip.getOrPut(tip) { mutableListOf() }.add(Offer(glyph, tip, gap))
            }
        }
        val byBar = byTip.values.mapNotNull(::unique).groupBy(Offer::bar)
        val merged = HashSet<SmartGlyph>()
        for (choice in byBar.values.mapNotNull(::unique)) {
            choice.tip.glyph.add(choice.bar.strokes.single())
            merged += choice.bar
        }
        groups.removeAll(merged)
    }

    private fun unique(offers: List<Offer>): Offer? {
        val choice = offers.minBy(Offer::gap)
        return choice.takeIf { offers.none { it !== choice && it.gap <= choice.gap + AMBIGUOUS_GAP } }
    }

    private fun support(stem: SmartScriptStroke, axis: Axis, glyph: SmartGlyph, axes: Map<SmartScriptStroke, Axis?>,
                        top: Boolean): Axis? {
        val point = if (top) axis.first else axis.last
        val bars = glyph.strokes.mapNotNull { stroke ->
            val bar = axes[stroke]?.takeUnless(Axis::vertical) ?: return@mapNotNull null
            if (!samePen(stem, stroke) || bar.extent !in .35f * axis.extent..1.5f * axis.extent) return@mapNotNull null
            val distance = abs(gap(point, top, bar) ?: return@mapNotNull null)
            if (distance <= .5f * (stroke.bounds.height + stem.source.style.width)) bar to distance else null
        }.sortedBy { it.second }
        val first = bars.firstOrNull() ?: return null
        return first.first.takeIf { bars.size == 1 || bars[1].second - first.second > AMBIGUOUS_GAP }
    }

    private fun gap(point: Vec, top: Boolean, bar: Axis): Float? {
        val position = (point.x - bar.first.x) / bar.extent
        if (position !in .20f.. .80f) return null
        val height = mix(bar.first, bar.last, position).y
        return if (top) point.y - height else height - point.y
    }

    private fun aligned(first: Axis, second: Axis): Boolean {
        val length = minOf(first.extent, second.extent)
        val overlap = minOf(first.last.x, second.last.x) - maxOf(first.first.x, second.first.x)
        return length >= .55f * maxOf(first.extent, second.extent) && overlap >= .60f * length
    }

    private fun axis(stroke: SmartScriptStroke): Axis? {
        val points = stroke.points
        if (stroke.micro || points.size < 3) return null
        val first = points.first()
        val last = points.last()
        val dx = abs(last.x - first.x)
        val dy = abs(last.y - first.y)
        val extent = maxOf(dx, dy)
        if (extent < 8f || minOf(dx, dy) > .25f * extent) return null
        var length = 0f
        for (i in 1 until points.size) length += points[i - 1].distance(points[i])
        if (first.distance(last) < .90f * length) return null
        val vertical = dy > dx
        val reverse = if (vertical) first.y > last.y else first.x > last.x
        return if (reverse) Axis(last, first, extent, vertical) else Axis(first, last, extent, vertical)
    }

    private fun samePen(a: SmartScriptStroke, b: SmartScriptStroke) =
        a.source.layer == b.source.layer && a.source.style.displayColor == b.source.style.displayColor
}
