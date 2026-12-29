package hehs.inkcanvas.qiqi.livescan

import hehs.inkcanvas.qiqi.R

import android.annotation.SuppressLint
import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Path
import android.os.Build
import android.os.SystemClock
import android.text.TextUtils
import android.view.Gravity
import android.view.SurfaceView
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.view.WindowInsets
import android.widget.FrameLayout
import android.widget.GridLayout
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import hehs.inkcanvas.qiqi.plugins.livescan.LiveScanContract as Contract
import kotlin.math.roundToInt

internal enum class Action(val label: String, val suffix: String = "") {
    CLOSE(Contract.CLOSE), FOCUS(Contract.FOCUS), SWITCH(Contract.SWITCH),
    DARKEN(Contract.EV, " −"), LIGHTEN(Contract.EV, " +"),
    SMALLER(Contract.ZOOM_OUT), LARGER(Contract.ZOOM_IN), SHUTTER(Contract.CAPTURE)
}

private const val ACCENT = 0xff67e3c3.toInt()
private const val INK = 0xff111821.toInt()
private fun Context.dp(value: Int) = (value * resources.displayMetrics.density).roundToInt()

@SuppressLint("ViewConstructor") // Constructed only in code with signed, localized host labels.
internal class LiveView(
    context: Context,
    labels: Map<String, String>,
    presentation: Boolean = false,
    private val onAction: (Action) -> Unit
) : LinearLayout(context) {
    val preview = SurfaceView(context)
    private val paper = PaperOverlay(context)
    private val panel = LinearLayout(context).apply {
        orientation = VERTICAL
        gravity = Gravity.CENTER
    }
    private val tools = GridLayout(context)
    private val scroll = ScrollView(context)
    private val body = LinearLayout(context).apply { orientation = VERTICAL }
    private val status = TextView(context)
    private val title = TextView(context)
    private val buttons = Action.entries.associateWith { kind ->
        Control(context, kind).apply {
            contentDescription = labels.getValue(kind.label) + kind.suffix
            tooltipText = contentDescription
            isFocusable = true
            setOnClickListener { onAction(kind) }
        }
    }
    private var side: Boolean? = null
    private var frame: FrameSize? = null
    private var angle = 0
    private var mirrored = false
    private val stage = object : FrameLayout(context) {
        override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
            val w = MeasureSpec.getSize(widthMeasureSpec)
            val h = MeasureSpec.getSize(heightMeasureSpec)
            val fit = frame?.fit(w, h, angle)
            for (i in 0 until childCount) {
                getChildAt(i).measure(MeasureSpec.makeMeasureSpec(fit?.width ?: w, MeasureSpec.EXACTLY),
                    MeasureSpec.makeMeasureSpec(fit?.height ?: h, MeasureSpec.EXACTLY))
            }
            setMeasuredDimension(w, h)
        }
    }

    init {
        setBackgroundColor(INK)
        setPadding(0, 0, 0, 0)
        val bar = LinearLayout(context).apply {
            gravity = Gravity.CENTER_VERTICAL
            setPadding(context.dp(4), 0, context.dp(16), 0)
            addView(buttons.getValue(Action.CLOSE), context.dp(48), context.dp(48))
            addView(title.apply {
                text = labels.getValue(Contract.LIVE)
                textSize = 17f
                setTextColor(ACCENT)
                setTypeface(typeface, android.graphics.Typeface.BOLD)
                maxLines = 1
                ellipsize = TextUtils.TruncateAt.END
            }, LayoutParams(0, WRAP_CONTENT, 1f))
            addView(status.apply {
                textSize = 14f
                setTextColor(Color.WHITE)
                maxLines = 1
                textDirection = TEXT_DIRECTION_LTR
            })
        }
        body.addView(bar, MATCH_PARENT, context.dp(52))
        stage.setBackgroundColor(Color.BLACK)
        stage.addView(preview, FrameLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT, Gravity.CENTER))
        stage.addView(paper, FrameLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT, Gravity.CENTER))
        body.addView(stage, LayoutParams(MATCH_PARENT, 0, 1f))
        addView(body)
        scroll.addView(tools, FrameLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT, Gravity.CENTER_HORIZONTAL))
        panel.addView(scroll)
        if (!presentation) panel.addView(buttons.getValue(Action.SHUTTER), context.dp(76), context.dp(76))
        addView(panel)
        state(null, false, false, 0, 1f)
        respectInsets()
    }

    @Suppress("DEPRECATION")
    private fun respectInsets() {
        setOnApplyWindowInsetsListener { _, insets ->
            if (Build.VERSION.SDK_INT >= 30) {
                val area = insets.getInsets(WindowInsets.Type.systemBars() or WindowInsets.Type.displayCutout())
                setPadding(area.left, area.top, area.right, area.bottom)
            } else {
                setPadding(insets.systemWindowInsetLeft, insets.systemWindowInsetTop,
                    insets.systemWindowInsetRight, insets.systemWindowInsetBottom)
            }
            insets
        }
    }

    override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
        val width = MeasureSpec.getSize(widthMeasureSpec) - paddingLeft - paddingRight
        val height = MeasureSpec.getSize(heightMeasureSpec) - paddingTop - paddingBottom
        val landscape = width > height && width >= context.dp(320)
        val columns = if (landscape) 2 else if (width >= context.dp(288)) 6 else 3
        if (side != landscape || columns != tools.columnCount) {
            side = landscape
            orientation = if (landscape) HORIZONTAL else VERTICAL
            (body.layoutParams as LayoutParams).apply {
                this.width = if (landscape) 0 else MATCH_PARENT
                this.height = if (landscape) MATCH_PARENT else 0
                weight = 1f
            }
            (panel.layoutParams as LayoutParams).apply {
                this.width = if (landscape) context.dp(112) else MATCH_PARENT
                this.height = if (landscape) MATCH_PARENT else WRAP_CONTENT
            }
            (scroll.layoutParams as LayoutParams).apply {
                this.width = MATCH_PARENT
                this.height = if (landscape) 0 else WRAP_CONTENT
                weight = if (landscape) 1f else 0f
            }
            tools.removeAllViews()
            tools.columnCount = columns
            for (kind in listOf(Action.FOCUS, Action.SWITCH, Action.DARKEN, Action.LIGHTEN, Action.SMALLER, Action.LARGER)) {
                tools.addView(buttons.getValue(kind), context.dp(48), context.dp(48))
            }
        }
        super.onMeasure(widthMeasureSpec, heightMeasureSpec)
    }

    fun orient(size: FrameSize, rotation: Int, front: Boolean) {
        if (frame != size || angle != rotation || front != mirrored) {
            frame = size
            angle = rotation
            mirrored = front
            paper.points = DoubleArray(0)
            stage.requestLayout()
        }
    }

    fun outline(raw: DoubleArray) {
        paper.points = PaperTracker.preview(raw, paper.points, angle, mirrored)
    }

    fun focus() = paper.focus()

    fun state(lens: Lens?, ready: Boolean, canSwitch: Boolean, ev: Int, zoom: Float) {
        val factor = (zoom * 10).roundToInt() / 10f
        val compensation = ev * (lens?.exposureStep ?: 1f)
        status.text = if (ready) context.getString(R.string.camera_values, factor, compensation) else ""
        title.alpha = if (ready) 1f else 0.62f
        if (!ready) paper.reset()
        for ((kind, button) in buttons) {
            button.isEnabled = kind == Action.CLOSE || ready && lens != null && when (kind) {
                Action.SWITCH -> canSwitch
                Action.FOCUS -> lens.focus != android.hardware.camera2.CaptureRequest.CONTROL_AF_MODE_OFF
                Action.DARKEN -> ev > lens.exposure.lower
                Action.LIGHTEN -> ev < lens.exposure.upper
                Action.SMALLER -> zoom > 1f
                Action.LARGER -> zoom < lens.maxZoom
                else -> true
            }
            button.alpha = if (button.isEnabled) 1f else 0.3f
        }
    }
}

