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
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import hehs.inkcanvas.qiqi.R
import hehs.inkcanvas.qiqi.plugins.VisualizerPackage
import hehs.inkcanvas.qiqi.plugins.livescan.LiveScanContract as Contract
import kotlin.math.roundToInt

internal enum class VisualizerAction(val label: String) {
    BACK(Contract.BACK), SWITCH(Contract.CAMERA_SWITCH), TORCH(Contract.TORCH),
    SMALLER(Contract.ZOOM_OUT), LARGER(Contract.ZOOM_IN),
    CAPTURE(Contract.CAPTURE), FREEZE(Contract.FREEZE), RESUME(Contract.RESUME),
    ROTATE(Contract.ROTATE), MIRROR(Contract.MIRROR), ANNOTATE(Contract.ANNOTATE),
    UNDO(Contract.UNDO), INSERT(Contract.INSERT), SHARE(Contract.SHARE),
    RETRY(Contract.RETRY), GALLERY(Contract.GALLERY), START(Contract.START);

    companion object {
        fun fromControl(key: String): VisualizerAction = when (key) {
            "switch" -> SWITCH
            "torch" -> TORCH
            "zoomOut" -> SMALLER
            "zoomIn" -> LARGER
            "capture" -> CAPTURE
            "freeze" -> FREEZE
            "resume" -> RESUME
            "rotate" -> ROTATE
            "mirror" -> MIRROR
            "annotate" -> ANNOTATE
            "undo" -> UNDO
            "insert" -> INSERT
            "share" -> SHARE
            else -> error("Unsupported control")
        }
    }
}

