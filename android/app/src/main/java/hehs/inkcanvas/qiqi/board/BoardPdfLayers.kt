package hehs.inkcanvas.qiqi.board

import kotlin.math.floor

internal data class PdfPaintBounds(val bounds: Box, val inkPoints: Int = 0, val occludesInk: Boolean = true,
                                   val group: String? = null)

private const val GRID_SIZE = 32
private const val GRID_VISITS = 90_000
private const val EDITABLE_POINTS = 50_000
private const val EDITABLE_STROKES = 4_096

/** PDF annotations sit above the raster. Keep an earlier stroke in the raster when a later item covers it. */
internal fun rasterizedPdfLayers(
    paint: List<PdfPaintBounds>, page: Box, margin: Float, budget: Int = GRID_VISITS,
): BooleanArray {
    val fixedGroups = mutableSetOf<String>()
    repeat(3) {
        val mask = classifyPdfLayers(paint, page, margin, budget, fixedGroups)
        for (index in paint.indices) if (mask[index]) paint[index].group?.let(fixedGroups::add)
        if (paint.indices.none { index -> !mask[index] && paint[index].group in fixedGroups }) return mask
        // A contour that now joins the raster also blocks earlier ink. Re-run in paint order.
    }
    return classifyPdfLayers(paint, page, margin, budget, fixedGroups, allGroupsFixed = true)
}

private fun classifyPdfLayers(
    paint: List<PdfPaintBounds>, page: Box, margin: Float, budget: Int, fixedGroups: Set<String>,
    allGroupsFixed: Boolean = false,
): BooleanArray {
    val rasterInk = BooleanArray(paint.size) { paint[it].inkPoints > 0 }
    if (!page.validPdfBounds() || !margin.isFinite() || margin < 0f) return rasterInk
    val grid = PdfOcclusionGrid(page, budget)
    var editablePoints = 0
    var editableStrokes = 0
    // Work from top to bottom. An ink stroke already placed into the raster can itself
    // cover an earlier stroke that would otherwise be raised above it as an annotation.
    for (index in paint.indices.reversed()) {
        val item = paint[index]
        if (!item.occludesInk) continue
        val guarded = item.bounds.inflated(margin)
        if (!guarded.validPdfBounds()) break
        val size = item.inkPoints
        val groupFixed = item.group != null && (allGroupsFixed || item.group in fixedGroups)
        if (size > 0 && !groupFixed && editablePoints + size <= EDITABLE_POINTS && editableStrokes < EDITABLE_STROKES &&
            grid.visit(guarded, mark = false)) {
            editablePoints += size
            editableStrokes++
            rasterInk[index] = false
        } else if (!grid.visit(guarded, mark = true)) break
    }
    return rasterInk
}

private fun Box.validPdfBounds() = left.isFinite() && top.isFinite() && right.isFinite() && bottom.isFinite() &&
    width.isFinite() && height.isFinite() && width > 0f && height > 0f

/** A bounded grid of occupied bounds avoids comparing every pair on dense boards. */
private class PdfOcclusionGrid(private val page: Box, private var visits: Int) {
    private val areas = FloatArray(GRID_SIZE * GRID_SIZE * 4) { index ->
        if (index % 4 < 2) Float.POSITIVE_INFINITY else Float.NEGATIVE_INFINITY
    }

    private fun cell(value: Float, start: Float, extent: Float): Int =
        floor((value - start) / extent * GRID_SIZE).toInt().coerceIn(0, GRID_SIZE - 1)

    fun visit(box: Box, mark: Boolean): Boolean {
        val x0 = cell(box.left, page.left, page.width)
        val x1 = cell(box.right, page.left, page.width)
        val y0 = cell(box.top, page.top, page.height)
        val y1 = cell(box.bottom, page.top, page.height)
        val count = (x1 - x0 + 1) * (y1 - y0 + 1)
        if (count > visits) {
            visits = 0
            return false
        }
        visits -= count
        for (y in y0..y1) for (x in x0..x1) {
            val offset = (y * GRID_SIZE + x) * 4
            if (mark) {
                areas[offset] = minOf(areas[offset], box.left)
                areas[offset + 1] = minOf(areas[offset + 1], box.top)
                areas[offset + 2] = maxOf(areas[offset + 2], box.right)
                areas[offset + 3] = maxOf(areas[offset + 3], box.bottom)
            } else if (box.left <= areas[offset + 2] && box.top <= areas[offset + 3] &&
                box.right >= areas[offset] && box.bottom >= areas[offset + 1]) return false
        }
        return true
    }
}
