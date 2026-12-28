package hehs.inkcanvas.qiqi.features

import android.content.Context
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.RectF
import android.view.GestureDetector
import android.view.MotionEvent
import android.view.ScaleGestureDetector
import android.view.View
import android.widget.FrameLayout
import hehs.inkcanvas.qiqi.PageInkSession
import hehs.inkcanvas.qiqi.board.pen
import hehs.inkcanvas.qiqi.cancelReadingGesture
import hehs.inkcanvas.qiqi.dp
import kotlin.math.abs
import kotlin.math.min

/** Page-sized reading surface. At fit scale horizontal swipes navigate, pinching or double tapping enters pan mode. */
internal class PagePreview @JvmOverloads constructor(context: Context, private val navigate: (Int) -> Unit = {}) : View(context) {
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG or Paint.FILTER_BITMAP_FLAG)
    private val edge = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        color = 0x26000000
    }
    private var paperInset = 0

    /** Inset the view itself so rendering, pen input, hit testing and zoom share one coordinate system. */
    fun setPaperInset(dp: Int) {
        val pixels = context.dp(dp)
        val params = layoutParams as? FrameLayout.LayoutParams ?: return
        if (paperInset == pixels && params.leftMargin == pixels) return
        paperInset = pixels
        params.setMargins(pixels, pixels, pixels, pixels)
        layoutParams = params
    }
    private var bitmap: Bitmap? = null
    internal var ink: PageInkSession? = null
    private var zoom = 1f
    private var widthFitted = false
    private var offsetX = 0f
    private var offsetY = 0f
    private var multiTouch = false
    private var inkStream = false
    private var pairX = Float.NaN
    private var pairY = Float.NaN
    private val pinch = ScaleGestureDetector(context, object : ScaleGestureDetector.SimpleOnScaleGestureListener() {
        override fun onScale(detector: ScaleGestureDetector): Boolean {
            scaleAt(zoom * detector.scaleFactor, detector.focusX, detector.focusY)
            return true
        }
    })
    private var gestures: GestureDetector? = null
    private fun gestureDetector(click: () -> Boolean) = GestureDetector(context, object : GestureDetector.SimpleOnGestureListener() {
        override fun onDown(e: MotionEvent) = true
        override fun onSingleTapConfirmed(e: MotionEvent): Boolean = click()
        override fun onDoubleTap(e: MotionEvent): Boolean {
            scaleAt(if (zoom > 1.05f) 1f else 2.5f, e.x, e.y)
            return true
        }

        override fun onScroll(e1: MotionEvent?, e2: MotionEvent, distanceX: Float, distanceY: Float): Boolean {
            if (!pinch.isInProgress && zoom > 1f) {
                offsetX -= distanceX
                offsetY -= distanceY
                constrain()
                invalidate()
            }
            return true
        }

        override fun onFling(e1: MotionEvent?, e2: MotionEvent, velocityX: Float, velocityY: Float): Boolean {
            if (e1 == null || multiTouch || (zoom > 1.01f && !widthFitted) || abs(velocityX) < abs(velocityY) ||
                abs(e2.x - e1.x) < 48f * resources.displayMetrics.density) return false
            val step = if (velocityX < 0) 1 else -1
            navigate(if (layoutDirection == LAYOUT_DIRECTION_RTL) -step else step)
            return true
        }
    })

    init {
        isFocusable = true
        isClickable = true
    }

    fun setPage(value: Bitmap?) {
        ink?.cancel()
        inkStream = false
        val prior = bitmap
        // A deferred tap on the previous page must never zoom the next page.
        gestures = null
        bitmap = value
        if (value == null) widthFitted = false
        zoom = 1f
        offsetX = 0f
        offsetY = 0f
        if (widthFitted) fitWidth() else invalidate()
        if (prior !== value) prior?.recycle()
    }

    fun zoomBy(factor: Float) {
        if (bitmap != null && factor.isFinite() && factor > 0) scaleAt(zoom * factor, width / 2f, height / 2f)
    }

    fun resetZoom() = scaleAt(1f, width / 2f, height / 2f)

    /** Maintain a readable line width across page turns and window resizes, starting at the top. */
    fun fitWidth() {
        val page = bitmap ?: return
        widthFitted = true
        if (width <= 0 || height <= 0) return
        val horizontal = width.toFloat() / page.width
        val base = min(horizontal, height.toFloat() / page.height)
        zoom = (horizontal / base).coerceIn(1f, 8f)
        offsetX = 0f
        offsetY = (page.height * fit(page) - height) * .5f
        invalidate()
    }

    /** The search result is in original image pixels, independent of the current zoom and viewport. */
    fun focusRegion(rect: RectF) {
        val page = bitmap ?: return
        if (rect.isEmpty || !rect.width().isFinite() || !rect.height().isFinite()) return
        val target = RectF(rect)
        if (!target.intersect(0f, 0f, page.width.toFloat(), page.height.toFloat())) return
        if (width <= 0 || height <= 0) {
            post { if (page === bitmap && width > 0 && height > 0) focusRegion(target) }
            return
        }
        val base = min(width.toFloat() / page.width, height.toFloat() / page.height)
        widthFitted = false
        val desired = min(width * .75f / target.width(), height * .50f / target.height())
        zoom = (desired / base).coerceIn(1f, 4f)
        offsetX = (page.width * .5f - target.centerX()) * base * zoom
        offsetY = (page.height * .5f - target.centerY()) * base * zoom
        constrain()
        invalidate()
    }

    private fun scaleAt(target: Float, x: Float, y: Float) {
        if (!target.isFinite()) return
        widthFitted = false
        val ratio = target.coerceIn(1f, 8f) / zoom
        offsetX = (offsetX + width / 2f - x) * ratio + x - width / 2f
        offsetY = (offsetY + height / 2f - y) * ratio + y - height / 2f
        zoom *= ratio
        constrain()
        invalidate()
    }

    private fun fit(image: Bitmap) = min(width.toFloat() / image.width, height.toFloat() / image.height) * zoom

    private fun constrain() {
        val image = bitmap ?: return
        val scale = fit(image)
        val x = ((image.width * scale - width) / 2f).coerceAtLeast(0f)
        val y = ((image.height * scale - height) / 2f).coerceAtLeast(0f)
        offsetX = offsetX.coerceIn(-x, x)
        offsetY = if (widthFitted && y == 0f) (image.height * scale - height) * .5f else offsetY.coerceIn(-y, y)
    }

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) {
        ink?.cancel()
        val page = bitmap
        if (!widthFitted || page == null || oldw <= 0 || oldh <= 0) {
            if (widthFitted) fitWidth() else constrain()
            return
        }
        // Keep the same passage at the top after opening the pen bar or rotating a document.
        val oldHeight = page.height * min(oldw.toFloat() / page.width, oldh.toFloat() / page.height) * zoom
        val fraction = ((oldHeight * .5f - oldh * .5f - offsetY) / oldHeight).coerceIn(0f, 1f)
        fitWidth()
        offsetY -= fraction * page.height * fit(page)
        constrain()
    }

    override fun onDraw(canvas: Canvas) {
        val image = bitmap ?: return
        val factor = fit(image)
        canvas.save()
        canvas.translate(width / 2f + offsetX, height / 2f + offsetY)
        canvas.scale(factor, factor)
        canvas.translate(-image.width / 2f, -image.height / 2f)
        if (paperInset > 0) {
            edge.strokeWidth = 2f / factor
            canvas.drawRect(0f, 0f, image.width.toFloat(), image.height.toFloat(), edge)
        }
        canvas.drawBitmap(image, 0f, 0f, paint)
        if (ink != null) {
            canvas.clipRect(0, 0, image.width, image.height)
            ink?.draw(canvas, image.width)
        }
        canvas.restore()
    }

    /** When finger drawing is active a two-finger drag still pans, even with no change in span. */
    private fun panInkPage(event: MotionEvent) {
        val moving = event.actionMasked == MotionEvent.ACTION_MOVE
        if (event.pointerCount != 2 || (!moving && event.actionMasked != MotionEvent.ACTION_POINTER_DOWN)) {
            pairX = Float.NaN
            pairY = Float.NaN
            return
        }
        val x = (event.getX(0) + event.getX(1)) * .5f
        val y = (event.getY(0) + event.getY(1)) * .5f
        if (moving && zoom > 1f && pairX.isFinite() && pairY.isFinite()) {
            offsetX += x - pairX
            offsetY += y - pairY
            constrain()
            invalidate()
        }
        pairX = x
        pairY = y
    }

    override fun onTouchEvent(event: MotionEvent): Boolean {
        if (!isEnabled) return false
        val image = bitmap
        if (event.actionMasked == MotionEvent.ACTION_DOWN) inkStream = false
        if (image != null && ink?.active == true) {
            val scale = fit(image)
            val left = width / 2f + offsetX - image.width * scale / 2f
            val top = height / 2f + offsetY - image.height * scale / 2f
            val drawing = ink?.touch(event, left, top, image.width * scale, image.height * scale) == true
            if (drawing && event.actionMasked == MotionEvent.ACTION_DOWN) {
                inkStream = true
                pinch.onTouchEvent(event)
            }
            if (drawing && event.actionMasked == MotionEvent.ACTION_POINTER_DOWN && event.pen()) {
                inkStream = true
                event.cancelReadingGesture(gestures, pinch)
            }
            if (drawing || inkStream) {
                // The second finger cancels a draft stroke. The scale detector already saw the
                // original down event, while the reading gesture detector never saw this stroke.
                if (!drawing && inkStream) panInkPage(event)
                if (!drawing || event.actionMasked == MotionEvent.ACTION_UP ||
                    event.actionMasked == MotionEvent.ACTION_CANCEL) pinch.onTouchEvent(event)
                gestures = null
                return true
            }
        }
        if (event.actionMasked == MotionEvent.ACTION_DOWN) multiTouch = false
        if (event.pointerCount > 1) multiTouch = true
        pinch.onTouchEvent(event)
        val detector = gestures ?: gestureDetector {
            if (image != null && image === bitmap && isEnabled) performClick() else false
        }.also { gestures = it }
        detector.onTouchEvent(event)
        return true
    }

    override fun performClick(): Boolean {
        if (!isEnabled || bitmap == null) return false
        super.performClick()
        scaleAt(if (zoom > 1.05f) 1f else 2.5f, width * .5f, height * .5f)
        return true
    }
}