private class PaperOverlay(context: Context) : View(context) {
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG)
    private val path = Path()
    private var focusingUntil = 0L

    fun focus() {
        focusingUntil = SystemClock.uptimeMillis() + 800
        invalidate()
    }

    fun reset() {
        focusingUntil = 0L
        points = DoubleArray(0)
    }
    var points = DoubleArray(0)
        set(value) {
            field = value
            invalidate()
        }

    override fun onDraw(canvas: Canvas) {
        val remaining = focusingUntil - SystemClock.uptimeMillis()
        if (remaining > 0) {
            paint.style = Paint.Style.STROKE
            paint.strokeWidth = context.dp(2).toFloat()
            paint.color = Color.WHITE
            paint.alpha = minOf(255, remaining.toInt())
            val size = context.dp(18) + context.dp(12) * (remaining / 800f)
            canvas.drawCircle(width / 2f, height / 2f, size, paint)
            postInvalidateOnAnimation()
        }
        if (points.isEmpty()) return
        path.rewind()
        fun x(i: Int) = (points[i] * width).toFloat()
        fun y(i: Int) = (points[i + 1] * height).toFloat()
        path.moveTo(x(0), y(0))
        for (i in 2..6 step 2) path.lineTo(x(i), y(i))
        path.close()
        paint.style = Paint.Style.FILL
        paint.color = 0x1a67e3c3
        canvas.drawPath(path, paint)
        paint.style = Paint.Style.STROKE
        paint.strokeWidth = context.dp(3).toFloat()
        paint.color = ACCENT
        canvas.drawPath(path, paint)
        paint.style = Paint.Style.FILL
        for (i in 0..6 step 2) {
            paint.color = INK
            canvas.drawCircle(x(i), y(i), context.dp(6).toFloat(), paint)
            paint.color = ACCENT
            canvas.drawCircle(x(i), y(i), context.dp(4).toFloat(), paint)
        }
    }
}

