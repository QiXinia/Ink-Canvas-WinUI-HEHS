package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.board.Box
import hehs.inkcanvas.qiqi.board.Vec
import kotlin.math.ceil
import kotlin.math.max
import kotlin.math.min
import kotlin.math.sqrt

/** Positions live in page units. Only the final transform depends on pixel density or rotation. */
internal class PdfReadingViewport(val layout: PdfReadingLayout, first: Int) {
    private var width = 0
    private var height = 0
    private var centerX = layout.width * .5f
    private var centerY = layout.pages[first].top
    private var zoom = 1f
    private var wholePage = false
    private val ready get() = width > 0 && height > 0
    val scale get() = width * zoom / layout.width
    val widthFitted get() = zoom == 1f && !wholePage
    val verticalExtent get() = if (ready) (height / (scale * layout.height)).coerceAtMost(1.0).toFloat() else 1f
    val verticalPosition: Float get() {
        if (!ready) return 0f
        val halfHeight = height / (2.0 * scale)
        val range = layout.height - 2 * halfHeight
        return if (range <= 0) 0f else ((centerY - halfHeight) / range).coerceIn(0.0, 1.0).toFloat()
    }
    var selected = first
        private set

    fun resize(w: Int, h: Int) {
        if (w <= 0 || h <= 0) return
        val initial = !ready
        val top = if (initial) 0.0 else centerY - height / (2.0 * scale)
        width = w
        height = h
        when {
            initial -> jump(selected)
            wholePage -> fitPage()
            else -> {
                if (widthFitted) centerY = top + h / (2.0 * scale)
                constrain()
                if (selected !in visible()) jump(selected)
            }
        }
    }

    fun select(index: Int) {
        require(index in layout.pages.indices)
        selected = index
    }

    fun jump(index: Int) {
        select(index)
        if (!ready) return
        if (wholePage) return fitPage()
        val page = layout.pages[index]
        centerX = page.centerX
        centerY = page.top - 28 + height / (2 * scale)
        constrain()
    }

    fun fitWidth() {
        wholePage = false
        zoom = 1f
        jump(selected)
    }

    fun fitPage() {
        wholePage = true
        if (!ready) return
        val page = layout.pages[selected]
        val rowHeight = layout.rowHeight(selected)
        zoom = (height.toFloat() / (rowHeight + 56) * layout.width / width).coerceAtMost(1f)
        centerX = page.centerX
        centerY = page.top + rowHeight / 2
        constrain()
    }

    /** Search regions are fractions of the source page. */
    fun focus(index: Int, region: Box) {
        if (!ready || region.width <= 0f || region.height <= 0f) return jump(index)
        val page = layout.pages[index]
        select(index)
        wholePage = false
        val desired = min(.75f * width / (region.width * INK_PAGE_WIDTH), .5f * height / (region.height * page.height))
        zoom = (desired * layout.width / width).coerceIn(1f, 4f)
        centerX = page.left + region.center.x * INK_PAGE_WIDTH
        centerY = page.top + region.center.y * page.height
        constrain()
    }

    fun zoomAt(factor: Float, x: Float, y: Float) {
        if (!ready || !factor.isFinite() || factor <= 0f || !x.isFinite() || !y.isFinite()) return
        val before = scale
        wholePage = false
        zoom = (zoom * factor).coerceIn(min(zoom, .25f), 8f)
        val delta = 1f / before - 1f / scale
        centerX += (x - width / 2f) * delta
        centerY += (y - height / 2f) * delta
        constrain()
        selected = layout.readingPage(centerX, centerY, selected)
    }

    fun move(dx: Float, dy: Float) {
        if (!ready || !dx.isFinite() || !dy.isFinite()) return
        wholePage = false
        centerX += dx / scale
        centerY += dy / scale
        constrain()
        selected = layout.readingPage(centerX, centerY, selected)
    }

    private fun constrain() {
        val halfWidth = width / (2 * scale)
        val halfHeight = height / (2.0 * scale)
        centerX = if (layout.width <= halfWidth * 2) layout.width / 2
            else centerX.coerceIn(halfWidth, layout.width - halfWidth)
        centerY = if (layout.height <= halfHeight * 2) layout.height / 2
            else centerY.coerceIn(halfHeight, layout.height - halfHeight)
    }

    fun hit(x: Float, y: Float): Int? {
        if (!ready) return null
        val worldX = centerX + (x - width / 2f) / scale
        val worldY = centerY + (y - height / 2.0) / scale
        val index = layout.nearest(worldX, worldY)
        return index.takeIf { layout.pages[it].contains(worldX, worldY) }
    }

    fun origin(index: Int): Vec {
        val page = layout.pages[index]
        return Vec((page.left - centerX) * scale + width / 2f, ((page.top - centerY) * scale + height / 2.0).toFloat())
    }

    fun visible(): List<Int> {
        if (!ready) return emptyList()
        val halfHeight = height / (2.0 * scale)
        val halfWidth = width / (2 * scale)
        val top = centerY - halfHeight
        val bottom = centerY + halfHeight
        return layout.visible(top, bottom).filter {
            val page = layout.pages[it]
            page.bottom > top && page.top < bottom && page.right > centerX - halfWidth && page.left < centerX + halfWidth
        }
    }
}

/** Limit the sum of resident ARGB pixels. An in-flight replacement can use one extra slot. */
internal class PdfReadingBudget(heap: Long) {
    val bytes = (heap / 8).coerceIn(4L * 1024 * 1024, 32L * 1024 * 1024)
    private val edgeLimit = if (heap < 192L * 1024 * 1024) 1600 else 2400

    fun edge(visible: Int, pageHeight: Float, scale: Float): Int {
        require(visible > 0 && pageHeight > 0f && scale > 0f)
        val ratio = min(INK_PAGE_WIDTH, pageHeight) / max(INK_PAGE_WIDTH, pageHeight)
        val slot = bytes / (visible + 1) / 4
        val limit = min(edgeLimit, sqrt(slot / ratio).toInt())
        val desired = ceil(max(INK_PAGE_WIDTH, pageHeight) * scale / 256).toInt().coerceAtLeast(1) * 256
        var edge = min(limit, desired).coerceAtLeast(1)
        // Account for rasterSize rounding up the short side.
        while (edge > 1 && edge * ceil(edge * ratio).toLong() > slot) edge--
        return edge
    }
}
