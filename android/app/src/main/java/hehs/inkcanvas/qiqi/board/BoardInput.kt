package hehs.inkcanvas.qiqi.board

import android.graphics.Canvas
import android.graphics.Color
import android.graphics.DashPathEffect
import android.graphics.Paint
import android.graphics.Path
import android.os.Build
import android.os.SystemClock
import android.view.KeyEvent
import android.view.MotionEvent
import android.view.View
import android.view.ViewConfiguration
import kotlin.math.abs
import kotlin.math.atan2
import kotlin.math.cos
import kotlin.math.max
import kotlin.math.sin

internal fun MotionEvent.pen(i: Int = actionIndex) =
    getToolType(i) == MotionEvent.TOOL_TYPE_STYLUS || getToolType(i) == MotionEvent.TOOL_TYPE_ERASER

internal enum class StylusPressure { DISABLED, AXIS, UNKNOWN_DEVICE }
internal data class SelectionToolRegion(val bounds: Box, val handles: List<Vec>)

internal fun MotionEvent.stylusPressure(enabled: Boolean): StylusPressure {
    if (!enabled) return StylusPressure.DISABLED
    val sourceDevice = device ?: return StylusPressure.UNKNOWN_DEVICE
    return if (sourceDevice.motionRanges.any { it.axis == MotionEvent.AXIS_PRESSURE && isFromSource(it.source) })
        StylusPressure.AXIS else StylusPressure.DISABLED
}

/** Share pressure, stylus tilt and historical packet timing between the board and reader overlays. */
internal fun MotionEvent.inkSample(index: Int, history: Int, position: Vec, stylus: Boolean, startedAt: Long,
                                   pressureInput: StylusPressure, captureTilt: Boolean = true): Sample {
    val current = history == historySize
    val time = if (current) eventTime else getHistoricalEventTime(history)
    if (!stylus) return Sample(position, time = time - startedAt)
    fun axis(key: Int): Float = if (current) getAxisValue(key, index)
        else getHistoricalAxisValue(key, index, history)
    val pressure = if (pressureInput == StylusPressure.DISABLED) .5f else axis(MotionEvent.AXIS_PRESSURE)
    val lifting = current && (actionMasked == MotionEvent.ACTION_UP || actionMasked == MotionEvent.ACTION_POINTER_UP)
    // A supported axis can report a real zero during contact. Zero on lift marks release.
    val hasPressure = pressure.isFinite() && when (pressureInput) {
        StylusPressure.DISABLED -> false
        StylusPressure.AXIS -> pressure > 0f || pressure == 0f && !lifting
        StylusPressure.UNKNOWN_DEVICE -> pressure > 0f
    }
    val tilt = if (captureTilt) axis(MotionEvent.AXIS_TILT) else 0f
    val direction = if (tilt.isFinite() && tilt > 0f) axis(MotionEvent.AXIS_ORIENTATION) else Float.NaN
    val degrees = if (direction.isFinite()) Math.toDegrees(tilt.toDouble()).toFloat().coerceAtMost(90f) else 0f
    return Sample(position, if (hasPressure) pressure else .5f, time = time - startedAt,
        tiltX = if (degrees == 0f) 0f else sin(direction) * degrees,
        tiltY = if (degrees == 0f) 0f else -cos(direction) * degrees, hasPressure = hasPressure)
}