/** Hand-drawn controls avoid a font or network dependency in the camera APK. */
@SuppressLint("ViewConstructor") // Each control requires its concrete camera action.
private class Control(context: Context, private val action: Action) : View(context) {
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        strokeCap = Paint.Cap.ROUND
        strokeJoin = Paint.Join.ROUND
        strokeWidth = 1.9f
    }

    override fun drawableStateChanged() {
        super.drawableStateChanged()
        invalidate()
    }

    override fun onDraw(canvas: Canvas) {
        canvas.translate(width / 2f, height / 2f)
        canvas.scale(resources.displayMetrics.density, resources.displayMetrics.density)
        paint.style = Paint.Style.FILL
        val active = isPressed || isFocused
        if (action == Action.SHUTTER) {
            paint.color = if (active) ACCENT else Color.WHITE
            canvas.drawCircle(0f, 0f, 24f, paint)
            paint.style = Paint.Style.STROKE
            paint.color = ACCENT
            canvas.drawCircle(0f, 0f, 29f, paint)
            return
        }
        paint.color = if (active) 0xff405161.toInt() else 0xff202d3b.toInt()
        canvas.drawCircle(0f, 0f, 20f, paint)
        paint.color = Color.WHITE
        paint.style = Paint.Style.STROKE
        fun line(a: Int, b: Int, c: Int, d: Int) = canvas.drawLine(a.toFloat(), b.toFloat(), c.toFloat(), d.toFloat(), paint)
        when (action) {
            Action.CLOSE -> { line(-6, -6, 6, 6); line(-6, 6, 6, -6) }
            Action.FOCUS -> {
                repeat(4) {
                    line(-8, -4, -8, -8)
                    line(-8, -8, -4, -8)
                    canvas.rotate(90f)
                }
                canvas.drawCircle(0f, 0f, 3f, paint)
            }
            Action.SWITCH -> repeat(2) {
                canvas.drawArc(-8f, -8f, 8f, 8f, -150f, 120f, false, paint)
                line(7, -9, 7, -4)
                line(7, -4, 2, -4)
                canvas.rotate(180f)
            }
            Action.DARKEN, Action.LIGHTEN -> {
                canvas.translate(-3f, -2f)
                canvas.drawCircle(0f, 0f, 3.6f, paint)
                repeat(8) { line(0, -7, 0, -8); canvas.rotate(45f) }
                line(8, 9, 14, 9)
                if (action == Action.LIGHTEN) line(11, 6, 11, 12)
            }
            Action.SMALLER, Action.LARGER -> {
                canvas.drawCircle(-2f, -2f, 7f, paint)
                line(3, 3, 9, 9)
                line(-5, -2, 1, -2)
                if (action == Action.LARGER) line(-2, -5, -2, 1)
            }
            Action.SHUTTER -> Unit
        }
    }
}
