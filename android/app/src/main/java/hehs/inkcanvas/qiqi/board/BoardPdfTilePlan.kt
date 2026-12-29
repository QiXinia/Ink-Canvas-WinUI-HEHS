package hehs.inkcanvas.qiqi.board

import kotlin.math.ceil
import kotlin.math.floor

internal const val BOARD_PDF_TILE_EDGE = 512

internal data class BoardPdfTilePlan(val width: Int, val height: Int, val columns: IntRange, val rows: IntRange)

/** Fit the entire visible area in the tile budget, including at the worst alignment between tiles. */
internal fun planBoardPdfTiles(width: Float, height: Float, region: Box, capacity: Int): BoardPdfTilePlan? {
    if (capacity < 1 || !width.isFinite() || !height.isFinite() || width <= 0 || height <= 0 ||
        region.width <= 0 || region.height <= 0 || region.left !in 0f..1f || region.top !in 0f..1f ||
        region.right !in 0f..1f || region.bottom !in 0f..1f) return null
    fun bucket(pixels: Float): Int {
        var value = 1
        while (value < pixels && value < 65_536) value *= 2
        return value
    }
    fun visible(span: Float, pixels: Int): Int = minOf(
        (pixels + BOARD_PDF_TILE_EDGE - 1) / BOARD_PDF_TILE_EDGE,
        ceil(span * pixels / BOARD_PDF_TILE_EDGE).toInt() + 1,
    )
    fun cells(start: Float, end: Float, pixels: Int): IntRange {
        val first = floor(start * pixels / BOARD_PDF_TILE_EDGE).toInt()
        val after = ceil(end * pixels / BOARD_PDF_TILE_EDGE).toInt()
        return first until maxOf(first + 1, after)
    }
    var fullWidth = bucket(width)
    var fullHeight = bucket(height)
    while (visible(region.width, fullWidth) * visible(region.height, fullHeight) > capacity) {
        fullWidth = (fullWidth / 2).coerceAtLeast(1)
        fullHeight = (fullHeight / 2).coerceAtLeast(1)
    }
    return BoardPdfTilePlan(fullWidth, fullHeight, cells(region.left, region.right, fullWidth),
        cells(region.top, region.bottom, fullHeight))
}
