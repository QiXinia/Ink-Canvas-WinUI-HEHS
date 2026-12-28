package hehs.inkcanvas.qiqi.livescan

import android.annotation.SuppressLint
import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Path
import android.graphics.RectF
import android.graphics.drawable.GradientDrawable
import android.graphics.drawable.StateListDrawable
import android.text.TextUtils
import android.view.Gravity
import android.view.MotionEvent
import android.view.ScaleGestureDetector
import android.view.SurfaceView
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.FrameLayout
import android.widget.GridLayout
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import hehs.inkcanvas.qiqi.plugins.livescan.LiveScanContract as Contract
import kotlin.math.roundToInt

internal enum class VisualizerAction(val label: String) {
    BACK(Contract.CLOSE), SWITCH(Contract.CAMERA_SWITCH), TORCH(Contract.TORCH),
    SMALLER(Contract.ZOOM_OUT), LARGER(Contract.ZOOM_IN),
    CAPTURE(Contract.CAPTURE), FREEZE(Contract.FREEZE), RESUME(Contract.RESUME),
    ROTATE(Contract.ROTATE), MIRROR(Contract.MIRROR), ANNOTATE(Contract.ANNOTATE),
    UNDO(Contract.UNDO), INSERT(Contract.INSERT), SHARE(Contract.SHARE),
    RETRY(Contract.RETRY), GALLERY(Contract.GALLERY)
}