/** One in-flight transaction. Down/move never publish partially drawn or erased content. */
internal class BoardInput(
    private val board: InkBoard,
    private val editor: BoardEngine,
    private val renderer: BoardRenderer,
    private val contactAt: (MotionEvent, View, Int, Int) -> TouchContact? = MotionEvent::touchContact,
) {
    private enum class Mode {
        IDLE, PEN, SHAPE, ERASE, ERASE_LASSO, MOVE, SCALE, ROTATE, BOX, LASSO, PAN, PINCH, RESIZE, LASER, ADVANCED,
        PALM_CANDIDATE, PALM_ERASE, CONTACT_REJECTED,
    }
    private enum class Handle(val x: Float, val y: Float) {
        TOP_LEFT(0f, 0f), TOP(.5f, 0f), TOP_RIGHT(1f, 0f), RIGHT(1f, .5f),
        BOTTOM_RIGHT(1f, 1f), BOTTOM(.5f, 1f), BOTTOM_LEFT(0f, 1f), LEFT(0f, .5f);

        fun position(box: Box) = Vec(box.left + x * box.width, box.top + y * box.height)
        fun opposite(box: Box) = entries[(ordinal + 4) % entries.size].position(box)
        fun visible(box: Box, dp: Float) = when {
            x == .5f -> box.width >= 48 * dp && box.height >= 24 * dp
            y == .5f -> box.height >= 48 * dp && box.width >= 24 * dp
            else -> true
        }
    }

    private class FrameOutline(bounds: Box, private val matrix: Affine, dp: Float) {
        private val xScale = Vec(matrix.a, matrix.b).length().coerceAtLeast(.0001f)
        private val yScale = Vec(matrix.c, matrix.d).length().coerceAtLeast(.0001f)
        private val xPad = 5f * dp / xScale
        private val yPad = 5f * dp / yScale
        private val local = Box(bounds.left - xPad, bounds.top - yPad, bounds.right + xPad, bounds.bottom + yPad)
        private val size = Box(0f, 0f, local.width * xScale, local.height * yScale)
        val center = matrix(local.center)
        val corners get() = local.corners().map(matrix::invoke)
        val rotation: Vec
        private val density = dp

        init {
            val top = matrix(Vec(local.center.x, local.top))
            val normal = top - center
            rotation = top + normal * (28f * dp / normal.length().coerceAtLeast(.0001f))
        }

        fun position(handle: Handle) = matrix(handle.position(local))
        fun opposite(handle: Handle) = matrix(handle.opposite(local))
        fun visible(handle: Handle) = handle.visible(size, density)
        operator fun contains(point: Vec) = matrix.inverse()(point) in local
    }

    private var mode = Mode.IDLE
        set(value) {
            if (value == field) return
            val selecting = selectionInteraction
            field = value
            if (selectionInteraction != selecting) board.selectionInteractionChanged()
        }
    val active get() = mode != Mode.IDLE
    val selectionInteraction get() = when (mode) {
        Mode.BOX, Mode.LASSO, Mode.MOVE, Mode.SCALE, Mode.ROTATE, Mode.RESIZE, Mode.ADVANCED -> true
        else -> false
    }
    private var primary = -1
    private var secondary = -1
    private var stylus = false
    private var pressureInput = StylusPressure.DISABLED
    private var captureTilt = false
    private var startedAt = 0L
    private var tool = InkTool.PEN
    private var style = InkStyle()
    private var brush: BrushDynamics? = null
    private val shapeHold = BoardShapeHold(board)
    private data class ShapeDraft(val tool: InkTool, val start: Vec, val end: Vec, val page: BoardPage)
    private var shapeDraft: ShapeDraft? = null
    private var from = Vec(0f, 0f)
    private var last = from
    private var origin = from
    private var pivot = from
    private var dragOffset = from
    private var resizeHandle: Handle? = null
    private var resizeSpace = Affine.IDENTITY
    private var pinchSpan = from
    private var pinchZoom = true
    private var pinchTranslate = true
    private var pinchRotate = true
    private var canvasPinch: BoardPinch? = null
    private var startView = Affine.IDENTITY
    private var delta = Affine.IDENTITY
    private var erasing: BoardPage? = null
    private var eraserMotion: AreaEraserMotion? = null
    private data class PalmStroke(val page: BoardPage, val screen: Affine, val calibration: PalmCalibration,
                                  val candidate: PalmEraseCandidate, var radius: Float = 0f)
    private var palmStroke: PalmStroke? = null
    private val eraserRadiusPx get() = (palmStroke?.radius?.takeIf { mode == Mode.PALM_ERASE }
        ?: eraserMotion?.radius ?: (board.eraserWidth * .5f)) * dp
    private val lasso = ArrayList<Vec>()
    private var selectionMembership = SelectionMembership.REPLACE
    private data class LassoEraseStart(val page: BoardPage, val screen: Affine)
    private var lassoEraseStart: LassoEraseStart? = null
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG)
    private val laser = ArrayList<Vec>()
    private var releasedAt: Long? = null
    private data class LabTap(val objectId: String, val time: Long, val origin: Vec)
    private var labTap: LabTap? = null
    private data class VisibleSelection(val ids: Set<String>, val transform: Affine, val outline: FrameOutline)
    private var visibleSelection: VisibleSelection? = null
    private val dp get() = board.density
    private val screen get() = board.worldToScreen
    private val selectionArea get() = editor.selectionFrame?.let { FrameOutline(it.bounds, it.transform.then(screen), dp) }
    val selectionToolRegion: SelectionToolRegion?
        get() {
            if (selectionInteraction) return null
            board.advancedSelection?.let { advanced ->
                val selected = editor.selectionFrame ?: return null
                val matrix = selected.transform.then(advanced.transform.matrix).then(screen)
                val handles = advancedHandles(advanced)
                val bounds = handles.fold(selected.bounds.transformed(matrix)) { area, handle -> area.union(Box.at(handle)) }
                return SelectionToolRegion(bounds, handles)
            }
            val frame = visibleSelection?.takeIf { it.ids == editor.selection && it.transform == screen }?.outline
                ?: selectionArea ?: return null
            val bounds = frame.corners.map(Box::at).reduce(Box::union)
            val handles = if (board.multiSelect) emptyList() else Handle.entries.filter(frame::visible).map(frame::position) + frame.rotation
            return SelectionToolRegion(bounds, handles)
        }

    fun cancel() {
        if (mode == Mode.ADVANCED) board.advancedSelection?.let {
            it.end(cancel = true)
            board.refreshAdvancedSelection()
        }
        shapeHold.clear(forgetInk = true)
        board.smartPreview.clear()
        visibleSelection = null
        labTap = null
        reset()
        shapeDraft = null
        laser.clear()
        releasedAt = null
        board.invalidate()
    }

    /** Back dismisses an unfinished stroke or navigation gesture before leaving the board. */
    fun cancelGestureForBack(): Boolean {
        if (!active && shapeDraft == null) return false
        abortGesture()
        return true
    }

    private fun abortGesture() {
        val restore = mode == Mode.PAN || mode == Mode.PINCH
        cancel()
        if (restore) editor.setView(startView)
    }

    fun cancelSelectionGesture(): Boolean {
        if (!(mode == Mode.PEN && shapeHold.held) && mode !in setOf(Mode.LASSO, Mode.ERASE_LASSO, Mode.BOX, Mode.MOVE, Mode.SCALE, Mode.ROTATE, Mode.RESIZE)) return false
        cancel()
        return true
    }

    private fun reset() {
        shapeHold.clear()
        mode = Mode.IDLE
        dragOffset = Vec(0f, 0f)
        resizeHandle = null
        resizeSpace = Affine.IDENTITY
        primary = -1
        secondary = -1
        canvasPinch = null
        stylus = false
        pressureInput = StylusPressure.DISABLED
        brush = null
        erasing = null
        eraserMotion = null
        palmStroke = null
        delta = Affine.IDENTITY
        lasso.clear()
        selectionMembership = SelectionMembership.REPLACE
        lassoEraseStart = null
        renderer.ink.endLive()
        board.parent?.requestDisallowInterceptTouchEvent(false)
    }

    fun touch(event: MotionEvent): Boolean {
        val index = event.actionIndex
        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN -> begin(event, index)
            MotionEvent.ACTION_POINTER_DOWN -> additionalPointer(event, index)
            MotionEvent.ACTION_MOVE -> {
                if (secondary >= 0) pinchMove(event)
                else {
                    val id = event.findPointerIndex(primary)
                    if (id >= 0) for (i in 0..event.historySize) move(event, id, i)
                }
            }
            MotionEvent.ACTION_UP, MotionEvent.ACTION_POINTER_UP -> {
                val pointer = event.getPointerId(index)
                if (pointer != primary && pointer != secondary) return true
                if (Build.VERSION.SDK_INT >= 33 && event.flags and MotionEvent.FLAG_CANCELED != 0) abortGesture()
                else {
                    if (secondary >= 0) pinchMove(event) else move(event, index, event.historySize)
                    finish(event, index)
                }
            }
            MotionEvent.ACTION_CANCEL -> abortGesture()
            else -> return false
        }
        board.postInvalidateOnAnimation()
        return true
    }

    private fun MotionEvent.position(i: Int) = Vec(getX(i), getY(i))

    private fun additionalPointer(event: MotionEvent, index: Int) {
        if (mode == Mode.ADVANCED) return
        val incomingPen = event.pen(index)
        if (mode == Mode.ERASE_LASSO && (stylus || incomingPen)) {
            abortGesture()
            return
        }
        if (incomingPen) {
            if (!stylus && board.palmOptions.penPriority && primary >= 0) {
                abortGesture()
                begin(event, index)
            }
            return
        }
        if (stylus || primary < 0 || mode == Mode.CONTACT_REJECTED) return
        if (palmStroke != null) {
            abortGesture()
            return
        }
        val options = board.palmOptions
        val calibration = options.calibration
        if (options.mode != BoardPalmMode.OFF && calibration != null &&
            calibration.isPalm(contactAt(event, board, index, event.historySize))) return
        if (secondary < 0) pinchStart(event, index)
    }

    private fun begin(event: MotionEvent, index: Int) {
        val displayed = visibleSelection?.takeIf { it.ids == editor.selection && it.transform == screen }?.outline
        visibleSelection = null
        board.beginInkGesture()
        reset()
        laser.clear()
        releasedAt = null
        board.requestFocus()
        board.parent?.requestDisallowInterceptTouchEvent(true)
        primary = event.getPointerId(index)
        stylus = event.pen(index)
        pressureInput = event.stylusPressure(stylus && board.useHardwarePressure)
        captureTilt = stylus && board.usePenTilt
        val mouse = event.getToolType(index) == MotionEvent.TOOL_TYPE_MOUSE
        origin = event.position(index)
        from = screen.inverse()(origin)
        last = from
        startedAt = event.eventTime
        startView = editor.page.view
        if (!stylus && startPalm(event, index)) return
        board.advancedSelection?.let { advanced ->
            if (advanced.begin(origin, screen, dp)) {
                mode = Mode.ADVANCED
                board.refreshAdvancedSelection()
            }
            return
        }
        val temporaryEraser = event.getToolType(index) == MotionEvent.TOOL_TYPE_ERASER ||
            stylus && event.buttonState and MotionEvent.BUTTON_STYLUS_PRIMARY != 0
        tool = when {
            temporaryEraser -> InkTool.ERASER
            mouse && event.buttonState and MotionEvent.BUTTON_SECONDARY != 0 -> InkTool.HAND
            !mouse && !stylus && !board.fingerDraw && !board.tool.isShape &&
                board.tool !in listOf(InkTool.SELECT, InkTool.LASSO) -> InkTool.HAND
            else -> board.tool
        }
        if (tool != InkTool.PEN) shapeHold.clear(forgetInk = true)
        when (tool) {
            InkTool.PEN, InkTool.PENCIL, InkTool.INK_WASH, InkTool.HIGHLIGHTER -> Unit
            else -> board.smartPreview.clear()
        }
        if (shapeDraft?.tool != tool || shapeDraft?.page !== editor.page) shapeDraft = null
        style = board.style(tool)
        when (tool) {
            InkTool.HAND -> mode = Mode.PAN
            InkTool.SELECT, InkTool.LASSO -> selectStart(displayed, event.metaState)
            InkTool.LASER -> {
                mode = Mode.LASER
                laser += from
            }
            InkTool.ERASER -> {
                if (board.eraseLasso && !temporaryEraser) {
                    if (!from.valid()) return
                    mode = Mode.ERASE_LASSO
                    lassoEraseStart = LassoEraseStart(editor.page, screen)
                    lasso += from
                    board.onDrawingStarted?.invoke()
                } else {
                    mode = Mode.ERASE
                    if (board.speedEraser && !temporaryEraser && !board.eraseWholeStroke) {
                        eraserMotion = AreaEraserMotion(board.eraserWidth * .5f, dp, origin, startedAt)
                    }
                    board.onDrawingStarted?.invoke()
                    erase(from)
                }
            }
            else -> {
                board.onDrawingStarted?.invoke()
                if (tool.isShape) mode = Mode.SHAPE else {
                    mode = Mode.PEN
                    brush = BrushDynamics(style).also { it.add(packet(event, index, event.historySize, from)) }
                    if (tool == InkTool.PEN) shapeHold.start(from, startedAt, style)
                }
            }
        }
    }

    private fun startPalm(event: MotionEvent, index: Int): Boolean {
        val options = board.palmOptions
        val calibration = options.calibration ?: return false
        if (options.mode == BoardPalmMode.OFF || !calibration.isPalm(contactAt(event, board, index, event.historySize))) return false
        val writing = when (board.tool) {
            InkTool.PEN, InkTool.PENCIL, InkTool.HIGHLIGHTER, InkTool.INK_WASH -> true
            else -> false
        }
        if (options.mode == BoardPalmMode.CALIBRATED_ERASE && writing) {
            palmStroke = PalmStroke(editor.page, screen, calibration, PalmEraseCandidate(calibration, origin, startedAt, dp))
            mode = Mode.PALM_CANDIDATE
        } else mode = Mode.CONTACT_REJECTED
        return true
    }

    private val selectTolerance get() = 8f * dp / screen.scale

    private fun selectStart(displayed: FrameOutline?, metaState: Int) {
        val modifiers = KeyEvent.normalizeMetaState(metaState)
        selectionMembership = when {
            modifiers and KeyEvent.META_CTRL_ON != 0 -> SelectionMembership.TOGGLE
            modifiers and KeyEvent.META_SHIFT_ON != 0 -> SelectionMembership.ADD
            board.multiSelect -> SelectionMembership.TOGGLE
            else -> SelectionMembership.REPLACE
        }
        if (selectionMembership == SelectionMembership.REPLACE) {
            val box = selectionArea
            if (box != null && (displayed != null && startDrag(displayed, box) || startDrag(box, box))) return
            if (tool == InkTool.SELECT && editor.selectPoint(from, selectTolerance, clearOnMiss = false)) {
                mode = Mode.MOVE
                return
            }
        }
        mode = if (tool == InkTool.LASSO) Mode.LASSO else Mode.BOX
        lasso += from
    }

    private fun startDrag(displayed: FrameOutline, model: FrameOutline): Boolean {
        val inverse = screen.inverse()
        fun matchHandle(visible: Vec, committed: Vec) {
            dragOffset = inverse(committed) - inverse(visible)
            from += dragOffset
        }
        val rotation = displayed.rotation
        if (origin.distance(rotation) <= 15f * dp) {
            pivot = inverse(model.center)
            matchHandle(rotation, model.rotation)
            mode = Mode.ROTATE
            return true
        }
        val hit = Handle.entries.filter(displayed::visible).minBy { displayed.position(it).distance(origin) }
        val position = displayed.position(hit)
        if (origin.distance(position) <= minOf(15f * dp, position.distance(displayed.center) * .65f)) {
            pivot = inverse(model.opposite(hit))
            matchHandle(position, model.position(hit))
            resizeHandle = hit
            resizeSpace = editor.selectionFrame?.transform ?: Affine.IDENTITY
            mode = Mode.SCALE
            return true
        }
        if (origin !in displayed || editor.singleSelectionIsCovered(from, selectTolerance)) return false
        mode = Mode.MOVE
        return true
    }

    private fun packet(event: MotionEvent, index: Int, history: Int, position: Vec) =
        event.inkSample(index, history, position, stylus, startedAt, pressureInput, captureTilt)

    private fun move(event: MotionEvent, index: Int, history: Int) {
        val pixel = if (history == event.historySize) event.position(index) else
            Vec(event.getHistoricalX(index, history), event.getHistoricalY(index, history))
        val point = screen.inverse()(pixel)
        if (!point.valid()) return
        val distance = point.distance(last) * screen.scale
        when (mode) {
            Mode.PEN -> {
                val active = brush ?: return
                if (tool == InkTool.PEN && shapeHold.move(point,
                        if (history == event.historySize) event.eventTime else event.getHistoricalEventTime(history))) {
                    last = point
                    return
                }
                val packet = packet(event, index, history, point)
                if (distance > .15f || (packet.hasPressure && event.actionMasked == MotionEvent.ACTION_MOVE &&
                    abs(active.lastInputPressure - packet.pressure) > .025f)) active.add(packet)
                else return
            }
            Mode.ERASE -> {
                eraserMotion?.update(pixel, if (history == event.historySize) event.eventTime
                    else event.getHistoricalEventTime(history))
                if (distance > .01f) erase(point)
            }
            Mode.PALM_CANDIDATE, Mode.PALM_ERASE -> if (!movePalm(event, index, history, pixel, point)) return
            Mode.PAN -> editor.setView(startView.then(Affine.translate((pixel - origin) * (1f / board.fit.scale))))
            Mode.MOVE -> if (pixel.distance(origin) > 2f * dp) delta = Affine.translate(point - from)
            Mode.SCALE -> {
                val local = resizeSpace.inverse()
                val adjusted = local(point + dragOffset)
                val start = local(from)
                val anchor = local(pivot)
                fun ratio(start: Float, end: Float) = if (abs(start) < .01f) 1f else (end / start).coerceIn(.05f, 20f)
                val handle = checkNotNull(resizeHandle)
                val transform = when {
                    handle.x == .5f -> Affine(d = ratio(start.y - anchor.y, adjusted.y - anchor.y))
                    handle.y == .5f -> Affine(a = ratio(start.x - anchor.x, adjusted.x - anchor.x))
                    else -> Affine.scale((adjusted.distance(anchor) / max(.01f, start.distance(anchor))).coerceIn(.05f, 20f))
                }
                delta = local.then(Affine.about(anchor, transform)).then(resizeSpace)
            }
            Mode.ROTATE -> delta = Affine.about(pivot, Affine.rotate(angle(point + dragOffset - pivot) - angle(from - pivot)))
            Mode.ADVANCED -> board.advancedSelection?.let { advanced ->
                val snap = KeyEvent.normalizeMetaState(event.metaState) and KeyEvent.META_SHIFT_ON != 0
                advanced.move(pixel, screen, dp, snap)
                board.refreshAdvancedSelection()
            }
            Mode.LASSO, Mode.ERASE_LASSO -> {
                val spacing = if (mode == Mode.ERASE_LASSO) 2f else 3f
                if (distance <= spacing * dp) return
                appendLasso(point)
            }
            Mode.LASER -> {
                if (laser.size >= 42) laser.removeAt(0)
                laser += point
            }
            else -> Unit
        }
        last = point
    }

    private fun appendLasso(point: Vec) {
        if (lasso.size >= 400) {
            val reduced = lasso.filterIndexed { index, _ -> index % 2 == 0 }
            lasso.clear()
            lasso.addAll(reduced)
        }
        lasso += point
    }

    private fun movePalm(event: MotionEvent, index: Int, history: Int, pixel: Vec, point: Vec): Boolean {
        if (event.actionMasked != MotionEvent.ACTION_MOVE) return false
        val stroke = palmStroke ?: return false
        val contact = contactAt(event, board, index, history)
        if (stroke.page !== editor.page || stroke.screen != screen || !stroke.calibration.isPalm(contact)) {
            erasing = null
            palmStroke = null
            mode = Mode.CONTACT_REJECTED
            return false
        }
        if (mode == Mode.PALM_CANDIDATE) {
            val time = if (history == event.historySize) event.eventTime else event.getHistoricalEventTime(history)
            if (!stroke.candidate.confirm(contact, pixel, time)) return false
            stroke.radius = ((contact?.size ?: return false) * .4f).coerceIn(5f, 100f)
            last = point
            mode = Mode.PALM_ERASE
            board.onDrawingStarted?.invoke()
        }
        erase(point)
        return true
    }

    private fun erase(point: Vec) {
        val radius = eraserRadiusPx / screen.scale
        erasing = editor.erase(erasing ?: editor.page, EraserSweep(last, point, radius),
            mode != Mode.PALM_ERASE && board.eraseWholeStroke)
    }

    private fun pinchStart(event: MotionEvent, index: Int) {
        val first = event.findPointerIndex(primary)
        if (first < 0) return
        board.smartPreview.clear()
        secondary = event.getPointerId(index)
        shapeHold.clear(forgetInk = true)
        brush = null
        erasing = null
        eraserMotion = null
        laser.clear()
        lasso.clear()
        lassoEraseStart = null
        delta = Affine.IDENTITY
        val a = event.position(first)
        val b = event.position(index)
        origin = (a + b) * .5f
        pinchSpan = b - a
        val prefs = board.context.getSharedPreferences("workspace", 0)
        pinchZoom = prefs.getBoolean("gesture.twoFingerZoom", true)
        pinchTranslate = prefs.getBoolean("gesture.twoFingerTranslate", true)
        pinchRotate = prefs.getBoolean("gesture.twoFingerRotateSelection", true)
        startView = editor.page.view
        mode = if (selectionArea?.contains(origin) == true) Mode.RESIZE else Mode.PINCH
        if (mode == Mode.PINCH) {
            val option = BoardTransformCenter.from(prefs.getInt("gesture.matrixTransformCenterPoint", 0))
            val canvas = Vec(board.width * .5f, board.height * .5f)
            val content = if (option == BoardTransformCenter.CONTENT)
                editor.page.elements.asSequence().map { it.bounds }.reduceOrNull(Box::union)?.let { screen(it.center) }
                else null
            val pivot = option.resolve(canvas, origin, content, board.width > 0 && board.height > 0)
            canvasPinch = BoardPinch(startView, board.fit, pivot, origin, pinchSpan, 2f * dp, pinchZoom,
                pinchTranslate, prefs.getBoolean("gesture.twoFingerRotate", false))
        }
    }

    private fun angle(span: Vec) = atan2(span.y, span.x)

    private fun pinchMove(event: MotionEvent) {
        val i = event.findPointerIndex(primary)
        val j = event.findPointerIndex(secondary)
        if (i < 0 || j < 0) return
        val a = event.position(i)
        val b = event.position(j)
        if (mode == Mode.RESIZE) {
            val center = if (pinchTranslate) (a + b) * .5f else origin
            val scale = if (pinchZoom) a.distance(b) / max(2f * dp, pinchSpan.length()) else 1f
            val rotation = if (pinchRotate) angle(b - a) - angle(pinchSpan) else 0f
            val movement = Affine.translate(origin * -1f).then(Affine.scale(scale.coerceIn(.05f, 20f)))
                .then(Affine.rotate(rotation)).then(Affine.translate(center))
            delta = screen.then(movement).then(screen.inverse())
        } else {
            canvasPinch?.let { editor.setView(it.transform(a, b)) }
        }
    }

    private fun finish(event: MotionEvent, index: Int) {
        val tapSlop = 4f * dp
        val tracedLasso = mode == Mode.LASSO && lasso.any { screen(it).distance(origin) > tapSlop }
        val suppressed = mode == Mode.PALM_CANDIDATE || mode == Mode.PALM_ERASE || mode == Mode.CONTACT_REJECTED
        val tap = secondary < 0 && !suppressed && mode != Mode.ERASE_LASSO && !tracedLasso && !shapeHold.held &&
            origin.distance(event.position(index)) <= tapSlop
        var shapeCommitted = false
        when (mode) {
            Mode.PEN -> brush?.let {
                it.complete()
                val stroke = Stroke(it.samples.toList(), style)
                if (tool == InkTool.PEN) shapeHold.finish(stroke, event.eventTime) else board.commitInk(stroke)
            }
            Mode.SHAPE -> if (!tap) {
                val draft = shapeDraft
                val paths = currentShape(draft)
                if (paths.isNotEmpty()) {
                    if (tool.needsSecondDrag && draft == null) shapeDraft = ShapeDraft(tool, from, last, editor.page)
                    else {
                        shapeDraft = null
                        val source = if (paths.size > 1) compoundShapeSource(tool) else null
                        shapeCommitted = editor.append(paths.map {
                            Stroke(shapeSamples(it, style.width), style, shape = true, source = source)
                        })
                    }
                }
            }
            Mode.ERASE -> erasing?.let(editor::commitErase)
            Mode.PALM_ERASE -> palmStroke?.takeIf { it.page === editor.page && it.screen == screen }?.let {
                erasing?.let(editor::commitErase)
            }
            Mode.ERASE_LASSO -> finishLassoErase(event.position(index))
            Mode.LASSO, Mode.BOX -> if (tap) {
                val hit = editor.selectPoint(from, selectTolerance, membership = selectionMembership)
                if (!hit) board.exitMultiSelect()
            } else finishRegionSelection(screen.inverse()(event.position(index)).takeIf(Vec::valid) ?: last)
            Mode.MOVE, Mode.SCALE, Mode.ROTATE, Mode.RESIZE -> {
                if (mode == Mode.MOVE && tap && delta == Affine.IDENTITY) activateSelectedObject(event.eventTime)
                else editor.transformSelection(delta)
            }
            Mode.ADVANCED -> {
                board.advancedSelection?.end(cancel = false)
                board.refreshAdvancedSelection()
            }
            Mode.LASER -> releasedAt = SystemClock.uptimeMillis()
            else -> Unit
        }
        reset()
        board.finishInkGesture()
        if (shapeCommitted) board.finishShape()
        if (tap) board.performClick()
    }

    private fun finishRegionSelection(endpoint: Vec) {
        val points = if (mode == Mode.BOX) Box.between(from, endpoint).corners() else lasso + endpoint
        val view = screen.then(Affine.scale(1f / dp))
        val region = BoardSelectionRegion(points.map(view::invoke), view)
        if (!region.valid) return
        val full = board.requireFullRegionSelection
        editor.selectRegion(full, additive = selectionMembership != SelectionMembership.REPLACE) {
            region.matches(it, full, renderer.ink)
        }
    }

    private fun finishLassoErase(pixel: Vec) {
        val start = lassoEraseStart ?: return
        if (start.page !== editor.page || start.screen != screen) return
        val end = start.screen.inverse()(pixel)
        if (end.valid() && end != lasso.lastOrNull()) appendLasso(end)
        val toDip = start.screen.then(Affine.scale(1f / dp))
        val region = BoardSelectionRegion(lasso.map(toDip::invoke), toDip)
        // Remove the temporary outline before the deletion can notify the renderer.
        lasso.clear()
        if (region.valid) editor.eraseRegion { region.matches(it, full = false, renderer.ink) }
    }

    private fun currentShape(draft: ShapeDraft?): List<List<Vec>> {
        if (draft == null) return shapePaths(tool, from, last, style.width, polygonSides = board.polygonSides)
        val end = when {
            tool.isHyperbola -> last
            tool == InkTool.SQUARE_PYRAMID -> last - Box.between(draft.start, draft.end).center
            else -> last - from
        }
        return shapePaths(tool, draft.start, draft.end, style.width, end)
    }

    private fun activateSelectedObject(time: Long) {
        val chart = board.selectedLabChart
        val edit = board.onEditLabChart
        if (chart != null && edit != null && from in chart.bounds) {
            val prior = labTap
            if (prior?.objectId == chart.id && time - prior.time in 0L..ViewConfiguration.getDoubleTapTimeout().toLong() &&
                origin.distance(prior.origin) <= ViewConfiguration.get(board.context).scaledDoubleTapSlop) {
                labTap = null
                edit(chart)
            } else labTap = LabTap(chart.id, time, origin)
            return
        }
        labTap = null
        val item = editor.page.elements.singleOrNull { it.id in editor.selection } as? BoardObject ?: return
        if (item.kind == ObjectKind.VIDEO && item.data != null && item.bounds.center.distance(from) <=
            minOf(item.bounds.width, item.bounds.height) * .2f) {
            board.onVideoRequested?.invoke(item.data.copyOf(), item.contentType)
        }
    }

    fun draw(canvas: Canvas) {
        val preview = board.smartPreview.frame()
        val advanced = board.advancedSelection
        val visibleDelta = advanced?.transform?.matrix ?: delta
        renderer.draw(canvas, erasing ?: shapeHold.previewPage ?: editor.page, screen, selected = editor.selection, delta = visibleDelta,
            preview = preview, showSelectionTint = board.multiSelect)
        val depth = canvas.save()
        canvas.concat(screen.androidMatrix())
        val draft = shapeDraft?.takeIf { it.page === editor.page }
        if (mode == Mode.PEN) {
            if (shapeHold.previewPage != null) shapeHold.draw(canvas, renderer.ink)
            else brush?.let { renderer.ink.drawLive(canvas, it) }
        }
        val liveShape = if (mode == Mode.SHAPE) currentShape(draft) else emptyList()
        if (liveShape.isNotEmpty()) {
            for (path in liveShape) renderer.ink.drawPreview(canvas, style, shapeSamples(path, style.width))
        } else if (draft != null) {
            val currentStyle = board.style(draft.tool)
            for (path in shapePaths(draft.tool, draft.start, draft.end, currentStyle.width))
                renderer.ink.drawPreview(canvas, currentStyle, shapeSamples(path, currentStyle.width))
        }
        canvas.restoreToCount(depth)
        drawLaser(canvas)
        drawSelection(canvas, preview, advanced, visibleDelta)
        if (mode == Mode.ERASE || mode == Mode.PALM_ERASE) {
            val p = screen(last)
            val r = eraserRadiusPx
            paint.color = 0x66ffffff
            paint.style = Paint.Style.FILL
            canvas.drawCircle(p.x, p.y, r, paint)
            paint.style = Paint.Style.STROKE
            paint.strokeWidth = 1.5f * dp
            paint.color = 0xff236ed5.toInt()
            canvas.drawCircle(p.x, p.y, r, paint)
        }
    }

    private fun drawSelection(canvas: Canvas, preview: SmartScriptPreview.Frame?, advanced: BoardAdvancedSelection?,
                              visibleDelta: Affine) {
        val wasMorphed = visibleSelection != null
        visibleSelection = null
        if (mode == Mode.LASSO || mode == Mode.BOX || mode == Mode.ERASE_LASSO) {
            val values = if (mode == Mode.BOX) Box.between(from, last).corners() else lasso
            if (values.isEmpty()) return
            val path = Path()
            path.fillType = Path.FillType.EVEN_ODD
            for ((i, point) in values.withIndex()) {
                val p = screen(point)
                if (i == 0) path.moveTo(p.x, p.y) else path.lineTo(p.x, p.y)
            }
            path.close()
            paint.style = Paint.Style.FILL
            paint.color = if (mode == Mode.ERASE_LASSO) 0x22c93c45 else 0x222563eb
            canvas.drawPath(path, paint)
            paint.style = Paint.Style.STROKE
            paint.color = if (mode == Mode.ERASE_LASSO) 0xffc93c45.toInt() else 0xff2563eb.toInt()
            paint.strokeWidth = 1.5f * dp
            paint.pathEffect = DashPathEffect(floatArrayOf(5f * dp, 4f * dp), 0f)
            canvas.drawPath(path, paint)
            paint.pathEffect = null
            if (!board.multiSelect || mode == Mode.ERASE_LASSO) return
        }
        val morph = preview?.selectionBounds?.invoke(editor.page.elements, editor.selection)
        val selected = morph?.let { ObjectFrame(it, Affine.IDENTITY) } ?: editor.selectionFrame ?: return
        val outline = FrameOutline(selected.bounds, selected.transform.then(visibleDelta).then(screen), dp)
        if (morph != null) visibleSelection = VisibleSelection(editor.selection, screen, outline)
        if (wasMorphed || morph != null) board.onSelectionVisualChanged?.invoke()
        val handle = outline.rotation
        paint.style = Paint.Style.STROKE
        paint.strokeWidth = 1.5f * dp
        paint.color = 0xff2563eb.toInt()
        val corners = outline.corners
        val border = Path().apply {
            moveTo(corners[0].x, corners[0].y)
            for (corner in corners.drop(1)) lineTo(corner.x, corner.y)
            close()
        }
        canvas.drawPath(border, paint)
        if (advanced != null) {
            drawAdvancedGuides(canvas, advanced)
            return
        }
        if (board.multiSelect) return
        val top = outline.position(Handle.TOP)
        canvas.drawLine(top.x, top.y, handle.x, handle.y, paint)
        for (p in Handle.entries.filter(outline::visible).map(outline::position) + handle) {
            paint.color = Color.WHITE
            paint.style = Paint.Style.FILL
            canvas.drawCircle(p.x, p.y, 5.5f * dp, paint)
            paint.color = 0xff2563eb.toInt()
            paint.style = Paint.Style.STROKE
            canvas.drawCircle(p.x, p.y, 5.5f * dp, paint)
        }
    }

    private fun advancedHandles(advanced: BoardAdvancedSelection) = listOfNotNull(
        advanced.transform.first?.let(screen::invoke), advanced.transform.second?.let(screen::invoke),
        advanced.rotationHandle(screen, dp),
    )

    private fun drawAdvancedGuides(canvas: Canvas, advanced: BoardAdvancedSelection) {
        val points = advancedHandles(advanced)
        val pivot = points.firstOrNull() ?: return
        val reference = points.getOrNull(1)
        paint.color = 0xff2563eb.toInt()
        paint.style = Paint.Style.STROKE
        paint.strokeWidth = 1.5f * dp
        if (reference != null) {
            paint.pathEffect = DashPathEffect(floatArrayOf(5f * dp, 4f * dp), 0f)
            val span = reference - pivot
            val length = span.length()
            if (advanced.transform.mode == AdvancedSelectionMode.AXIS_REFLECTION && length > .1f) {
                val reach = span * ((canvas.width + canvas.height).toFloat() / length)
                canvas.drawLine(pivot.x - reach.x, pivot.y - reach.y, reference.x + reach.x, reference.y + reach.y, paint)
            } else canvas.drawLine(pivot.x, pivot.y, reference.x, reference.y, paint)
            paint.pathEffect = null
        }
        for ((index, point) in points.withIndex()) {
            val radius = if (index == 0) 7f * dp else 6f * dp
            paint.style = Paint.Style.FILL
            paint.color = Color.WHITE
            canvas.drawCircle(point.x, point.y, radius, paint)
            paint.style = Paint.Style.STROKE
            paint.color = 0xff2563eb.toInt()
            canvas.drawCircle(point.x, point.y, radius, paint)
        }
    }

    private fun drawLaser(canvas: Canvas) {
        if (laser.isEmpty()) return
        val fade = releasedAt?.let { 1 - (SystemClock.uptimeMillis() - it) / 650f } ?: 1f
        if (fade <= 0f) {
            laser.clear()
            releasedAt = null
            return
        }
        paint.color = 0xffff382a.toInt()
        paint.strokeCap = Paint.Cap.ROUND
        for (i in 1 until laser.size) {
            val a = screen(laser[i - 1])
            val b = screen(laser[i])
            paint.alpha = (180 * fade * i / laser.size).toInt()
            paint.strokeWidth = (1f + i * 4f / laser.size) * dp
            canvas.drawLine(a.x, a.y, b.x, b.y, paint)
        }
        val tip = screen(laser.last())
        paint.style = Paint.Style.FILL
        paint.alpha = (fade * 55).toInt()
        canvas.drawCircle(tip.x, tip.y, 13f * dp, paint)
        paint.alpha = (fade * 255).toInt()
        canvas.drawCircle(tip.x, tip.y, 5f * dp, paint)
        paint.alpha = 255
        if (releasedAt != null) board.postInvalidateOnAnimation()
    }
}
