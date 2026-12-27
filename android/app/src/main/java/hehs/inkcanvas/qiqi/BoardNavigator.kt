package hehs.inkcanvas.qiqi

import android.content.Context
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.Rect
import android.graphics.RectF
import android.view.Gravity
import android.view.MotionEvent
import android.view.View
import android.widget.FrameLayout
import hehs.inkcanvas.qiqi.board.Affine
import hehs.inkcanvas.qiqi.board.BoardPage
import hehs.inkcanvas.qiqi.board.BoardRenderer
import hehs.inkcanvas.qiqi.board.Box
import hehs.inkcanvas.qiqi.board.Vec
import java.util.concurrent.Executors
import java.util.concurrent.Future
import kotlin.math.min

/** A small, independently rendered overview of ink and native board objects, including off-screen content. */
internal class BoardNavigator(context: Context) : View(context), AutoCloseable {
    private val host = context as MainActivity
    private val board get() = host.board
    private val worker = Executors.newSingleThreadExecutor()
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG or Paint.FILTER_BITMAP_FLAG)
    private val rasterRect = Rect()
    private val viewportRect = RectF()
    private var generation = 0
    private var job: Future<*>? = null
    private var rendered: BoardPage? = null
    private var image: Bitmap? = null
    internal val ready get() = image != null
    private var extent: Box? = null
    private var worldToMap = Affine.IDENTITY
    private var dragStart: Affine? = null
    private var closed = false
    var shown = host.preferences.getBoolean("navigator", false)
        private set

    init {
        visibility = GONE
        isClickable = true
        isFocusable = true
        clipToOutline = true
        elevation = context.dp(4).toFloat()
    }

    fun toggle() {
        shown = !shown
        host.preferences.edit().putBoolean("navigator", shown).apply()
        arrange()
    }

    fun arrange() {
        val layout = host.layout
        if (!shown || host.chrome.collapsed || layout.height < 214 || layout.width < 258) {
            visibility = GONE
            cancelPreview()
            return
        }
        visibility = VISIBLE
        contentDescription = host.str("controls.minimap.name")
        layoutDirection = host.ui.strings.direction
        val w = if (layout.tablet) 182 else min(130, layout.width / 3)
        val params = FrameLayout.LayoutParams(context.dp(w), context.dp(w * 2 / 3), Gravity.BOTTOM or Gravity.END)
        params.bottomMargin = context.dp(layout.margin + when {
            layout.side -> 4
            layout.tablet -> 76
            else -> 68
        })
        params.marginEnd = context.dp(layout.margin + if (layout.side) 70 else 0)
        layoutParams = params
        background = host.ui.round(host.ui.surface, 13, host.ui.border)
        refresh(true)
    }

    private fun viewport(): Box = Box(0f, 0f, board.width.toFloat(), board.height.toFloat())
        .transformed(board.worldToScreen.inverse())

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) = refresh(true)

    fun refresh(force: Boolean = false) {
        if (closed || visibility != VISIBLE || width <= 0 || height <= 0 || board.width == 0) return
        postInvalidateOnAnimation()
        if (dragStart != null) return
        val page = board.editor.page
        val old = rendered
        val bounds = extent
        if (!force && old != null && old.elements === page.elements && old.viewport == page.viewport &&
            old.paper == page.paper && old.spacing == page.spacing && bounds != null &&
            viewport().corners().all { it in bounds }) return
        removeCallbacks(render)
        postDelayed(render, if (force) 0 else 125)
    }

    private val render = Runnable {
        if (closed || visibility != VISIBLE || width == 0 || height == 0) return@Runnable
        val page = board.editor.page
        val current = viewport()
        val size = Vec(board.width / board.density, board.height / board.density)
        val w = width
        val h = height
        val ticket = ++generation
        job?.cancel(true)
        job = worker.submit {
            val result = runCatching {
                val paper = page.frame(size)
                var bounds = current.union(paper)
                for (element in page.elements) bounds = bounds.union(element.bounds)
                val matrix = Affine.fit(bounds, Box(0f, 0f, w.toFloat(), h.toFloat()), .87f)
                val picture = Bitmap.createBitmap(w, h, Bitmap.Config.ARGB_8888)
                val renderer = BoardRenderer()
                try {
                    renderer.draw(Canvas(picture), page, matrix)
                    picture to matrix
                } catch (error: Throwable) {
                    picture.recycle()
                    throw error
                } finally { renderer.clear() }
            }.getOrNull() ?: return@submit
            host.runOnUiThread {
                if (closed || generation != ticket || dragStart != null) result.first.recycle()
                else {
                    rendered = page
                    image = result.first
                    worldToMap = result.second
                    extent = Box(0f, 0f, w.toFloat(), h.toFloat()).transformed(worldToMap.inverse())
                    invalidate()
                }
            }
        }
    }

    override fun onDraw(canvas: Canvas) {
        val bitmap = image ?: return
        paint.style = Paint.Style.FILL
        paint.alpha = 255
        val inset = context.dp(1)
        rasterRect.set(inset, inset, width - inset, height - inset)
        canvas.drawBitmap(bitmap, null, rasterRect, paint)
        val visible = viewport().transformed(worldToMap)
        val rect = viewportRect
        rect.set(visible.left, visible.top, visible.right, visible.bottom)
        paint.color = host.ui.highlight
        canvas.drawRect(rect, paint)
        paint.color = host.ui.accent
        paint.style = Paint.Style.STROKE
        paint.strokeWidth = context.dp(2).toFloat()
        canvas.drawRect(rect, paint)
    }

    private fun centerOn(x: Float, y: Float) {
        val target = worldToMap.inverse()(Vec(x, y))
        val view = board.editor.page.view
        val anchor = board.fit.inverse()(Vec(board.width / 2f, board.height / 2f))
        board.editor.setView(view.then(Affine.translate(anchor - view(target))))
    }

    override fun onTouchEvent(event: MotionEvent): Boolean {
        if (!isEnabled || image == null) return false
        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN -> {
                dragStart = board.editor.page.view
                parent?.requestDisallowInterceptTouchEvent(true)
                centerOn(event.x, event.y)
            }
            MotionEvent.ACTION_MOVE -> centerOn(event.x, event.y)
            MotionEvent.ACTION_CANCEL, MotionEvent.ACTION_UP -> {
                if (event.actionMasked == MotionEvent.ACTION_CANCEL) dragStart?.let { board.editor.setView(it) }
                else { centerOn(event.x, event.y); performClick() }
                dragStart = null
                parent?.requestDisallowInterceptTouchEvent(false)
                refresh()
            }
        }
        return true
    }

    override fun performClick(): Boolean {
        super.performClick()
        if (dragStart == null) board.fitAll()
        return true
    }

    private fun cancelPreview() {
        generation++
        job?.cancel(true)
        removeCallbacks(render)
        dragStart = null
        image = null
        rendered = null
        extent = null
    }

    override fun close() {
        closed = true
        cancelPreview()
        worker.shutdownNow()
    }
}
