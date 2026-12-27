package hehs.inkcanvas.qiqi.classroom

import android.content.Context
import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.RectF
import android.util.TypedValue
import android.view.Gravity
import android.view.MotionEvent
import hehs.inkcanvas.qiqi.FeatureHost
import android.view.ViewConfiguration
import android.view.ViewGroup
import android.widget.FrameLayout
import hehs.inkcanvas.qiqi.InkUi
import hehs.inkcanvas.qiqi.dp
import kotlin.math.abs
import kotlin.math.min

internal class ClockFace @JvmOverloads constructor(
    context: Context, private val ui: InkUi = (context as FeatureHost).ui, full: Boolean = false
) : FrameLayout(context) {
    private val ring = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        strokeCap = Paint.Cap.ROUND
    }
    private val circle = RectF()
    private var fraction = 1f
    private var tint = ui.accent
    private val time = ui.label("", 32f, bold = true).apply {
        gravity = Gravity.CENTER
        textDirection = TEXT_DIRECTION_LTR
        maxLines = 1
        setAutoSizeTextTypeUniformWithConfiguration(10, if (full) 120 else 84, 1, TypedValue.COMPLEX_UNIT_SP)
    }

    init {
        setWillNotDraw(false)
        addView(time, LayoutParams(LayoutParams.MATCH_PARENT, LayoutParams.MATCH_PARENT))
    }

    fun update(label: String, progress: Float, warning: Boolean) {
        if (time.text != label) time.text = label
        val next = if (warning) ui.danger else ui.accent
        if (tint != next) time.setTextColor(if (warning) next else ui.text)
        if (fraction != progress || tint != next) {
            tint = next
            fraction = progress
            invalidate()
        }
    }

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) {
        val diameter = min(w, h) * .94f
        ring.strokeWidth = (diameter * .042f).coerceAtMost(context.dp(24).toFloat())
        val radius = (diameter - ring.strokeWidth) / 2f
        val cx = w / 2f
        val cy = h / 2f
        circle.set(cx - radius, cy - radius, cx + radius, cy + radius)
        val horizontal = (cx - radius * .83f).toInt().coerceAtLeast(0)
        time.setPadding(horizontal, 0, horizontal, 0)
    }

    override fun onDraw(canvas: Canvas) {
        super.onDraw(canvas)
        ring.color = ui.border
        canvas.drawOval(circle, ring)
        ring.color = tint
        if (fraction > 0f) canvas.drawArc(circle, -90f, fraction * 360f, false, ring)
    }
}

/** Bounds are the board's content area. No overlay permission or system-wide always-on-top window. */
internal class TimerBadge @JvmOverloads constructor(
    context: Context, val ui: InkUi = (context as FeatureHost).ui, open: () -> Unit = {}
) : FrameLayout(context) {
    private val label = ui.label("", 19f, ui.accent, true).apply {
        gravity = Gravity.CENTER
        textDirection = TEXT_DIRECTION_LTR
        maxLines = 1
        setAutoSizeTextTypeUniformWithConfiguration(10, 22, 1, TypedValue.COMPLEX_UNIT_SP)
    }
    private var startX = 0f
    private var startY = 0f
    private var originalX = 0f
    private var originalY = 0f
    private var dragging = false
    private val slop = ViewConfiguration.get(context).scaledTouchSlop

    init {
        addView(label, LayoutParams(LayoutParams.MATCH_PARENT, LayoutParams.MATCH_PARENT))
        background = ui.clickable(ui.surface, 16, ui.border)
        elevation = context.dp(6).toFloat()
        isFocusable = true
        tooltipText = ui.tr("app.countdown.exitCompactHint")
        setPadding(context.dp(8), 0, context.dp(8), 0)
        setOnClickListener { open() }
    }

    fun update(text: String, warning: Boolean) {
        if (label.text != text) {
            label.text = text
            contentDescription = text + " " + ui.tr("app.countdown.exitCompactHint")
        }
        label.setTextColor(if (warning) ui.danger else ui.accent)
    }

    fun place(nextX: Float, nextY: Float) {
        val area = parent as? ViewGroup ?: return
        x = nextX.coerceIn(0f, maxOf(0, area.width - width).toFloat())
        y = nextY.coerceIn(0f, maxOf(0, area.height - height).toFloat())
    }

    override fun onTouchEvent(event: MotionEvent): Boolean {
        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN -> {
                originalX = x
                originalY = y
                startX = event.rawX
                startY = event.rawY
                dragging = false
                isPressed = true
            }
            MotionEvent.ACTION_MOVE -> {
                val dx = event.rawX - startX
                val dy = event.rawY - startY
                if (abs(dx) > slop || abs(dy) > slop) dragging = true
                if (dragging) place(originalX + dx, originalY + dy)
            }
            MotionEvent.ACTION_UP -> {
                isPressed = false
                if (!dragging) performClick()
            }
            MotionEvent.ACTION_CANCEL -> isPressed = false
        }
        return true
    }

    override fun performClick() = super.performClick()
}