@SuppressLint("ViewConstructor")
internal class VisualizerView(
    context: Context, private val labels: Map<String, String>, private val sharing: Boolean,
    private val action: (VisualizerAction) -> Unit, private val focus: (CameraPoint) -> Unit,
    private val zoom: (Float) -> Unit, private val inkChanged: () -> Unit,
) : LinearLayout(context) {
    private fun dp(value: Int) = (value * resources.displayMetrics.density).roundToInt()
    private val surfaceColor = 0xff17191e.toInt()
    private val tileColor = 0xff2b303a.toInt()
    private val accent = 0xff8fe8d4.toInt()
    private val inkColor = 0xffe5e9ef.toInt()
    val preview = SurfaceView(context)
    private val title = TextView(context).apply {
        text = labels.getValue(Contract.VISUALIZER)
        setTextColor(Color.WHITE)
        textSize = 17f
        maxLines = 1
    }
    private val status = TextView(context).apply {
        setTextColor(accent)
        textSize = 13f
        maxLines = 2
        accessibilityLiveRegion = ACCESSIBILITY_LIVE_REGION_POLITE
    }
    private val zoomReadout = TextView(context).apply {
        textDirection = TEXT_DIRECTION_LTR
        setTextColor(inkColor)
        textSize = 13f
        gravity = Gravity.CENTER
    }
    private val screen = LinearLayout(context).apply { orientation = VERTICAL }
    private val rail = GridLayout(context).apply { alignmentMode = GridLayout.ALIGN_BOUNDS }
    private val railScroll = ScrollView(context).apply { isFillViewport = false }
    private val header = LinearLayout(context).apply { gravity = Gravity.CENTER_VERTICAL }
    private val controls = VisualizerAction.entries.associateWith(::control)
    private val overlay = StageOverlay(context)
    private var sideways: Boolean? = null
    private var columns = 0
    private var railCell = 62
    private var nativeSize: FrameSize? = null
    private var cameraRotation = 0
    private var manualRotation = 0
    private var isFront = false
    private var manualMirror = false
    private var photo: VisualizerPhoto? = null
    private var annotating = false
    private var ready = false
    private var busy = false
    private var error: String? = null
    private var zoomFactor = 1f
    private var maxZoom = 1f
    private var inspectionZoom = 1f

    private val stage = object : FrameLayout(context) {
        override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
            val width = MeasureSpec.getSize(widthMeasureSpec)
            val height = MeasureSpec.getSize(heightMeasureSpec)
            val fit = nativeSize?.fit(width, height, cameraRotation + manualRotation)
            val tilted = manualRotation % 180 != 0
            val previewWidth = if (tilted) fit?.height ?: height else fit?.width ?: width
            val previewHeight = if (tilted) fit?.width ?: width else fit?.height ?: height
            preview.measure(MeasureSpec.makeMeasureSpec(previewWidth, MeasureSpec.EXACTLY),
                MeasureSpec.makeMeasureSpec(previewHeight, MeasureSpec.EXACTLY))
            this@VisualizerView.overlay.measure(widthMeasureSpec, heightMeasureSpec)
            setMeasuredDimension(width, height)
        }
    }

    init {
        setBackgroundColor(surfaceColor)
        header.addView(controls.getValue(VisualizerAction.BACK), dp(48), dp(52))
        header.addView(LinearLayout(context).apply {
            orientation = VERTICAL
            setPaddingRelative(dp(8), dp(4), dp(8), dp(4))
            addView(title)
            addView(status)
        }, LayoutParams(0, WRAP_CONTENT, 1f))
        header.addView(zoomReadout, dp(60), dp(48))
        header.addView(controls.getValue(VisualizerAction.TORCH), dp(48), dp(52))
        header.addView(controls.getValue(VisualizerAction.SWITCH), dp(48), dp(52))
        screen.addView(header, MATCH_PARENT, WRAP_CONTENT)
        stage.setBackgroundColor(Color.BLACK)
        stage.addView(preview, FrameLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT, Gravity.CENTER))
        stage.addView(overlay, MATCH_PARENT, MATCH_PARENT)
        screen.addView(stage, LayoutParams(MATCH_PARENT, 0, 1f))
        addView(screen)
        rail.setPadding(dp(6), dp(6), dp(6), dp(6))
        railScroll.addView(rail, FrameLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT, Gravity.CENTER_HORIZONTAL))
        addView(railScroll)
    }

    private fun control(kind: VisualizerAction): View = LinearLayout(context).apply {
        orientation = VERTICAL
        gravity = Gravity.CENTER
        isFocusable = true
        val name = labels.getValue(kind.label)
        contentDescription = name
        tooltipText = name
        setOnClickListener { action(kind) }
        val primary = kind in listOf(VisualizerAction.CAPTURE, VisualizerAction.INSERT, VisualizerAction.RETRY)
        val card = kind !in listOf(VisualizerAction.BACK, VisualizerAction.TORCH, VisualizerAction.SWITCH)
        fun background(color: Int, outlined: Boolean = false) = GradientDrawable().apply {
            setColor(color)
            cornerRadius = dp(if (primary) 20 else 12).toFloat()
            if (outlined) setStroke(dp(2), accent)
        }
        background = StateListDrawable().apply {
            val normal = if (primary) accent else if (card) tileColor else Color.TRANSPARENT
            val active = if (primary) 0xffb4f4e7.toInt() else 0xff36464e.toInt()
            addState(intArrayOf(android.R.attr.state_pressed), background(active))
            addState(intArrayOf(android.R.attr.state_focused), background(normal, outlined = true))
            addState(intArrayOf(android.R.attr.state_selected), background(active, outlined = true))
            addState(intArrayOf(), background(normal))
        }
        addView(VisualizerIcon(context, kind, if (primary) surfaceColor else inkColor), dp(24), dp(24))
        if (card) addView(TextView(context).apply {
            text = name
            textSize = 11f
            setTextColor(if (primary) surfaceColor else inkColor)
            maxLines = 2
            setAutoSizeTextTypeUniformWithConfiguration(9, 12, 1, android.util.TypedValue.COMPLEX_UNIT_SP)
            ellipsize = TextUtils.TruncateAt.END
            gravity = Gravity.CENTER
            importantForAccessibility = IMPORTANT_FOR_ACCESSIBILITY_NO
        }, MATCH_PARENT, dp(30))
    }

    override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
        val width = MeasureSpec.getSize(widthMeasureSpec) - paddingLeft - paddingRight
        val height = MeasureSpec.getSize(heightMeasureSpec) - paddingTop - paddingBottom
        val landscape = width > height && width >= dp(520)
        val count = if (landscape) 2 else ((width - dp(12)) / dp(62)).coerceIn(3, 7)
        val cell = if (landscape) dp(76) else minOf(dp(76), (width - dp(12)) / count)
        if (sideways != landscape || columns != count || railCell != cell) {
            sideways = landscape
            columns = count
            railCell = cell
            orientation = if (landscape) HORIZONTAL else VERTICAL
            screen.layoutParams = if (landscape) LayoutParams(0, MATCH_PARENT, 1f) else LayoutParams(MATCH_PARENT, 0, 1f)
            railScroll.layoutParams = if (landscape) LayoutParams(dp(164), MATCH_PARENT)
                else LayoutParams(MATCH_PARENT, WRAP_CONTENT)
            rebuildRail()
        }
        super.onMeasure(widthMeasureSpec, heightMeasureSpec)
    }

    private fun rebuildRail() {
        rail.removeAllViews()
        rail.columnCount = columns.coerceAtLeast(1)
        val items = when {
            error != null -> listOfNotNull(VisualizerAction.RETRY, VisualizerAction.GALLERY.takeUnless { sharing })
            photo != null -> listOf(VisualizerAction.RESUME, VisualizerAction.INSERT, VisualizerAction.ANNOTATE,
                VisualizerAction.UNDO, VisualizerAction.ROTATE, VisualizerAction.MIRROR,
                VisualizerAction.SMALLER, VisualizerAction.LARGER) +
                listOfNotNull(VisualizerAction.SHARE.takeUnless { sharing })
            else -> listOf(VisualizerAction.CAPTURE, VisualizerAction.FREEZE, VisualizerAction.ROTATE,
                VisualizerAction.MIRROR, VisualizerAction.SMALLER, VisualizerAction.LARGER) +
                listOfNotNull(VisualizerAction.SHARE.takeUnless { sharing })
        }
        for (kind in items) {
            rail.addView(controls.getValue(kind), GridLayout.LayoutParams().apply {
                width = (railCell - dp(4)).coerceAtLeast(dp(44))
                height = dp(62)
                setMargins(dp(2), dp(2), dp(2), dp(2))
            })
        }
        updateControls()
    }

    fun orient(size: FrameSize, rotation: Int, front: Boolean, extraRotation: Int, extraMirror: Boolean) {
        nativeSize = size
        cameraRotation = rotation
        isFront = front
        manualRotation = extraRotation
        manualMirror = extraMirror
        preview.rotation = extraRotation.toFloat()
        preview.scaleX = if (extraMirror) -1f else 1f
        stage.requestLayout()
    }

    fun state(lens: Lens?, ready: Boolean, busy: Boolean, canSwitch: Boolean, torch: Boolean, zoom: Float,
              photo: VisualizerPhoto?, annotating: Boolean, error: String?) {
        val pageChange = (this.photo == null) != (photo == null) || this.error != error
        this.photo = photo
        this.error = error
        this.ready = ready
        this.busy = busy
        this.annotating = annotating
        zoomFactor = zoom
        maxZoom = lens?.maxZoom ?: 1f
        if (pageChange) {
            inspectionZoom = 1f
            rebuildRail()
        }
        preview.alpha = if (photo == null) 1f else 0f
        status.text = when {
            error != null -> error
            photo != null -> labels.getValue(Contract.FREEZE)
            ready -> labels.getValue(Contract.LIVE)
            else -> ""
        }
        controls.getValue(VisualizerAction.SWITCH).apply {
            visibility = if (canSwitch && photo == null) VISIBLE else GONE
            isEnabled = !busy
        }
        controls.getValue(VisualizerAction.TORCH).apply {
            visibility = if (lens?.torch == true && photo == null && error == null) VISIBLE else GONE
            isSelected = torch
            alpha = if (torch) 1f else .66f
            isEnabled = ready && !busy
        }
        zoomReadout.text = if (ready || photo != null) context.getString(R.string.visualizer_zoom,
            if (photo == null) zoom else inspectionZoom) else ""
        overlay.contentDescription = if (ready && photo == null) labels.getValue(Contract.TAP_FOCUS) else null
        overlay.isFocusable = ready && photo == null
        overlay.isClickable = ready && photo == null
        overlay.importantForAccessibility = if (ready && photo == null) IMPORTANT_FOR_ACCESSIBILITY_YES
            else IMPORTANT_FOR_ACCESSIBILITY_NO
        updateControls()
        overlay.invalidate()
    }

    private fun updateControls() {
        for (kind in VisualizerAction.entries) {
            if (kind in listOf(VisualizerAction.BACK, VisualizerAction.TORCH, VisualizerAction.SWITCH)) continue
            val control = controls.getValue(kind)
            control.isEnabled = !busy && when (kind) {
                VisualizerAction.CAPTURE, VisualizerAction.FREEZE -> ready && photo == null
                VisualizerAction.ROTATE, VisualizerAction.MIRROR -> ready || photo != null
                VisualizerAction.SMALLER -> if (photo != null) inspectionZoom > 1f else ready && zoomFactor > 1f
                VisualizerAction.LARGER -> if (photo != null) inspectionZoom < 4f else ready && zoomFactor < maxZoom
                VisualizerAction.UNDO -> photo?.annotated == true
                VisualizerAction.ANNOTATE, VisualizerAction.RESUME, VisualizerAction.INSERT -> photo != null
                VisualizerAction.RETRY -> error != null
                else -> true
            }
            control.isSelected = kind == VisualizerAction.ANNOTATE && annotating
            control.alpha = if (control.isEnabled) 1f else .4f
        }
    }

    fun stepZoom(increase: Boolean) {
        val step = if (increase) .5f else -.5f
        if (photo != null) inspect(inspectionZoom + step) else zoom(zoomFactor + step)
    }

    private fun inspect(value: Float) {
        inspectionZoom = value.coerceIn(1f, 4f)
        zoomReadout.text = context.getString(R.string.visualizer_zoom, inspectionZoom)
        updateControls()
        overlay.invalidate()
    }

    private inner class StageOverlay(context: Context) : View(context) {
        private var ring: CameraPoint? = null
        private val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
            color = accent
            style = Paint.Style.STROKE
            strokeWidth = dp(2).toFloat()
        }
        private var moved = false
        private var startX = 0f
        private var startY = 0f
        private val scaleDetector = ScaleGestureDetector(context, object : ScaleGestureDetector.SimpleOnScaleGestureListener() {
            override fun onScaleBegin(detector: ScaleGestureDetector): Boolean {
                moved = true
                photo?.cancel()
                return ready || photo != null
            }

            override fun onScale(detector: ScaleGestureDetector): Boolean {
                if (photo == null) zoom(zoomFactor * detector.scaleFactor)
                else inspect(inspectionZoom * detector.scaleFactor)
                return true
            }
        })

        private fun photoSpace(): RectF {
            val x = width * inspectionZoom / 2
            val y = height * inspectionZoom / 2
            return RectF(width / 2f - x, height / 2f - y, width / 2f + x, height / 2f + y)
        }

        override fun onDraw(canvas: Canvas) {
            val frozen = photo
            if (frozen != null) {
                canvas.drawColor(Color.BLACK)
                frozen.draw(canvas, photoSpace())
            } else ring?.let { canvas.drawCircle(it.x, it.y, dp(22).toFloat(), paint) }
        }

        override fun onTouchEvent(event: MotionEvent): Boolean {
            val frozen = photo
            scaleDetector.onTouchEvent(event)
            when (event.actionMasked) {
                MotionEvent.ACTION_DOWN -> {
                    moved = false
                    startX = event.x
                    startY = event.y
                    if (annotating) frozen?.point(photoSpace(), event.x, event.y)?.let(frozen::start)
                }
                MotionEvent.ACTION_MOVE -> if (!scaleDetector.isInProgress && event.pointerCount == 1) {
                    if (kotlin.math.hypot(event.x - startX, event.y - startY) > dp(8)) moved = true
                    if (annotating) frozen?.point(photoSpace(), event.x, event.y, clamp = true)?.let(frozen::append)
                }
                MotionEvent.ACTION_UP -> {
                    if (frozen != null) {
                        if (frozen.end()) inkChanged()
                    } else if (!moved && ready) nativeSize?.fit(width, height, cameraRotation + manualRotation)?.let { fit ->
                        val x = (event.x - (width - fit.width) / 2f) / fit.width.coerceAtLeast(1)
                        val y = (event.y - (height - fit.height) / 2f) / fit.height.coerceAtLeast(1)
                        if (x in 0f..1f && y in 0f..1f) {
                            showFocus(CameraPoint(event.x, event.y), CameraFormats.sensorPoint(CameraPoint(x, y),
                                cameraRotation + manualRotation, isFront xor manualMirror))
                        }
                    }
                }
                MotionEvent.ACTION_CANCEL -> frozen?.cancel()
            }
            invalidate()
            return true
        }

        override fun performClick(): Boolean {
            super.performClick()
            if (ready && photo == null) showFocus(CameraPoint(width / 2f, height / 2f), CameraPoint(.5f, .5f))
            return true
        }

        private fun showFocus(display: CameraPoint, camera: CameraPoint) {
            ring = display
            focus(camera)
            postDelayed({ if (ring === display) { ring = null; invalidate() } }, 700)
            invalidate()
        }
    }
}

