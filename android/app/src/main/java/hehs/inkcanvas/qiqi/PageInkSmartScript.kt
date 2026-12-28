package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.board.InkStyle
import hehs.inkcanvas.qiqi.board.Box
import hehs.inkcanvas.qiqi.board.Sample
import hehs.inkcanvas.qiqi.board.SmartScriptGeometry
import hehs.inkcanvas.qiqi.board.SmartScriptSettings
import hehs.inkcanvas.qiqi.board.Stroke
import hehs.inkcanvas.qiqi.board.Vec
import hehs.inkcanvas.qiqi.board.segmentDistance
import hehs.inkcanvas.qiqi.board.segmentsCross
import hehs.inkcanvas.qiqi.board.smartBounds

/** Refine the interior of a newly drawn, single-page stroke without shifting its anchors. */
internal object PageInkSmartScript {
    private const val MAX_MOVE = .8f
    private const val EDGE = 4f + MAX_MOVE
    private const val CONTEXT_POINTS = 12_000
    private const val CONTACT_CHECKS = 16_000

    fun refine(parts: List<PdfInkPart>, page: Int, height: Float, style: InkStyle, existing: List<Stroke>,
               settings: SmartScriptSettings): List<PdfInkPart> {
        val part = parts.singleOrNull() ?: return parts
        if (part.page != page || !height.isFinite() || style.highlighter || style.wash != null || part.samples.size !in 5..256 ||
            existing.size > 512) return parts
        val original = part.samples
        val points = original.map { it.pos }
        val bounds = smartBounds(points, maxOf(style.width, original.maxOf(Sample::width)))
        if (bounds.left <= EDGE || bounds.top <= EDGE || bounds.right >= INK_PAGE_WIDTH - EDGE || bounds.bottom >= height - EDGE) return parts
        var length = 0f
        for (i in 1 until points.size) length += points[i - 1].distance(points[i])
        val chord = points.first().distance(points.last())
        if (length !in 8f..220f || chord > 90f && length <= chord * 1.06f ||
            mayTouch(original, style.width, bounds, existing)) return parts
        val options = settings.options(manual = true)
        val suggested = SmartScriptGeometry.refine(points, style.width, options.strength, options.straighten, options.optimizeCjk)
        val inner = 1 until original.lastIndex
        val deltas = inner.map { suggested[it] - points[it] }
        val center = Vec(deltas.sumOf { it.x.toDouble() }.div(deltas.size).toFloat(),
            deltas.sumOf { it.y.toDouble() }.div(deltas.size).toFloat())
        val offsets = deltas.map { it - center }
        val largest = offsets.maxOf(Vec::length)
        if (!largest.isFinite() || largest <= 1e-5f) return parts
        val fraction = minOf(1f, MAX_MOVE / largest)
        val corrected = original.mapIndexed { i, sample ->
            if (i !in inner) sample else sample.copy(pos = sample.pos + offsets[i - 1] * fraction)
        }
        return if (corrected == original) parts else listOf(part.copy(samples = corrected))
    }

    private fun mayTouch(points: List<Sample>, width: Float, bounds: Box, existing: List<Stroke>): Boolean {
        var budget = CONTEXT_POINTS
        var checks = CONTACT_CHECKS
        for (stroke in existing) {
            val target = stroke.samples
            if (target.isEmpty()) continue
            // An uncached bounds lookup also walks the underlying samples.
            budget -= target.size
            if (budget < 0) return true
            if (!stroke.bounds.inflated(MAX_MOVE + stroke.style.width * .5f).intersects(bounds)) continue
            for (i in 1 until points.size) {
                val a = points[i - 1]
                val b = points[i]
                val radius = maxOf(a.width, b.width, width) * .5f + MAX_MOVE
                for (j in 0 until maxOf(1, target.lastIndex)) {
                    if (--checks < 0) return true
                    val c = target[j]
                    val d = target[minOf(j + 1, target.lastIndex)]
                    val reach = radius + maxOf(c.width, d.width, stroke.style.width) * .5f
                    if (!Box.between(a.pos, b.pos).inflated(reach).intersects(Box.between(c.pos, d.pos))) continue
                    if (segmentsCross(a.pos, b.pos, c.pos, d.pos) || segmentDistance(a.pos, c.pos, d.pos) <= reach ||
                        segmentDistance(b.pos, c.pos, d.pos) <= reach || segmentDistance(c.pos, a.pos, b.pos) <= reach ||
                        segmentDistance(d.pos, a.pos, b.pos) <= reach) return true
                }
            }
        }
        return false
    }
}
