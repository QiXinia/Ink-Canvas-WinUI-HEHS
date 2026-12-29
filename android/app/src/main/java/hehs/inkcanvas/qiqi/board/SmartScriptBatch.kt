package hehs.inkcanvas.qiqi.board

import kotlin.math.floor

internal enum class SmartScriptEditResult {
    APPLIED, NO_CHANGE, WORK_LIMIT, FAILED, CANCELLED;

    val changed get() = this == APPLIED
}

internal class SmartScriptWorkLimit : RuntimeException(null, null, false, false)

/** One explicit edit gathers only fixed ink near its individual starting and proposed stroke bounds. */
internal class SmartScriptBatch(private val targets: List<Stroke>) {
    private var strokes = 0
    private var samples = 0
    private var comparisons = MAX_COMPARISONS
    private var segmentPairs = MAX_SEGMENT_PAIRS

    init { targets.forEach(::include) }

    private fun include(stroke: Stroke) {
        val size = stroke.samples.size
        samples += size
        if (++strokes > MAX_STROKES || size > MAX_STROKE_POINTS || samples > MAX_POINTS) throw SmartScriptWorkLimit()
    }

    fun compare() {
        if (--comparisons < 0) throw SmartScriptWorkLimit()
    }

    fun checkSegments(first: Int, second: Int) {
        segmentPairs -= first * second
        if (segmentPairs < 0) throw SmartScriptWorkLimit()
    }

    fun nearby(elements: List<Element>, proposed: Map<String, Stroke>): List<Stroke> {
        if (targets.isEmpty() || proposed.isEmpty()) return targets
        val layers = HashMap<Int, Regions>()
        val selected = targets.mapTo(HashSet(), Stroke::id)
        for (stroke in targets) {
            val regions = layers.getOrPut(stroke.layer, ::Regions)
            val original = stroke.bounds.inflated(CONTACT_MARGIN)
            regions.include(original)
            val moved = proposed[stroke.id]?.bounds?.inflated(CONTACT_MARGIN)
            if (moved != null && !moved.isInside(original)) regions.include(moved)
        }
        return buildList {
            addAll(targets)
            for (item in elements) {
                val stroke = item as? Stroke ?: continue
                val regions = layers[stroke.layer] ?: continue
                if (!SmartScriptEngine.inkCandidate(stroke) || stroke.id in selected || !regions.touches(stroke.bounds)) continue
                include(stroke)
                add(stroke)
            }
        }
    }

    private inner class Regions {
        private var outer: Box? = null
        private val all = ArrayList<Box>()
        private val wide = ArrayList<Box>()
        private val cells = HashMap<Long, MutableList<Box>>()

        fun include(bounds: Box) {
            outer = outer?.union(bounds) ?: bounds
            all += bounds
            val tiles = Tiles(bounds)
            if (tiles.wide) wide += bounds
            else for (x in tiles.left..tiles.right) for (y in tiles.top..tiles.bottom) {
                cells.getOrPut(key(x, y)) { ArrayList() }.add(bounds)
            }
        }

        fun touches(bounds: Box): Boolean {
            if (outer?.intersects(bounds) != true) return false
            fun intersects(area: Box): Boolean {
                compare()
                return area.intersects(bounds)
            }
            val tiles = Tiles(bounds)
            if (tiles.wide) return all.any(::intersects)
            if (wide.any(::intersects)) return true
            for (x in tiles.left..tiles.right) for (y in tiles.top..tiles.bottom) {
                if (cells[key(x, y)]?.any(::intersects) == true) return true
            }
            return false
        }
    }

    private class Tiles(bounds: Box) {
        val left = coord(bounds.left)
        val right = coord(bounds.right)
        val top = coord(bounds.top)
        val bottom = coord(bounds.bottom)
        val wide get() = (right - left + 1).toLong() * (bottom - top + 1) > MAX_CELLS_PER_BOX

        private fun coord(value: Float): Int {
            if (!value.isFinite() || value !in -MAX_COORDINATE * 2f..MAX_COORDINATE * 2f) throw SmartScriptWorkLimit()
            return floor(value / CELL_SIZE).toInt()
        }
    }

    private fun key(x: Int, y: Int): Long = (x.toLong() shl 32) or (y.toLong() and 0xffffffffL)

    private fun Box.isInside(other: Box): Boolean = left >= other.left && top >= other.top &&
        right <= other.right && bottom <= other.bottom

    private companion object {
        const val CELL_SIZE = 96f
        const val CONTACT_MARGIN = 36f
        const val MAX_CELLS_PER_BOX = 96
        const val MAX_STROKES = 4_096
        const val MAX_STROKE_POINTS = 8_192
        const val MAX_POINTS = 180_000
        const val MAX_COMPARISONS = 260_000
        const val MAX_SEGMENT_PAIRS = 2_800_000
    }
}
