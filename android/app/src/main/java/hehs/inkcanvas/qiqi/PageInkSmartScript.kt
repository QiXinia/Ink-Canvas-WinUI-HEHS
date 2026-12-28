package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.board.InkStyle
import hehs.inkcanvas.qiqi.board.SmartScriptGeometry
import hehs.inkcanvas.qiqi.board.SmartScriptSettings
import hehs.inkcanvas.qiqi.board.Stroke
import hehs.inkcanvas.qiqi.board.Vec
import hehs.inkcanvas.qiqi.board.smartBounds

/** Refine the interior of a newly drawn, single-page stroke without shifting its anchors. */
internal object PageInkSmartScript {
    fun refine(parts: List<PdfInkPart>, page: Int, height: Float, style: InkStyle, existing: List<Stroke>,
               settings: SmartScriptSettings): List<PdfInkPart> {
        val part = parts.singleOrNull() ?: return parts
        if (part.page != page || style.highlighter || part.samples.size !in 5..256 || existing.size > 512) return parts
        val original = part.samples
        val points = original.map { it.pos }
        val bounds = smartBounds(points, style.width)
        if (maxOf(bounds.width, bounds.height) > 220f) return parts
        fun interior(point: Vec, width: Float): Boolean {
            val margin = 2f + maxOf(width, style.width) * .5f
            return point.x >= margin && point.x <= INK_PAGE_WIDTH - margin &&
                point.y >= margin && point.y <= height - margin
        }
        if (!original.all { interior(it.pos, it.width) }) return parts
        val limit = style.width.coerceIn(1f, 3f)
        val protected = bounds.inflated(limit + 2f)
        var context = 0
        for (stroke in existing) {
            context += stroke.samples.size
            if (context > 12_000 || stroke.bounds.intersects(protected)) return parts
        }
        val options = settings.options(manual = true)
        val suggested = SmartScriptGeometry.refine(points, style.width, options.strength, options.straighten, options.optimizeCjk)
        val corrected = original.mapIndexed { i, sample ->
            if (i == 0 || i == original.lastIndex) sample else {
                val delta = suggested[i] - sample.pos
                val distance = delta.length()
                val point = if (distance > limit) sample.pos + delta * (limit / distance) else suggested[i]
                if (!interior(point, sample.width)) return parts
                sample.copy(pos = point)
            }
        }
        return if (corrected == original) parts else listOf(part.copy(samples = corrected))
    }
}
