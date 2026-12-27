package hehs.inkcanvas.qiqi

import android.content.Context
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.RectF
import android.view.GestureDetector
import android.view.InputDevice
import android.view.KeyEvent
import android.view.MotionEvent
import android.view.ScaleGestureDetector
import android.view.View
import android.widget.OverScroller
import hehs.inkcanvas.qiqi.board.Box
import hehs.inkcanvas.qiqi.board.Vec
import hehs.inkcanvas.qiqi.board.pen
import kotlin.math.abs

/** Continuous reading reuses the book's serial worker, editable ink journal and native rendering. */
internal class PdfContinuousView(context: Context) : View(context) {
    class Binding(
        val ui: InkUi, val ink: PageInkSession, val onPage: (Int) -> Unit,
        val render: (Int, Int, (Bitmap?) -> Unit) -> Unit
    )

    private lateinit var binding: Binding
    private val ink get() = binding.ink
    private data class Frame(val bitmap: Bitmap, val requested: Int)
    private val budget = PdfReadingBudget(Runtime.getRuntime().maxMemory())
    private val frames = mutableMapOf<Int, Frame>()
    private val failed = mutableSetOf<Int>()
    private var targets: Map<Int, Int> = emptyMap()
    private var loading = false
    private var viewport: PdfReadingViewport? = null
    private var match: PdfMatch? = null
    private var pendingJump = false
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG or Paint.FILTER_BITMAP_FLAG)
    private val highlight = Paint().apply { color = 0x80ffc62e.toInt() }
    private val border = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        strokeWidth = context.dp(1).coerceAtLeast(1).toFloat()
    }
    private val rect = RectF()
    private val scroller = OverScroller(context)
    private var previousX = 0
    private var previousY = 0
    private var twoFingers = false
    private var drawing = false
    private var pair: Vec? = null
    private val pinch = ScaleGestureDetector(context, object : ScaleGestureDetector.SimpleOnScaleGestureListener() {
        override fun onScale(detector: ScaleGestureDetector): Boolean {
            viewport?.zoomAt(detector.scaleFactor, detector.focusX, detector.focusY)
            refresh()
            return true
        }
    }).apply { isQuickScaleEnabled = false }

    private var gestures: GestureDetector? = null
    private var tapTime = -1L
    private fun gestureDetector(click: () -> Boolean) = GestureDetector(context, object : GestureDetector.SimpleOnGestureListener() {
        override fun onDown(e: MotionEvent) = true

        override fun onSingleTapConfirmed(e: MotionEvent): Boolean {
            if (!isEnabled || drawing || e.downTime != tapTime) return false
            val camera = viewport ?: return false
            camera.hit(e.x, e.y)?.let { camera.select(it); refresh() }
            return click()
        }

        override fun onDoubleTap(e: MotionEvent): Boolean {
            val camera = viewport ?: return false
            if (camera.widthFitted) camera.zoomAt(2.25f, e.x, e.y) else camera.fitWidth()
            refresh()
            return true
        }

        override fun onScroll(e1: MotionEvent?, e2: MotionEvent, distanceX: Float, distanceY: Float): Boolean {
            if (!twoFingers && !pinch.isInProgress) scroll(distanceX, distanceY)
            return true
        }

        override fun onFling(e1: MotionEvent?, e2: MotionEvent, velocityX: Float, velocityY: Float): Boolean {
            if (twoFingers || drawing) return false
            previousX = 0
            previousY = 0
            scroller.fling(0, 0, -velocityX.toInt(), -velocityY.toInt(), -width * 6, width * 6, -height * 9, height * 9)
            postInvalidateOnAnimation()
            return true
        }
    })

    init {
        visibility = GONE
        isFocusable = true
        isClickable = true
    }

    fun bind(binding: Binding, layout: PdfReadingLayout, index: Int, focus: PdfMatch?) {
        val camera = PdfReadingViewport(layout, index)
        this.binding = binding
        viewport = camera
        ink.useSurface(this, layout)
        visibility = VISIBLE
        camera.resize(width, height)
        jump(index, focus)
    }

    fun jump(index: Int, focus: PdfMatch? = null) {
        val camera = viewport ?: return
        stop()
        failed.clear()
        if (match != null && focus == null) camera.fitWidth()
        match = focus
        pendingJump = width <= 0 || height <= 0
        val bounds = RectF()
        focus?.regions?.forEach { bounds.union(it) }
        if (!bounds.isEmpty) camera.focus(index, Box(bounds.left, bounds.top, bounds.right, bounds.bottom))
        else camera.jump(index)
        refresh()
    }

    fun stop() {
        tapTime = -1L
        scroller.forceFinished(true)
        if (viewport != null) ink.cancel()
        drawing = false
        twoFingers = false
        pair = null
    }

    fun release() {
        stop()
        gestures = null
        viewport = null
        targets = emptyMap()
        match = null
        failed.clear()
        for (frame in frames.values) frame.bitmap.recycle()
        frames.clear()
        visibility = GONE
    }

    fun fitWidth() { stop(); viewport?.fitWidth(); refresh() }
    fun fitPage() { stop(); viewport?.fitPage(); refresh() }
    fun zoomBy(factor: Float) { stop(); viewport?.zoomAt(factor, width / 2f, height / 2f); refresh() }

    fun scroll(dx: Float, dy: Float) {
        if (!isEnabled || drawing) return
        viewport?.move(dx, dy)
        refresh()
    }

    override fun computeScroll() {
        if (!isEnabled || viewport == null || !scroller.computeScrollOffset()) return
        val x = scroller.currX
        val y = scroller.currY
        scroll((x - previousX).toFloat(), (y - previousY).toFloat())
        previousX = x
        previousY = y
        postInvalidateOnAnimation()
    }

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) {
        val camera = viewport ?: return
        stop()
        camera.resize(w, h)
        if (pendingJump) jump(camera.selected, match) else refresh()
    }

    internal fun rendered(index: Int) = index in frames

    private fun refresh() {
        val camera = viewport ?: return
        binding.onPage(camera.selected)
        val pages = camera.visible().sortedBy { abs(it - camera.selected) }
        targets = pages.associateWith { budget.edge(pages.size, camera.layout.pages[it].height, camera.scale) }
        val slot = budget.bytes / (pages.size + 1)
        val iterator = frames.iterator()
        while (iterator.hasNext()) {
            val (index, frame) = iterator.next()
            if (index !in targets || frame.bitmap.allocationByteCount > slot) {
                frame.bitmap.recycle()
                iterator.remove()
            }
        }
        failed.retainAll(targets.keys)
        loadNext()
        invalidate()
    }

    /** At most one request is queued. A fast fling drops superseded results before the next request. */
    private fun loadNext() {
        val camera = viewport ?: return
        if (loading) return
        val (index, edge) = targets.entries.firstOrNull {
            it.key !in failed && (frames[it.key]?.requested ?: 0) < it.value
        } ?: return
        loading = true
        binding.render(index, edge) { bitmap ->
            loading = false
            when {
                viewport !== camera || index !in targets -> bitmap?.recycle()
                bitmap == null -> failed += index
                bitmap.allocationByteCount > budget.bytes / (targets.size + 1) -> {
                    bitmap.recycle()
                    if (edge <= targets.getValue(index)) failed += index
                }
                else -> frames.put(index, Frame(bitmap, edge))?.bitmap?.recycle()
            }
            invalidate()
            loadNext()
        }
    }

    override fun onDraw(canvas: Canvas) {
        val camera = viewport ?: return
        for (index in targets.keys) {
            val page = camera.layout.pages[index]
            val corner = camera.origin(index)
            val state = canvas.save()
            canvas.translate(corner.x, corner.y)
            canvas.scale(camera.scale, camera.scale)
            canvas.clipRect(0f, 0f, INK_PAGE_WIDTH, page.height)
            canvas.drawColor(Color.WHITE)
            val bitmap = frames[index]?.bitmap
            if (bitmap == null) {
                paint.color = 0xff526279.toInt()
                paint.textAlign = Paint.Align.CENTER
                paint.textSize = (context.dp(14) / camera.scale).coerceAtMost(46f)
                val label = if (index in failed) binding.ui.tr("app.pdf.renderPageFailed") else "…"
                val center = (height / 2f - corner.y) / camera.scale
                canvas.drawText(label, INK_PAGE_WIDTH / 2f, center.coerceIn(0f, page.height), paint)
            } else {
                rect.set(0f, 0f, INK_PAGE_WIDTH, page.height)
                canvas.drawBitmap(bitmap, null, rect, paint)
                val focus = match
                if (focus != null && focus.page == index) {
                    for (area in focus.regions) {
                        canvas.drawRect(area.left * INK_PAGE_WIDTH, area.top * page.height,
                            area.right * INK_PAGE_WIDTH, area.bottom * page.height, highlight)
                    }
                }
            }
            ink.drawPage(canvas, index)
            canvas.restoreToCount(state)
            if (targets.size > 1) {
                border.color = if (index == camera.selected) binding.ui.accent else binding.ui.border
                val half = border.strokeWidth / 2
                canvas.drawRect(corner.x - half, corner.y - half, corner.x + INK_PAGE_WIDTH * camera.scale + half,
                    corner.y + page.height * camera.scale + half, border)
            }
        }
    }

    override fun onGenericMotionEvent(event: MotionEvent): Boolean {
        if (event.actionMasked != MotionEvent.ACTION_SCROLL || !event.isFromSource(InputDevice.SOURCE_CLASS_POINTER) ||
            viewport == null || !isEnabled) return super.onGenericMotionEvent(event)
        if (drawing) return true
        val wheel = event.getAxisValue(MotionEvent.AXIS_VSCROLL)
        if (event.metaState and KeyEvent.META_CTRL_ON != 0 && wheel != 0f) {
            viewport?.zoomAt(if (wheel > 0) 1.15f else 1f / 1.15f, event.x, event.y)
            refresh()
        } else {
            val step = context.dp(54)
            scroll(-event.getAxisValue(MotionEvent.AXIS_HSCROLL) * step, -wheel * step)
        }
        return true
    }

    override fun onTouchEvent(event: MotionEvent): Boolean {
        val camera = viewport ?: return false
        if (!isEnabled) return false
        val action = event.actionMasked
        if (action == MotionEvent.ACTION_DOWN) {
            stop()
            tapTime = event.downTime
        }
        val penTakeover = ink.active && action == MotionEvent.ACTION_POINTER_DOWN && event.pen() && !ink.stylusActive
        if (ink.active && (action == MotionEvent.ACTION_DOWN || penTakeover)) {
            val pointer = event.actionIndex
            val hit = camera.hit(event.getX(pointer), event.getY(pointer))
            if (hit != null && rendered(hit)) {
                camera.select(hit)
                binding.onPage(hit)
            }
        }
        if (ink.active && rendered(camera.selected)) {
            val page = camera.layout.pages[camera.selected]
            val start = camera.origin(camera.selected)
            val accepted = ink.touch(event, start.x, start.y, INK_PAGE_WIDTH * camera.scale, page.height * camera.scale)
            if (accepted) {
                drawing = true
                if (penTakeover) {
                    event.cancelReadingGesture(gestures, pinch)
                    tapTime = -1L
                    gestures = null
                    pair = null
                    twoFingers = false
                }
                if (action == MotionEvent.ACTION_DOWN || action == MotionEvent.ACTION_UP ||
                    action == MotionEvent.ACTION_CANCEL) pinch.onTouchEvent(event)
                if (action == MotionEvent.ACTION_UP || action == MotionEvent.ACTION_CANCEL) drawing = false
                return true
            }
        }
        if (event.pointerCount > 1) {
            twoFingers = true
            drawing = false
        }
        pinch.onTouchEvent(event)
        if (twoFingers) {
            if (event.pointerCount == 2 && action != MotionEvent.ACTION_POINTER_UP) {
                val center = Vec((event.getX(0) + event.getX(1)) * .5f, (event.getY(0) + event.getY(1)) * .5f)
                if (action == MotionEvent.ACTION_MOVE) pair?.let { scroll(it.x - center.x, it.y - center.y) }
                pair = center
            } else pair = null
        } else {
            val detector = gestures ?: gestureDetector { performClick() }.also { gestures = it }
            detector.onTouchEvent(event)
        }
        return true
    }

    override fun performClick(): Boolean {
        if (!isEnabled || viewport == null) return false
        super.performClick()
        return true
    }
}