private class VisualizerIcon(context: Context, private val kind: VisualizerAction, color: Int) : View(context) {
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        this.color = color
        strokeWidth = 1.7f
        strokeCap = Paint.Cap.ROUND
        strokeJoin = Paint.Join.ROUND
        style = Paint.Style.STROKE
    }

    init { importantForAccessibility = IMPORTANT_FOR_ACCESSIBILITY_NO }

    override fun onDraw(canvas: Canvas) {
        val saved = canvas.save()
        canvas.scale(width / 24f, height / 24f)
        fun line(vararg points: Float) {
            val path = Path().apply {
                moveTo(points[0], points[1])
                for (i in 2 until points.size step 2) lineTo(points[i], points[i + 1])
            }
            canvas.drawPath(path, paint)
        }
        fun rect(l: Float, t: Float, r: Float, b: Float) = canvas.drawRoundRect(l, t, r, b, 2f, 2f, paint)
        fun arc(start: Float, sweep: Float) = canvas.drawArc(4f, 4f, 20f, 20f, start, sweep, false, paint)
        when (kind) {
            VisualizerAction.BACK -> line(14f, 5f, 7f, 12f, 14f, 19f)
            VisualizerAction.SWITCH -> {
                line(4f, 8f, 20f, 8f, 16f, 4f)
                line(20f, 16f, 4f, 16f, 8f, 20f)
            }
            VisualizerAction.TORCH -> line(13f, 2f, 5f, 14f, 11f, 14f, 10f, 22f, 19f, 10f, 13f, 10f, 13f, 2f)
            VisualizerAction.SMALLER, VisualizerAction.LARGER -> {
                canvas.drawCircle(10f, 10f, 6f, paint)
                line(14f, 14f, 21f, 21f)
                line(7f, 10f, 13f, 10f)
                if (kind == VisualizerAction.LARGER) line(10f, 7f, 10f, 13f)
            }
            VisualizerAction.CAPTURE -> {
                rect(3f, 6f, 21f, 19f)
                canvas.drawCircle(12f, 12.5f, 3.7f, paint)
                line(8f, 6f, 10f, 3.5f, 14f, 3.5f, 16f, 6f)
            }
            VisualizerAction.FREEZE -> {
                rect(3f, 3f, 21f, 21f)
                line(9f, 8f, 9f, 16f)
                line(15f, 8f, 15f, 16f)
            }
            VisualizerAction.RESUME -> line(8f, 5f, 19f, 12f, 8f, 19f, 8f, 5f)
            VisualizerAction.ROTATE, VisualizerAction.RETRY -> { arc(-55f, 295f); line(4f, 4f, 4f, 12f, 12f, 12f) }
            VisualizerAction.MIRROR -> { line(12f, 3f, 12f, 21f); line(3f, 18f, 3f, 6f, 9f, 18f, 3f, 18f); line(21f, 18f, 21f, 6f, 15f, 18f, 21f, 18f) }
            VisualizerAction.ANNOTATE -> line(4f, 20f, 6f, 14f, 16f, 4f, 20f, 8f, 10f, 18f, 4f, 20f)
            VisualizerAction.UNDO -> { line(9f, 5f, 4f, 10f, 9f, 15f); line(4f, 10f, 14f, 10f, 18f, 12f, 20f, 17f) }
            VisualizerAction.INSERT -> { rect(3f, 4f, 21f, 20f); line(12f, 8f, 12f, 16f); line(8f, 12f, 16f, 12f) }
            VisualizerAction.SHARE -> { rect(3f, 4f, 21f, 17f); line(12f, 17f, 12f, 21f); line(8f, 21f, 16f, 21f) }
            VisualizerAction.GALLERY -> { rect(3f, 4f, 21f, 20f); line(4f, 17f, 10f, 11f, 14f, 15f, 17f, 12f, 20f, 15f) }
        }
        canvas.restoreToCount(saved)
    }
}
