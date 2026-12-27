package hehs.inkcanvas.qiqi.classroom

import kotlin.math.min

/** Regions scale with the board's viewport; store no pixels and require no capture permissions. */
internal data class FocusRegion(
    val x: Float = .5f, val y: Float = .48f, val radius: Float = .24f, val rectangle: Boolean = false,
) {
    fun project(width: Int, height: Int): Aperture {
        if (width <= 0 || height <= 0) return Aperture(0f, 0f, 0f, 0f)
        val ry = min(width, height) * radius.coerceIn(.06f, .5f)
        val rx = if (rectangle) min(ry * 1.6f, width / 2f) else ry
        return Aperture((x * width).coerceIn(rx, width - rx), (y * height).coerceIn(ry, height - ry), rx, ry)
    }

    fun scale(factor: Float) = copy(radius = (radius * factor).coerceIn(.06f, .5f))
}

internal data class Aperture(val x: Float, val y: Float, val rx: Float, val ry: Float)

internal class FocusSequence {
    companion object { const val MAX = 24 }
    private val regions = mutableListOf<FocusRegion>()
    val size get() = regions.size
    var index = -1
        private set

    fun add(area: FocusRegion): Boolean {
        if (size >= MAX) return false
        regions += area
        index = regions.lastIndex
        return true
    }

    fun step(forward: Boolean): FocusRegion? {
        if (size == 0) return null
        index = (index + (if (forward) 1 else -1) + size) % size
        return regions[index]
    }

    fun remove(): FocusRegion? {
        if (index >= 0) {
            regions.removeAt(index)
            index = min(index, regions.lastIndex)
        }
        return regions.getOrNull(index)
    }
}
