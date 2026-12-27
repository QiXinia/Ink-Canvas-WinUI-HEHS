package hehs.inkcanvas.qiqi.features

import android.content.Context
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Path
import android.graphics.RectF
import android.view.KeyEvent
import android.view.MotionEvent
import android.view.View
import hehs.inkcanvas.qiqi.FeatureHost
import hehs.inkcanvas.qiqi.InkUi
import hehs.inkcanvas.qiqi.dp
import kotlin.math.abs
import kotlin.math.hypot
import kotlin.math.min

/** Crop handles use image coordinates, so rotation and split-screen changes do not move a correction. */
internal class ScanSurface @JvmOverloads constructor(
    context: Context, private val ui: InkUi = (context as FeatureHost).ui
) : View(context) {
    constructor(ui: InkUi) : this(ui.context, ui)
    private val image = RectF()
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG or Paint.FILTER_BITMAP_FLAG)
    private val mask = Path()
    private var bitmap: Bitmap? = null
    private var dragging = -1
    private var focus = 0
    private var initial = fullSheet
    private val margin = context.dp(17)
    private val touchRadius = context.dp(32)
    var corners = fullSheet
        private set
    var onCorner: ((Int) -> Unit)? = null

    init {
        isFocusable = true
        isClickable = true
        contentDescription = ui.tr("modules.other.visualizer.export.cornerHint")
    }

    fun show(source: Bitmap?, points: List<Double>) {
        require(validSheet(points))
        val old = bitmap
        bitmap = source
        if (old !== source) old?.recycle()
        corners = points
        dragging = -1
        focus = 0
        fit()
        invalidate()
    }

    fun reset(points: List<Double>) {
        require(validSheet(points))
        corners = points
        dragging = -1
        invalidate()
    }

    private fun fit() {
        val source = bitmap ?: return
        val scale = min((width - 2f * margin) / source.width, (height - 2f * margin) / source.height).coerceAtLeast(0f)
        val x = source.width * scale / 2f
        val y = source.height * scale / 2f
        image.set(width / 2f - x, height / 2f - y, width / 2f + x, height / 2f + y)
    }

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) = fit()
    private fun x(i: Int) = image.left + image.width() * corners[i * 2].toFloat()
    private fun y(i: Int) = image.top + image.height() * corners[i * 2 + 1].toFloat()

    override fun onDraw(canvas: Canvas) {
        val photo = bitmap ?: return
        if (image.isEmpty) return
        paint.color = Color.WHITE
        canvas.drawBitmap(photo, null, image, paint)
        mask.rewind()
        mask.fillType = Path.FillType.EVEN_ODD
        mask.moveTo(x(0), y(0))
        for (i in 1..3) mask.lineTo(x(i), y(i))
        mask.close()
        paint.color = ui.accent
        paint.style = Paint.Style.STROKE
        paint.strokeWidth = context.dp(2).toFloat()
        canvas.drawPath(mask, paint)
        mask.addRect(image, Path.Direction.CW)
        paint.style = Paint.Style.FILL
        paint.color = 0x7A000000
        canvas.drawPath(mask, paint)
        for (i in 0..3) {
            val radius = context.dp(if (i == dragging || isFocused && focus == i) 13 else 9).toFloat()
            paint.color = Color.WHITE
            canvas.drawCircle(x(i), y(i), radius, paint)
            paint.color = ui.accent
            canvas.drawCircle(x(i), y(i), radius - context.dp(2), paint)
        }
    }

    private fun move(x: Float, y: Float) {
        if (image.isEmpty) return
        corners = moveCorner(corners, focus,
            ((x - image.left) / image.width()).toDouble(), ((y - image.top) / image.height()).toDouble())
        invalidate()
    }

    override fun onTouchEvent(event: MotionEvent): Boolean {
        if (!isEnabled || bitmap == null || image.isEmpty) return false
        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN -> {
                dragging = (0..3).minByOrNull { hypot(event.x - x(it), event.y - y(it)) }
                    ?.takeIf { hypot(event.x - x(it), event.y - y(it)) <= touchRadius } ?: return false
                focus = dragging
                initial = corners
                parent?.requestDisallowInterceptTouchEvent(true)
                invalidate()
            }
            MotionEvent.ACTION_MOVE -> if (dragging >= 0 && event.pointerCount == 1) move(event.x, event.y)
            MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL, MotionEvent.ACTION_POINTER_DOWN -> {
                if (dragging < 0) return false
                if (event.actionMasked != MotionEvent.ACTION_UP) corners = initial
                else if (initial == corners) performClick()
                dragging = -1
                parent?.requestDisallowInterceptTouchEvent(false)
                invalidate()
            }
        }
        return true
    }

    override fun performClick(): Boolean {
        if (bitmap == null || !isEnabled) return false
        super.performClick()
        if (dragging < 0) focus = (focus + 1) % 4
        onCorner?.invoke(focus)
        contentDescription = ui.tr("app.scan.markCorner", focus + 1)
        invalidate()
        return true
    }

    override fun onKeyDown(keyCode: Int, event: KeyEvent): Boolean {
        if (isEnabled && bitmap != null) {
            val dx = when (keyCode) {
                KeyEvent.KEYCODE_DPAD_LEFT -> -1
                KeyEvent.KEYCODE_DPAD_RIGHT -> 1
                else -> 0
            }
            val dy = when (keyCode) {
                KeyEvent.KEYCODE_DPAD_UP -> -1
                KeyEvent.KEYCODE_DPAD_DOWN -> 1
                else -> 0
            }
            if (abs(dx) + abs(dy) > 0) {
                val step = context.dp(if (event.isShiftPressed) 8 else 1)
                move(x(focus) + dx * step, y(focus) + dy * step)
                return true
            }
        }
        return super.onKeyDown(keyCode, event)
    }
}
