package hehs.inkcanvas.qiqi.board

import android.graphics.Path
import kotlin.math.abs

/** A closed selection in view DIPs. The same even-odd rule defines its display and interior. */
internal class BoardSelectionRegion(points: List<Vec>, private val view: Affine) {
    private val loop = points.filter { it.x.isFinite() && it.y.isFinite() }
    private val box = loop.map(Box::at).reduceOrNull(Box::union)
    private val edges = loop.indices.map { i -> Edge(loop[i], loop[(i + 1) % loop.size]) }
    val valid = loop.size >= 3 && box != null && box.width >= 4f && box.height >= 4f && area() >= 16.0
    private val boundary by lazy { outline(loop, Path.FillType.EVEN_ODD) }
    private val worldLoop by lazy { loop.map(view.inverse()::invoke) }
    private val worldBox by lazy { worldLoop.map(Box::at).reduce(Box::union) }

    private class Edge(val first: Vec, val last: Vec) {
        val bounds = Box.between(first, last)
    }

    private fun area(): Double {
        if (loop.size < 3) return 0.0
        val anchor = loop.first()
        return edges.sumOf { edge ->
            val a = edge.first - anchor
            val b = edge.last - anchor
            abs(a.x.toDouble() * b.y - a.y.toDouble() * b.x)
        }
    }

    fun matches(item: Element, full: Boolean, ink: InkPainter): Boolean {
        val range = box ?: return false
        if (!valid || !item.bounds.transformed(view).intersects(range)) return false
        if (!full) return item.inLasso(worldLoop, worldBox)
        return when (item) {
            is BoardObject -> {
                val transform = item.transform.then(view)
                contains(outline(item.rect.corners().map(transform::invoke)))
            }
            is Stroke -> item.samples.isNotEmpty() && containsInk(item, ink)
        }
    }

    private fun contains(path: Path): Boolean {
        val remainder = Path()
        return !path.isEmpty && remainder.op(path, boundary, Path.Op.DIFFERENCE) && remainder.isEmpty
    }

    private fun containsInk(stroke: Stroke, ink: InkPainter): Boolean {
        val bounds = stroke.bounds.transformed(view)
        if (stroke.style.effectiveTaper != InkTaper.INK_WASH && !stroke.style.elliptical && containsBox(bounds)) return true
        // The first four brush paths are visible ink layers. The final path only masks dry gaps.
        val paths = ink.build(stroke)
        var seen = false
        val toView = view.androidMatrix()
        for (i in 0 until minOf(4, paths.size)) {
            if (paths[i].isEmpty) continue
            seen = true
            val outline = Path(paths[i]).apply { transform(toView) }
            if (!contains(outline)) return false
        }
        return seen
    }

    private fun containsBox(bounds: Box): Boolean {
        val rectangle = box ?: return false
        if (bounds.left < rectangle.left || bounds.right > rectangle.right ||
            bounds.top < rectangle.top || bounds.bottom > rectangle.bottom || !encloses(bounds.center)) return false
        val corners = bounds.corners()
        return edges.none { edge -> edge.bounds.intersects(bounds) &&
            (edge.first in bounds || edge.last in bounds || corners.indices.any { i ->
                segmentsCross(edge.first, edge.last, corners[i], corners[(i + 1) % corners.size])
            })
        }
    }

    private fun encloses(point: Vec): Boolean =
        inside(point, loop) || edges.any { point in it.bounds && segmentDistance(point, it.first, it.last) <= .0001f }

    private fun outline(points: List<Vec>, rule: Path.FillType = Path.FillType.WINDING) = Path().apply {
        fillType = rule
        if (points.isNotEmpty()) {
            moveTo(points[0].x, points[0].y)
            for (i in 1 until points.size) lineTo(points[i].x, points[i].y)
            close()
        }
    }
}