@SuppressLint("ViewConstructor")
internal class VisualizerView(
    context: Context, private val labels: Map<String, String>, private val sharing: Boolean,
    private val action: (VisualizerAction) -> Unit, private val focus: (CameraPoint) -> Unit,
    private val zoom: (Float) -> Unit, private val inkChanged: () -> Unit,
    pack: VisualizerPackage,
) : LinearLayout(context) {
    private fun dp(value: Int) = (value * resources.displayMetrics.density).roundToInt()
    private val surfaceColor = 0xff17191e.toInt()
    private val tileColor = 0xff2b303a.toInt()
    private val accent = 0xff80cbff.toInt()
    private val inkColor = 0xffe5e9ef.toInt()
    val preview = SurfaceView(context)
    private val title = TextView(context).apply {
        text = labels.getValue(Contract.VISUALIZER)
        setTextColor(Color.WHITE)
        textSize = 17f
        maxLines = 1
        setAutoSizeTextTypeUniformWithConfiguration(13, 17, 1, android.util.TypedValue.COMPLEX_UNIT_SP)
        ellipsize = TextUtils.TruncateAt.END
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
    private val rail = LinearLayout(context).apply { orientation = VERTICAL; gravity = Gravity.CENTER }
    private val palette = VisualizerPalette(context, labels, pack).apply { visibility = GONE }
    private val live = pack.live.map(VisualizerAction::fromControl)
    private val frozen = pack.frozen.map(VisualizerAction::fromControl)
    private val headerTools = setOf(VisualizerAction.SWITCH, VisualizerAction.TORCH)
    private var startScreen = false
    private var allowShare = false
    private val entryActions = LinearLayout(context).apply {
        gravity = Gravity.CENTER
        orientation = VERTICAL
        setPadding(dp(14), dp(14), dp(14), dp(14))
    }
    private val landing = ScrollView(context).apply {
        isFillViewport = true
        visibility = GONE
        setBackgroundColor(0xff101318.toInt())
        addView(entryActions, FrameLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT))
    }
    private var railMaxHeight = Int.MAX_VALUE
    private val railScroll = object : ScrollView(context) {
        override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
            // Preserve a usable preview in a short split. Landscape has its own full-height column.
            val cap = if (MeasureSpec.getMode(heightMeasureSpec) == MeasureSpec.AT_MOST)
                MeasureSpec.makeMeasureSpec(minOf(railMaxHeight, MeasureSpec.getSize(heightMeasureSpec)), MeasureSpec.AT_MOST)
            else heightMeasureSpec
            super.onMeasure(widthMeasureSpec, cap)
        }
    }
    private val header = LinearLayout(context).apply { gravity = Gravity.CENTER_VERTICAL }
    private val controls = VisualizerAction.entries.associateWith(::control)
    private val gallery = control(VisualizerAction.GALLERY, label = false)
    private val less = control(VisualizerAction.SMALLER, label = false)
    private val more = control(VisualizerAction.LARGER, label = false)
    private val overlay = StageOverlay(context)
    private var sideways: Boolean? = null
    private var columns = 0
    private var railWidth = 0
    private var shortRail = false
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
    private var panX = 0f
    private var panY = 0f
    private var photoRotation = 0
    private var photoMirror = false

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
            if (landing.visibility == VISIBLE) landing.measure(widthMeasureSpec, heightMeasureSpec)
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
        header.addView(less, dp(44), dp(48))
        header.addView(zoomReadout, dp(48), dp(48))
        header.addView(more, dp(44), dp(48))
        for (tool in live.filter { it in headerTools }) header.addView(controls.getValue(tool), dp(46), dp(52))
        header.addView(gallery, dp(44), dp(48))
        screen.addView(header, MATCH_PARENT, WRAP_CONTENT)
        stage.setBackgroundColor(Color.BLACK)
        stage.addView(preview, FrameLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT, Gravity.CENTER))
        stage.addView(overlay, MATCH_PARENT, MATCH_PARENT)
        stage.addView(landing, MATCH_PARENT, MATCH_PARENT)
        screen.addView(stage, LayoutParams(MATCH_PARENT, 0, 1f))
        screen.addView(palette, MATCH_PARENT, dp(50))
        addView(screen)
        rail.setPadding(dp(6), dp(6), dp(6), dp(6))
        railScroll.addView(rail, FrameLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT, Gravity.CENTER_HORIZONTAL))
        addView(railScroll)
    }

    private fun control(kind: VisualizerAction, label: Boolean = true): View = LinearLayout(context).apply {
        orientation = VERTICAL
        gravity = Gravity.CENTER
        isFocusable = true
        val name = labels.getValue(kind.label)
        contentDescription = name
        tooltipText = name
        setOnClickListener { action(kind) }
        val entry = label && kind in listOf(VisualizerAction.RETRY, VisualizerAction.START, VisualizerAction.GALLERY)
        if (entry) orientation = HORIZONTAL
        val primary = kind in listOf(VisualizerAction.CAPTURE, VisualizerAction.INSERT, VisualizerAction.RETRY, VisualizerAction.START)
        val card = label && kind !in listOf(VisualizerAction.BACK, VisualizerAction.TORCH, VisualizerAction.SWITCH)
        fun background(color: Int, outlined: Boolean = false) = GradientDrawable().apply {
            setColor(color)
            cornerRadius = dp(if (primary) 16 else 10).toFloat()
            if (outlined) setStroke(dp(2), accent)
        }
        background = StateListDrawable().apply {
            val normal = if (primary) accent else if (card) tileColor else Color.TRANSPARENT
            val active = if (primary) 0xffb4dfff.toInt() else 0xff294868.toInt()
            addState(intArrayOf(android.R.attr.state_pressed), background(active))
            addState(intArrayOf(android.R.attr.state_focused), background(normal, outlined = true))
            addState(intArrayOf(android.R.attr.state_selected), background(active, outlined = true))
            addState(intArrayOf(), background(normal))
        }
        addView(VisualizerIcon(context, kind, if (primary) surfaceColor else inkColor), dp(24), dp(24))
        if (card) addView(TextView(context).apply {
            text = name
            textSize = if (entry) 14f else 11f
            setTextColor(if (primary) surfaceColor else inkColor)
            maxLines = 2
            setAutoSizeTextTypeUniformWithConfiguration(if (entry) 11 else 9, if (entry) 15 else 12,
                1, android.util.TypedValue.COMPLEX_UNIT_SP)
            if (entry) setPaddingRelative(dp(10), 0, 0, 0) else setPadding(dp(3), 0, dp(3), 0)
            ellipsize = TextUtils.TruncateAt.END
            gravity = Gravity.CENTER
            importantForAccessibility = IMPORTANT_FOR_ACCESSIBILITY_NO
        }, if (entry) WRAP_CONTENT else MATCH_PARENT, dp(if (entry) 48 else 30))
    }

    override fun onMeasure(widthMeasureSpec: Int, heightMeasureSpec: Int) {
        val width = (MeasureSpec.getSize(widthMeasureSpec) - paddingLeft - paddingRight).coerceAtLeast(0)
        val height = (MeasureSpec.getSize(heightMeasureSpec) - paddingTop - paddingBottom).coerceAtLeast(0)
        railMaxHeight = (height - dp(if (photo != null && annotating) 202 else 152)).coerceAtLeast(dp(78))
        val landscape = width > height && width >= dp(350)
        val portraitSpace = (width - rail.paddingLeft - rail.paddingRight).coerceAtLeast(0)
        val count = when {
            landscape -> if (height >= dp(488)) 1 else 2
            portraitSpace < dp(272) -> (portraitSpace / dp(54)).coerceIn(2, 4)
            else -> (portraitSpace / dp(68)).coerceIn(4, 7)
        }
        val innerWidth = when {
            !landscape -> portraitSpace
            count == 1 -> dp(96)
            width < dp(440) -> dp(130)
            else -> dp(160)
        }
        val sideWidth = innerWidth + rail.paddingLeft + rail.paddingRight
        val compact = landscape && height < dp(276)
        if (sideways != landscape || columns != count || railWidth != innerWidth || shortRail != compact) {
            shortRail = compact
            sideways = landscape
            columns = count
            railWidth = innerWidth
            orientation = if (landscape) HORIZONTAL else VERTICAL
            screen.layoutParams = if (landscape) LayoutParams(0, MATCH_PARENT, 1f) else LayoutParams(MATCH_PARENT, 0, 1f)
            railScroll.isFillViewport = landscape
            railScroll.layoutParams = if (landscape) LayoutParams(sideWidth, MATCH_PARENT)
                else LayoutParams(MATCH_PARENT, WRAP_CONTENT)
            rebuildRail()
        }
        // A narrow split or display cutout can consume most of the header beside the side rail.
        val stageWidth = if (landscape && railScroll.visibility == VISIBLE) width - sideWidth else width
        val showZoomButtons = photo != null && stageWidth >= dp(390)
        more.visibility = if (showZoomButtons) VISIBLE else GONE
        less.visibility = more.visibility
        zoomReadout.visibility = if ((ready || photo != null) && stageWidth >= dp(280)) VISIBLE else GONE
        val liveTools = headerTools.count { controls.getValue(it).visibility == VISIBLE }
        val fixed = dp(48 + 46 * liveTools + (if (gallery.visibility == VISIBLE) 44 else 0) +
            (if (showZoomButtons) 88 else 0) + (if (zoomReadout.visibility == VISIBLE) 48 else 0))
        title.visibility = if (stageWidth - fixed >= dp(128) || startScreen || error != null) VISIBLE else GONE
        status.visibility = if (stageWidth - fixed >= dp(72) || error != null) VISIBLE else GONE
        super.onMeasure(widthMeasureSpec, heightMeasureSpec)
    }

    private fun rebuildRail() {
        for (row in 0 until rail.childCount) (rail.getChildAt(row) as LinearLayout).removeAllViews()
        rail.removeAllViews()
        entryActions.removeAllViews()
        val choose = startScreen || error != null
        landing.visibility = if (choose) VISIBLE else GONE
        railScroll.visibility = if (choose) GONE else VISIBLE
        if (choose) {
            val primary = if (error != null) VisualizerAction.RETRY else VisualizerAction.START
            val entries = listOfNotNull(primary, VisualizerAction.GALLERY.takeUnless { sharing })
            for (kind in entries) {
                val button = controls.getValue(kind)
                entryActions.addView(button, LayoutParams(dp(228), dp(58)).apply {
                    topMargin = dp(5)
                    bottomMargin = dp(5)
                })
            }
        } else {
            val items = if (photo != null) frozen.filter { it != VisualizerAction.SHARE || allowShare }
            else live.filter { it !in headerTools } +
                listOfNotNull(VisualizerAction.ROTATE, VisualizerAction.MIRROR,
                    VisualizerAction.SHARE.takeIf { allowShare })
            val limit = columns.coerceAtLeast(1)
            val rows = (items.size + limit - 1) / limit
            var offset = 0
            for (r in 0 until rows) {
                val count = (items.size - offset + rows - r - 1) / (rows - r)
                val line = LinearLayout(context).apply { gravity = Gravity.CENTER }
                val cell = minOf(dp(116), railWidth / count)
                repeat(count) {
                    val kind = items[offset++]
                    line.addView(controls.getValue(kind), LayoutParams(
                        (cell - 2 * dp(2)).coerceAtLeast(dp(44)), dp(if (shortRail) 54 else 62)).apply {
                        val gap = dp(if (shortRail) 1 else 2)
                        setMargins(dp(2), gap, dp(2), gap)
                    })
                }
                rail.addView(line, MATCH_PARENT, WRAP_CONTENT)
            }
        }
        railScroll.scrollTo(0, 0)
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
              photo: VisualizerPhoto?, annotating: Boolean, error: String?, idle: Boolean = false,
              canShare: Boolean = true) {
        val pageChange = this.photo !== photo || this.error != error || startScreen != idle || allowShare != (canShare && !sharing)
        startScreen = idle
        allowShare = canShare && !sharing
        this.photo = photo
        this.error = error
        this.ready = ready
        this.busy = busy
        this.annotating = annotating
        zoomFactor = zoom
        maxZoom = lens?.maxZoom ?: 1f
        if (pageChange || photo != null && (photo.rotation != photoRotation || photo.mirror != photoMirror)) {
            inspectionZoom = 1f
            panX = 0f
            panY = 0f
            photoRotation = photo?.rotation ?: 0
            photoMirror = photo?.mirror ?: false
        }
        if (pageChange) rebuildRail()
        palette.visibility = if (photo != null && annotating) VISIBLE else GONE
        palette.setInteractive(!busy)
        more.visibility = if (photo != null) VISIBLE else GONE
        less.visibility = more.visibility
        gallery.visibility = if (error == null && !idle && !sharing) VISIBLE else GONE
        gallery.isEnabled = !busy
        preview.visibility = if (photo == null && error == null && !idle) VISIBLE else INVISIBLE
        status.text = when {
            error != null -> error
            photo != null -> labels.getValue(Contract.FREEZE)
            ready -> labels.getValue(Contract.LIVE)
            else -> ""
        }
        controls.getValue(VisualizerAction.SWITCH).apply {
            visibility = if (canSwitch && photo == null && error == null && !idle) VISIBLE else GONE
            isEnabled = !busy
        }
        controls.getValue(VisualizerAction.TORCH).apply {
            visibility = if (lens?.torch == true && photo == null && error == null && !idle) VISIBLE else GONE
            isSelected = torch
            alpha = if (torch) 1f else .66f
            isEnabled = ready && !busy
        }
        zoomReadout.visibility = if (ready || photo != null) VISIBLE else GONE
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
        less.isEnabled = photo != null && !busy && inspectionZoom > 1f
        more.isEnabled = photo != null && !busy && inspectionZoom < 4f
        less.alpha = if (less.isEnabled) 1f else .4f
        more.alpha = if (more.isEnabled) 1f else .4f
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
                VisualizerAction.START -> startScreen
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

    private fun inspect(value: Float, focusX: Float = overlay.width / 2f, focusY: Float = overlay.height / 2f) {
        if (!value.isFinite() || !focusX.isFinite() || !focusY.isFinite()) return
        val next = value.coerceIn(1f, 4f)
        val ratio = next / inspectionZoom
        panX = panX * ratio + (focusX - overlay.width / 2f) * (1 - ratio)
        panY = panY * ratio + (focusY - overlay.height / 2f) * (1 - ratio)
        inspectionZoom = next
        overlay.constrainPan()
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
        private var lastX = 0f
        private var lastY = 0f
        private var multiple = false
        private var lastFocusX = 0f
        private var lastFocusY = 0f
        private val scaleDetector = ScaleGestureDetector(context, object : ScaleGestureDetector.SimpleOnScaleGestureListener() {
            override fun onScaleBegin(detector: ScaleGestureDetector): Boolean {
                moved = true
                photo?.cancel()
                lastFocusX = detector.focusX
                lastFocusY = detector.focusY
                return ready || photo != null
            }

            override fun onScale(detector: ScaleGestureDetector): Boolean {
                if (photo == null) zoom(zoomFactor * detector.scaleFactor)
                else {
                    panX += detector.focusX - lastFocusX
                    panY += detector.focusY - lastFocusY
                    inspect(inspectionZoom * detector.scaleFactor, detector.focusX, detector.focusY)
                    lastFocusX = detector.focusX
                    lastFocusY = detector.focusY
                }
                return true
            }
        })

        fun constrainPan() {
            val current = photo ?: return
            val fit = current.viewImage(RectF(0f, 0f, width.toFloat(), height.toFloat()))
            val dx = ((fit.width() * inspectionZoom - width) / 2f).coerceAtLeast(0f)
            val dy = ((fit.height() * inspectionZoom - height) / 2f).coerceAtLeast(0f)
            panX = panX.coerceIn(-dx, dx)
            panY = panY.coerceIn(-dy, dy)
        }

        override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) {
            super.onSizeChanged(w, h, oldw, oldh)
            constrainPan()
        }

        private fun photoSpace(): RectF {
            val x = width * inspectionZoom / 2
            val y = height * inspectionZoom / 2
            return RectF(width / 2f - x, height / 2f - y, width / 2f + x, height / 2f + y).apply { offset(panX, panY) }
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
            if (busy) { frozen?.cancel(); return true }
            scaleDetector.onTouchEvent(event)
            when (event.actionMasked) {
                MotionEvent.ACTION_DOWN -> {
                    moved = false
                    startX = event.x
                    startY = event.y
                    lastX = event.x
                    lastY = event.y
                    multiple = false
                    if (annotating) frozen?.point(photoSpace(), event.x, event.y)?.let {
                        frozen.start(it, palette.color, palette.weight)
                    }
                }
                MotionEvent.ACTION_POINTER_DOWN -> {
                    multiple = true
                    moved = true
                    frozen?.cancel()
                }
                MotionEvent.ACTION_MOVE -> if (!multiple && !scaleDetector.isInProgress && event.pointerCount == 1) {
                    if (kotlin.math.hypot(event.x - startX, event.y - startY) > dp(8)) moved = true
                    if (annotating) frozen?.point(photoSpace(), event.x, event.y, clamp = true)?.let(frozen::append)
                    else if (frozen != null && inspectionZoom > 1f) {
                        panX += event.x - lastX
                        panY += event.y - lastY
                        constrainPan()
                    }
                    lastX = event.x
                    lastY = event.y
                }
                MotionEvent.ACTION_UP -> {
                    if (frozen != null) {
                        if (annotating && !multiple) frozen.point(photoSpace(), event.x, event.y, true)?.let(frozen::append)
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
            VisualizerAction.CAPTURE, VisualizerAction.START -> {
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
            VisualizerAction.SHARE -> {
                rect(2.5f, 3f, 21.5f, 17f)
                line(12f, 17f, 12f, 21f)
                line(8f, 21f, 16f, 21f)
                line(8f, 10.5f, 12f, 6.5f, 16f, 10.5f)
                line(12f, 7f, 12f, 14f)
            }
            VisualizerAction.GALLERY -> { rect(3f, 4f, 21f, 20f); line(4f, 17f, 10f, 11f, 14f, 15f, 17f, 12f, 20f, 15f) }
        }
        canvas.restoreToCount(saved)
    }
}
