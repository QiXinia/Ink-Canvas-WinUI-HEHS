package hehs.inkcanvas.qiqi.geometry

import android.content.Context
import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.Path
import android.graphics.RectF
import android.graphics.Typeface
import android.view.MotionEvent
import android.view.View
import android.view.ViewConfiguration
import hehs.inkcanvas.qiqi.FeatureHost
import hehs.inkcanvas.qiqi.InkStrings
import hehs.inkcanvas.qiqi.InkUi
import java.math.BigDecimal
import java.math.MathContext
import kotlin.math.*

internal fun number(value: Double, digits: Int = 9) = if (!value.isFinite()) "—" else
    BigDecimal.valueOf(value).round(MathContext(digits)).stripTrailingZeros().toPlainString()

/** Native drawing and gesture handling. A pointer sequence changes the undo stack at most once. */
internal class GeometrySurface(
    private val ui: InkUi, private val editor: ConstructionEditor,
    private val changed: (PickResult) -> Unit,
    private val edit: (GeoItem) -> Unit,
    private val viewport: (PlotDefinition) -> Unit,
    private val inspect: (Point) -> Unit
) : View(ui.context) {
    /** Standalone preview for the layout editor, using the same bundled fonts as the active workspace. */
    constructor(context: Context) : this(
        (context as? FeatureHost)?.ui ?: InkUi(context,
            InkStrings(context.assets, null, context.resources.configuration.locales[0]), false),
        ConstructionEditor(Construction.triangle()), {}, {}, {}, {}
    )

    private val dp = resources.displayMetrics.density
    private val slop = ViewConfiguration.get(context).scaledTouchSlop
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        strokeJoin = Paint.Join.ROUND
        strokeCap = Paint.Cap.ROUND
        typeface = Typeface.create("sans-serif-medium", Typeface.NORMAL)
        textSize = 12f * dp
    }
    private val path = Path()
    private var center = Point.ZERO
    private var scale = 1.0
    private var fitPending = true
    private var userView = false
    private val middle get() = Point(width / 2.0, height / 2.0)
    private fun screen(p: Point) = Point((p.x - center.x) * scale + width / 2.0, (center.y - p.y) * scale + height / 2.0)
    private fun world(p: Point) = Point((p.x - width / 2.0) / scale + center.x, (height / 2.0 - p.y) / scale + center.y)
    private val plotScale get() = max(.01, min(width / PlotDefinition.WIDTH, height / PlotDefinition.HEIGHT))
    private fun chart(p: Point) = (p - middle) * (1.0 / plotScale) + PlotDefinition.frame.center
    private var plot: PlotDefinition? = null
    private var mesh: PlotMesh? = null
    private var probe: Point? = null
    var showGrid = true
    var showAxes = true
    var showLabel = true

    // Transform the cached curve under the fingers. Resample only when the user releases.
    private var down = Point.ZERO
    private var last = Point.ZERO
    private var downCenter = center
    private var downScale = scale
    private var distance = 1.0
    private var factor = 1.0
    private var pinching = false
    private var moving = false
    private var ended = true
    private var hit: String? = null

    init {
        isClickable = true
        isFocusable = true
        background = ui.round(ui.card, 9)
        clipToOutline = true
    }

    fun setPlot(definition: PlotDefinition?, data: PlotMesh?) {
        if (definition != plot) {
            end(false)
            probe = null
        }
        plot = definition
        mesh = data
        invalidate()
    }

    fun fit() {
        end(false)
        if (width <= 0 || height <= 0) { fitPending = true; return }
        val bounds = editor.model.scene.bounds
        center = bounds.center
        scale = min(width / max(5.0, bounds.right - bounds.left),
            height / max(5.0, bounds.high - bounds.low)) * .75
        fitPending = false
        userView = false
        invalidate()
    }

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) {
        if (w <= 0 || h <= 0) return
        end(false)
        if (fitPending || !userView || oldw <= 0 || oldh <= 0) fit()
        else scale *= min(w, h).toDouble() / min(oldw, oldh)
    }

    private fun grid(canvas: Canvas, bounds: RectF, origin: Point, sx: Double, sy: Double, axes: Boolean) {
        paint.strokeWidth = max(.8f, .65f * dp)
        paint.textSize = 11f * dp
        paint.style = Paint.Style.FILL
        val left = bounds.left.toDouble()
        val top = bounds.top.toDouble()
        val right = bounds.right.toDouble()
        val bottom = bounds.bottom.toDouble()
        val labelX = (origin.x + 5 * dp).coerceIn(left + 3 * dp, max(left + 3 * dp, right - 36 * dp))
        val labelY = (origin.y + 15 * dp).coerceIn(top + 12 * dp, max(top + 12 * dp, bottom - 3 * dp))
        fun ticks(start: Double, stop: Double, offset: Double, ratio: Double, draw: (Float, String) -> Unit) {
            val step = 52 * dp / abs(ratio)
            val unit = 10.0.pow(floor(log10(step)))
            val increment = unit * when {
                step <= unit -> 1
                step <= 2 * unit -> 2
                step <= 5 * unit -> 5
                else -> 10
            }
            val first = ceil((start - offset) / (ratio * increment))
            for (i in 0..100) {
                val v = (first + i) * increment
                val at = offset + v * ratio
                if (at > stop) break
                if (at >= start && v != 0.0) draw(at.toFloat(), number(v, 8))
            }
        }
        if (showGrid) {
            ticks(left, right, origin.x, sx) { x, value ->
                paint.color = ui.border
                canvas.drawLine(x, bounds.top, x, bounds.bottom, paint)
                if (axes && paint.measureText(value) < 52 * dp && x + 4 * dp + paint.measureText(value) <= right) {
                    paint.color = ui.secondary
                    canvas.drawText(value, x + 3 * dp, labelY.toFloat(), paint)
                }
            }
            ticks(top, bottom, origin.y, sy) { y, value ->
                paint.color = ui.border
                canvas.drawLine(bounds.left, y, bounds.right, y, paint)
                if (axes) {
                    paint.color = ui.secondary
                    val label = if (value.startsWith('-')) value.drop(1) else "-$value"
                    canvas.drawText(label, labelX.toFloat(), y - 3 * dp, paint)
                }
            }
        }
        if (axes) {
            paint.color = ui.secondary
            paint.strokeWidth = dp
            if (origin.x in left..right) canvas.drawLine(origin.x.toFloat(), bounds.top, origin.x.toFloat(), bounds.bottom, paint)
            if (origin.y in top..bottom) canvas.drawLine(bounds.left, origin.y.toFloat(), bounds.right, origin.y.toFloat(), paint)
        }
    }

    override fun onDraw(canvas: Canvas) {
        val def = plot
        if (def != null) drawPlot(canvas, def) else drawConstruction(canvas)
    }

    private fun drawPlot(canvas: Canvas, def: PlotDefinition) {
        val unit = plotScale
        val rect = RectF((width / 2 - unit * 320).toFloat(), (height / 2 - unit * 240).toFloat(),
            (width / 2 + unit * 320).toFloat(), (height / 2 + unit * 240).toFloat())
        val offset = Point(rect.left.toDouble(), rect.top.toDouble())
        val drag = if (moving) last - down * factor else Point.ZERO
        val k = factor * unit
        canvas.save()
        canvas.clipRect(rect)
        canvas.drawColor(ui.surface)
        grid(canvas, rect, def.screen(0.0, 0.0) * k + offset * factor + drag,
            k * PlotDefinition.WIDTH / def.xRange, k * PlotDefinition.HEIGHT / def.yRange, def.axes)
        canvas.translate((offset.x * factor + drag.x).toFloat(), (offset.y * factor + drag.y).toFloat())
        canvas.scale(k.toFloat(), k.toFloat())
        paint.strokeWidth = 2.25f * dp / k.toFloat()
        paint.style = Paint.Style.STROKE
        paint.color = ui.accent
        path.rewind()
        for (line in mesh?.paths.orEmpty()) {
            if (line.isEmpty()) continue
            path.moveTo(line[0].x.toFloat(), line[0].y.toFloat())
            for (i in 1 until line.size) path.lineTo(line[i].x.toFloat(), line[i].y.toFloat())
        }
        canvas.drawPath(path, paint)
        probe?.let {
            paint.color = ui.danger
            paint.strokeWidth = dp / k.toFloat()
            val x = it.x.toFloat()
            val y = it.y.toFloat()
            canvas.drawLine(0f, y, 640f, y, paint)
            canvas.drawLine(x, 0f, x, 480f, paint)
            canvas.drawCircle(x, y, paint.strokeWidth * 5, paint)
        }
        canvas.restore()
    }

    private fun drawConstruction(canvas: Canvas) {
        grid(canvas, RectF(0f, 0f, width.toFloat(), height.toFloat()), screen(Point.ZERO), scale, scale, showAxes)
        val model = editor.model
        val scene = model.scene
        val selected = editor.selected
        val inputs = model.names[selected]?.inputs.orEmpty()
        paint.style = Paint.Style.STROKE
        for ((name, shape) in scene.paths) {
            if (model.names[name]?.visible != true) continue
            val active = name == selected || name in editor.picked
            paint.color = when {
                active -> ui.danger
                name in inputs -> ui.accent
                else -> ui.text
            }
            paint.strokeWidth = (if (active) 2.5f else 1.7f) * dp
            val contours = if (shape.kind == "ray" || shape.kind == "line") {
                shape.paths(center.distance(shape.start) + (width + height) / scale)
            } else scene.contours.getValue(name)
            path.rewind()
            for (line in contours) {
                val start = screen(line[0])
                path.moveTo(start.x.toFloat(), start.y.toFloat())
                for (i in 1 until line.size) {
                    val p = screen(line[i])
                    path.lineTo(p.x.toFloat(), p.y.toFloat())
                }
            }
            if (shape.kind == "polygon") {
                paint.style = Paint.Style.FILL
                val color = paint.color
                paint.color = ui.highlight
                canvas.drawPath(path, paint)
                paint.color = color
                paint.style = Paint.Style.STROKE
            }
            canvas.drawPath(path, paint)
        }
        paint.textSize = dp * 13
        paint.strokeWidth = dp * 2
        for ((name, point) in scene.points) {
            val item = model.names.getValue(name)
            if (!item.visible) continue
            val p = screen(point)
            val x = p.x.toFloat()
            val y = p.y.toFloat()
            if (x < -20 * dp || x > width + 20 * dp || y < -20 * dp || y > height + 20 * dp) continue
            val active = name == selected || name in editor.picked
            val color = if (active) ui.danger else ui.accent
            paint.style = Paint.Style.FILL
            if (active || name in inputs) {
                paint.color = ui.highlight
                canvas.drawCircle(x, y, dp * 13, paint)
            }
            val r = (if (item.free) 5f else 4f) * dp
            paint.color = if (item.free) color else ui.surface
            canvas.drawCircle(x, y, r, paint)
            paint.color = color
            paint.style = Paint.Style.STROKE
            canvas.drawCircle(x, y, r, paint)
            paint.style = Paint.Style.FILL
            if (showLabel || active) canvas.drawText(name.take(18), x + 8 * dp, y - 7 * dp, paint)
        }
    }

    private fun find(p: Point): String? {
        val model = editor.model
        val scene = model.scene
        val tolerance = 18 * dp / scale
        var best = tolerance
        var name: String? = null
        if (editor.acceptsPoint()) {
            for ((key, q) in scene.points) {
                if (model.names[key]?.visible != true) continue
                val d = p.distance(q)
                if (d < best) { name = key; best = d }
            }
            if (name != null) return name
        }
        for ((key, shape) in scene.paths) {
            if (model.names[key]?.visible != true || !editor.acceptsPath(shape)) continue
            val distance = when {
                shape.linear -> shape.closest(p)?.distance(p) ?: continue
                shape.kind == "circle" -> abs(shape.start.distance(p) - shape.radius)
                else -> scene.contours.getValue(key).first().zipWithNext().minOf { (a, b) ->
                    val delta = b - a
                    val length = delta.dot(delta)
                    if (length <= 0) p.distance(a)
                    else p.distance(a.near(b, (delta.dot(p - a) / length).coerceIn(0.0, 1.0)))
                }
            }
            if (distance < best) { name = key; best = distance }
        }
        return name
    }

    private fun pan(to: Point, zoom: Double) {
        moving = true
        factor = zoom.coerceIn(.03, 32.0)
        last = to
        if (plot == null) {
            userView = true
            val old = down - middle
            val next = last - middle
            scale = (downScale * factor).coerceIn(1e-7, 1e7)
            val offset = old * (1 / downScale) - next * (1 / scale)
            center = downCenter + Point(offset.x, -offset.y)
        }
        invalidate()
    }

    internal fun end(commit: Boolean) {
        if (ended) return
        ended = true
        val wasMoving = moving
        moving = false
        val zoom = factor
        factor = 1.0
        pinching = false
        val def = plot
        if (!commit) {
            if (wasMoving && def == null) { center = downCenter; scale = downScale }
            if (editor.tool == GeoTool.MOVE) editor.releaseDrag(false)
        } else if (def != null) {
            if (wasMoving) {
                viewport(def.viewport(chart(down), chart(last), zoom))
            } else {
                val point = chart(down)
                if (point.x in 0.0..640.0 && point.y in 0.0..480.0) {
                    probe = point
                    inspect(def.unproject(point))
                }
            }
        } else if (wasMoving) {
            if (editor.tool == GeoTool.MOVE && editor.releaseDrag(true)) changed(PickResult.SELECTED)
        } else {
            val item = hit?.let { editor.model.names[it] }
            if (editor.tool == GeoTool.MOVE && item != null && editor.selected == hit) edit(item)
            else changed(editor.pick(hit, world(down).rounded()))
        }
        parent?.requestDisallowInterceptTouchEvent(false)
        invalidate()
    }

    private fun MotionEvent.at(index: Int) = Point(getX(index).toDouble(), getY(index).toDouble())

    override fun onTouchEvent(event: MotionEvent): Boolean {
        val p = event.at(0)
        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN -> {
                end(false)
                parent?.requestDisallowInterceptTouchEvent(true)
                ended = false
                down = p
                last = p
                downCenter = center
                downScale = scale
                hit = if (plot == null) find(world(down)) else null
            }
            MotionEvent.ACTION_POINTER_DOWN -> {
                if (ended || event.pointerCount != 2) { end(false); return true }
                if (editor.tool == GeoTool.MOVE) editor.releaseDrag(false)
                hit = null
                downCenter = center
                downScale = scale
                val other = event.at(1)
                val focus = p.near(other, .5)
                // Preserve one-finger translation if a second pointer joins a plot gesture.
                down = if (plot != null && moving) focus - (last - down) else focus
                last = focus
                pinching = true
                moving = true
                distance = max(1.0, p.distance(other))
            }
            MotionEvent.ACTION_MOVE -> if (!ended) {
                if (pinching && event.pointerCount == 2) {
                    val other = event.at(1)
                    pan(p.near(other, .5), p.distance(other) / distance)
                } else if (moving || p.distance(down) > slop) {
                    val name = hit
                    if (plot == null && editor.tool == GeoTool.MOVE && name != null && editor.model.names[name]?.free == true) {
                        val start = editor.history.value.names.getValue(name).pos
                        val next = (start + (world(p) - world(down))).rounded()
                        if (next.valid()) editor.drag(name, next)
                        moving = true
                        invalidate()
                    } else pan(p, 1.0)
                }
            }
            MotionEvent.ACTION_POINTER_UP -> end(true)
            MotionEvent.ACTION_UP -> {
                if (!ended && !moving) performClick()
                end(true)
            }
            MotionEvent.ACTION_CANCEL -> end(false)
        }
        return true
    }

    override fun performClick(): Boolean {
        super.performClick()
        return true
    }
}
