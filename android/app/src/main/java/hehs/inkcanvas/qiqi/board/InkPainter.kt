package hehs.inkcanvas.qiqi.board

import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.Path
import android.util.LruCache
import kotlin.math.PI
import kotlin.math.max
import kotlin.math.min

internal class InkPainter {
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG)
    private val cached = object : LruCache<String, Mesh>(72_000) {
        override fun sizeOf(key: String, value: Mesh) = value.cost
    }
    private var live: BrushDynamics? = null
    private var liveWash: WashCache? = null

    private class Mesh(val stroke: Stroke, val paths: Array<Path>, val cost: Int)

    private class WashCache(style: InkStyle) {
        private val brush = WashGeometry(style)
        private val stable = Array(5) { Path() }
        private var first = 0

        fun build(points: List<Sample>, stableCount: Int): Array<Path> {
            brush.extend(points)
            while (first + WashGeometry.CHUNK < points.lastIndex &&
                brush.frozen(first + WashGeometry.CHUNK, stableCount)) {
                brush.emit(points, first, first + WashGeometry.CHUNK) { layer, data -> stable[layer].polygon(data) }
                first += WashGeometry.CHUNK
            }
            val paths = Array(5) { Path(stable[it]) }
            var cursor = first
            while (cursor < points.lastIndex) {
                val end = min(cursor + WashGeometry.CHUNK, points.lastIndex)
                brush.emit(points, cursor, end) { layer, data -> paths[layer].polygon(data) }
                cursor = end
            }
            return paths
        }
    }

    fun clear() {
        cached.evictAll()
        endLive()
    }
    fun endLive() {
        live = null
        liveWash = null
    }

    fun draw(canvas: Canvas, stroke: Stroke, selectionTint: Int = 0) {
        val paths = cached.get(stroke.id)?.takeIf { it.stroke === stroke }?.paths ?: run {
            val built = build(stroke)
            cached.put(stroke.id, Mesh(stroke, built, 24 + stroke.samples.size * if (built.size > 1) 24 else 1))
            built
        }
        paint(canvas, stroke.style.displayColor, paths)
        if (selectionTint != 0) paint(canvas, selectionTint, paths)
    }

    fun drawLive(canvas: Canvas, brush: BrushDynamics) {
        if (live !== brush) {
            live = brush
            liveWash = if (brush.style.effectiveTaper == InkTaper.INK_WASH) WashCache(brush.style) else null
        }
        val wash = liveWash
        val paths = if (wash != null && canWash(brush.samples)) wash.build(brush.samples, brush.stableCount)
            else arrayOf(outline(brush.samples, brush.style))
        paint(canvas, brush.style.displayColor, paths)
    }

    fun drawPreview(canvas: Canvas, style: InkStyle, samples: List<Sample>) {
        paint(canvas, style.displayColor, arrayOf(outline(samples, style)))
    }

    fun drawMorphed(canvas: Canvas, target: Stroke, samples: List<Sample>, selectionTint: Int = 0) {
        val paths = if (target.style.effectiveTaper == InkTaper.INK_WASH) build(target.copy(samples = samples))
            else arrayOf(outline(samples, target.style))
        paint(canvas, target.style.displayColor, paths)
        if (selectionTint != 0) paint(canvas, selectionTint, paths)
    }

    private fun paint(canvas: Canvas, color: Int, paths: Array<Path>) {
        paint.color = color
        if (paths.size == 1) {
            canvas.drawPath(paths[0], paint)
            return
        }
        for (i in WashGeometry.OPACITY.indices) {
            if (paths[i].isEmpty) continue
            val count = canvas.save()
            if (i != 1 && !paths[4].isEmpty) canvas.clipOutPath(paths[4])
            paint.alpha = (color ushr 24) * WashGeometry.OPACITY[i] / 255
            canvas.drawPath(paths[i], paint)
            canvas.restoreToCount(count)
        }
    }

    private fun canWash(points: List<Sample>): Boolean {
        if (points.size !in 2..18_000) return false
        var estimate = 0
        for (i in 1 until points.size) {
            estimate += min(128, 1 + (points[i].pos.distance(points[i - 1].pos) / 3f).toInt())
            if (estimate > 18_000) return false
        }
        return true
    }

    internal fun build(stroke: Stroke): Array<Path> {
        val contours = stroke.source?.contours
        if (!contours.isNullOrEmpty()) {
            val path = Path()
            path.fillType = Path.FillType.EVEN_ODD
            var offset = 0
            for (length in contours) {
                for (i in 0 until length) {
                    val p = stroke.samples[offset + i].pos
                    if (i == 0) path.moveTo(p.x, p.y) else path.lineTo(p.x, p.y)
                }
                path.close()
                offset += length
            }
            return arrayOf(path)
        }
        if (!stroke.shape && stroke.style.effectiveTaper == InkTaper.INK_WASH && canWash(stroke.samples)) {
            return WashCache(stroke.style).build(stroke.samples, stroke.samples.size)
        }
        return arrayOf(outline(stroke.samples, stroke.style))
    }

    /** Build one filled path per stroke so overlapping marker segments get the alpha only once. */
    private fun outline(samples: List<Sample>, style: InkStyle): Path {
        val path = Path()
        val nib = if (style.elliptical) Affine(d = .5f).then(
            Affine.rotate(style.nibRotation - PI.toFloat() / 4)) else Affine.IDENTITY
        val inverse = nib.inverse()
        var previous: Vec? = null
        var radius = 0f
        for (sample in samples) {
            val point = inverse(sample.pos)
            val r = max(.025f, sample.width / 2)
            path.addCircle(point.x, point.y, r, Path.Direction.CW)
            val last = previous
            if (last != null) {
                val v = point - last
                val distance = v.length()
                if (distance > .0001f) {
                    val normal = Vec(-v.y / distance, v.x / distance)
                    path.moveTo(last.x + normal.x * radius, last.y + normal.y * radius)
                    path.lineTo(last.x - normal.x * radius, last.y - normal.y * radius)
                    path.lineTo(point.x - normal.x * r, point.y - normal.y * r)
                    path.lineTo(point.x + normal.x * r, point.y + normal.y * r)
                    path.close()
                }
            }
            previous = point
            radius = r
        }
        if (style.elliptical) path.transform(nib.androidMatrix())
        return path
    }
}

private fun Path.polygon(vertices: FloatArray) {
    moveTo(vertices[0], vertices[1])
    for (i in 2 until vertices.size step 2) lineTo(vertices[i], vertices[i + 1])
    close()
}
