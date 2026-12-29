package hehs.inkcanvas.qiqi

import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.os.Build
import android.view.GestureDetector
import android.view.MotionEvent
import android.view.ScaleGestureDetector
import android.view.View
import android.view.ViewGroup
import android.widget.LinearLayout
import android.widget.HorizontalScrollView
import android.widget.TextView
import hehs.inkcanvas.qiqi.board.BrushDynamics
import hehs.inkcanvas.qiqi.board.EraserSweep
import hehs.inkcanvas.qiqi.board.InkPainter
import hehs.inkcanvas.qiqi.board.InkStyle
import hehs.inkcanvas.qiqi.board.InkTaper
import hehs.inkcanvas.qiqi.board.InkTool
import hehs.inkcanvas.qiqi.board.InkWritingOptions
import hehs.inkcanvas.qiqi.board.MAX_POINTS
import hehs.inkcanvas.qiqi.board.Stroke
import hehs.inkcanvas.qiqi.board.Vec
import hehs.inkcanvas.qiqi.board.inkSample
import hehs.inkcanvas.qiqi.board.StylusPressure
import hehs.inkcanvas.qiqi.board.stylusPressure
import hehs.inkcanvas.qiqi.board.pen
import hehs.inkcanvas.qiqi.features.PagePreview
import kotlin.math.abs
import kotlin.math.roundToInt

/** A pen can arrive after a palm contact. End any pending tap and scale before drawing. */
internal fun MotionEvent.cancelReadingGesture(taps: GestureDetector?, pinch: ScaleGestureDetector) {
    val cancel = MotionEvent.obtainNoHistory(this)
    try {
        cancel.action = MotionEvent.ACTION_CANCEL
        taps?.onTouchEvent(cancel)
        pinch.onTouchEvent(cancel)
    } finally {
        cancel.recycle()
    }
}

/** Shared PDF, slide and document overlay. A page change never commits an in-flight gesture. */
internal class PageInkSession(
    private val host: FeatureHost, private val preview: PagePreview,
    private val store: PageInkStore = PageInkStore.device(host.activity)
) : AutoCloseable {
    var recovery = PageInkRecovery(host, store)
        private set
    val awaitingDecision get() = settings != null || recovery.awaitingDecision
    var onDialogClosed: (() -> Unit)? = null
    private val ui get() = host.ui
    private val painter = InkPainter()
    private val journal = PageInkJournal()
    private val controls = ui.row()
    val toolbar: View = HorizontalScrollView(host.activity).apply {
        isFillViewport = true
        visibility = View.GONE
        layoutDirection = ui.strings.direction
        addView(controls)
    }
    private var settings: InkSheet? = null
    private var settingsLayout: BoardLayout? = null
    private val menus get() = (host as? MainActivity)?.menus
    private var page = -1
    private var tool = InkTool.PEN
    private val tools = PageInkTools(host.activity)
    private val fingerDraw get() = tools.fingerDraw ?: host.board.fingerDraw
    private val marker get() = tool == InkTool.HIGHLIGHTER
    private val color get() = if (marker) tools.markerColor else tools.penColor
    private val penTaper get() = tools.penTaper ?: host.board.penTaper
    private val ellipticalNib get() = tools.ellipticalNib ?: host.board.ellipticalNib
    private val cursor = Paint(Paint.ANTI_ALIAS_FLAG).apply { style = Paint.Style.STROKE }
    private var unitsPerDp = 1f
    private val radius get() = tools.eraserWidth * unitsPerDp / 2f
    private var brush: BrushDynamics? = null
    private var erasing: MutableMap<Int, List<Stroke>>? = null
    private var reading: PdfReadingLayout? = null
    private var surface: View = preview
    private val historyPage: Int? get() = if (reading == null) page else null
    private var pointer = -1
    private data class PenFrame(val left: Float, val top: Float, val width: Float, val height: Float, val window: BoardLayout) {
        fun matches(x: Float, y: Float, w: Float, h: Float) =
            abs(left - x) <= .01f && abs(top - y) <= .01f && abs(width - w) <= .01f && abs(height - h) <= .01f
    }
    private var penFrame: PenFrame? = null
    private var stylus = false
    private var pressureInput = StylusPressure.DISABLED
    private var captureTilt = false
    private var blockPalm = false
    val stylusActive get() = pointer >= 0 && stylus
    private var start = 0L
    private var last: Vec? = null
    private var clipped = false
    var onChanged: (() -> Unit)? = null
    var active = false
        private set
    val dirty get() = journal.dirty

    init {
        preview.ink = this
        recovery.onDecision = { onDialogClosed?.invoke() }
    }

    /** Call only after a confirmed replacement has a usable first page. */
    fun replaceDocument() {
        if (dirty) recovery.clear()
        recovery.close()
        recovery = PageInkRecovery(host, store).apply { onDecision = { onDialogClosed?.invoke() } }
        reset()
    }

    fun reset(initial: Map<Int, List<Stroke>> = emptyMap()) {
        cancel()
        page = -1
        active = false
        painter.clear()
        journal.reset(initial)
        sync()
    }

    fun toggle() {
        cancel()
        active = !active
        sync()
    }

    fun showPage(index: Int) {
        require(index >= 0)
        cancel()
        page = index
        // The continuous reader shares a single undo/redo history across its pages.
        // Scrolling through them only changes the surface and the target for the next stroke.
        if (reading == null) sync(notify = false)
    }

    fun useSurface(view: View, layout: PdfReadingLayout?) {
        cancel()
        val historyChanged = (reading == null) != (layout == null)
        surface = view
        reading = layout
        if (historyChanged) sync(notify = false)
    }

    /** Keep six tools beside navigation on a wide, low split screen to leave the page readable. */
    fun placeTools(header: LinearLayout, before: View, panel: LinearLayout, fallbackIndex: Int, inline: Boolean) {
        val parent = if (inline) header else panel
        if (toolbar.parent === parent) return
        (toolbar.parent as? ViewGroup)?.removeView(toolbar)
        val index = if (inline) header.indexOfChild(before) else fallbackIndex
        val width = if (inline) host.activity.dp(6 * MobileSizing.TOOL) else ViewGroup.LayoutParams.MATCH_PARENT
        parent.addView(toolbar, index, LinearLayout.LayoutParams(width, ViewGroup.LayoutParams.WRAP_CONTENT))
    }

    fun layoutChanged() {
        if (penFrame?.window?.let { it != host.layout } == true) {
            cancel()
            blockPalm = true
        }
        sync(notify = false)
        if (settings != null && settingsLayout != host.layout) options()
        recovery.layoutChanged()
    }

    fun snapshot() = journal.snapshot()
    fun changedPages() = journal.changedPages()
    fun markSaved() {
        journal.markSaved()
        recovery.clear()
        sync()
    }

    fun offerRecovery(cancel: () -> Unit, navigate: (Int) -> Unit) {
        recovery.offer({ changes ->
            if (!journal.change(changes)) return@offer false
            active = true
            sync()
            if (page !in changes) navigate(changes.keys.min())
            true
        }, cancel)
    }
    fun undo() { if (page >= 0) { cancel(); publish(journal.undo(historyPage)) } }
    fun redo() { if (page >= 0) { cancel(); publish(journal.redo(historyPage)) } }

    private fun publish(success: Boolean) {
        if (!success) host.message(host.str("mobile.tooLarge"))
        else recovery.changed(if (journal.dirty) journal.snapshot() else null)
        sync()
    }

    private fun sync(notify: Boolean = true) {
        toolbar.visibility = if (active && page >= 0) View.VISIBLE else View.GONE
        surface.invalidate()
        if (active && page >= 0) {
            controls.removeAllViews()
            val captions = host.activity.toolbarLabelsEnabled && !host.layout.shortReader &&
                host.activity.resources.configuration.fontScale < 1.35f
            val side = host.activity.dp(MobileSizing.TOOL)
            val height = host.activity.dp(if (captions) 58 else 48)
            fun add(button: View) = controls.addView(button, side, height)
            fun control(key: String, glyph: String, selected: Boolean = false, enabled: Boolean = true,
                        action: () -> Unit) = ui.action(host.str(key), glyph, stacked = captions, caption = captions,
                selected = selected, enabled = enabled, action = action).apply {
                if (captions) (getChildAt(childCount - 1) as? TextView)?.maxLines = 2
            }
            fun select(value: InkTool, label: String, icon: String) {
                val action = control(label, icon, selected = tool == value) {
                    if (tool == value) options() else { cancel(); tool = value; sync() }
                }
                if (value == InkTool.ERASER) {
                    val mode = host.str(if (tools.wholeStroke) "controls.eraserPalette.wholeStroke" else "controls.eraserPalette.area")
                    action.tooltipText = host.str(label) + " · " + mode
                    if (Build.VERSION.SDK_INT >= 30) action.stateDescription = mode
                }
                add(action)
            }
            select(InkTool.PEN, "board.dock.pen", "Pen")
            select(InkTool.HIGHLIGHTER, "controls.boardPenPalette.highlighter", "Highlight")
            select(InkTool.ERASER, "board.toolbar.eraser", "Eraser")
            val capacity = host.layout.readerCapacity
            val quickMenus = menus
            val wide = host.layout.tablet && capacity >= 12 && host.layout.readerHeight >= 352 && quickMenus != null
            if (capacity < 6) {
                // A second tap on the active pen opens its palette and the complete history controls.
                val current = controls.getChildAt(when (tool) {
                    InkTool.HIGHLIGHTER -> 1
                    InkTool.ERASER -> 2
                    else -> 0
                })
                current.setOnLongClickListener { options(); true }
            } else if (tool == InkTool.ERASER) {
                // Use the same four slots as the pen colors. Undo, redo and the active tool
                // should stay under the same finger when changing tools.
                if (wide) {
                    fun mode(whole: Boolean, key: String) {
                        val glyph = if (whole) "EraserOverlayStroke" else "EraserOverlayCircle"
                        val choice = control(key, glyph, selected = tools.wholeStroke == whole) {
                            if (tools.wholeStroke != whole) {
                                cancel()
                                tools.wholeStroke = whole
                                tools.save()
                                sync()
                            }
                        }
                        controls.addView(choice, side * 2, height)
                    }
                    mode(true, "controls.eraserPalette.wholeStroke")
                    mode(false, "controls.eraserPalette.area")
                }
                add(control("controls.eraserPalette.diameter", "Settings", action = ::options))
            } else if (wide) {
                val colors = if (marker) quickMenus.highlighters else quickMenus.palette
                val quick = colors.take(4)
                for (choice in if (color in quick) quick else quick.take(3) + color) {
                    add(ui.swatch(choice, choice == color, 25, marker = marker) {
                        if (choice == color) options() else {
                            cancel()
                            if (marker) tools.markerColor = choice else tools.penColor = choice
                            tools.save()
                            sync()
                        }
                    })
                }
                add(control("controls.boardPenPalette.inkOptionsTitle", "Settings", action = ::options))
            } else {
                add(ui.swatch(color, false, 24, marker = marker, click = ::options).apply {
                    contentDescription = host.str("controls.boardPenPalette.inkOptionsTitle")
                })
            }
            val canUndo = journal.canUndo(historyPage)
            val canRedo = journal.canRedo(historyPage)
            if (capacity >= 5 || canUndo || !canRedo)
                add(control("board.toolbar.undo", "Undo", enabled = canUndo, action = ::undo))
            if (capacity >= 5 || !canUndo && canRedo)
                add(control("board.toolbar.redo", "Redo", enabled = canRedo, action = ::redo))
            // Low landscape windows move the six core controls into the navigation row.
            if (capacity >= 7 && host.layout.readerHeight >= 352)
                add(control("board.more.oneFingerPan", "Hand", selected = !fingerDraw) {
                    setFingerDraw(!fingerDraw)
                })
            if (captions) {
                val available = toolbar.layoutParams?.width?.takeIf { it > 0 } ?: host.activity.dp(host.layout.readerWidth)
                val slots = (0 until controls.childCount).sumOf { controls.getChildAt(it).layoutParams.width / side }
                val labelledSide = (available / slots).coerceIn(side, host.activity.dp(56))
                if (labelledSide > side) for (i in 0 until controls.childCount) {
                    val button = controls.getChildAt(i)
                    button.layoutParams = button.layoutParams.apply { width = width / side * labelledSide }
                }
            }
        }
        if (notify) onChanged?.invoke()
    }

    private fun setFingerDraw(enabled: Boolean) {
        cancel()
        tools.fingerDraw = enabled
        tools.save()
        sync()
    }

    private fun options() {
        val pinned = settings?.pinned == true
        settings?.dismiss()
        cancel()
        val title = host.str(if (tool == InkTool.ERASER) "board.toolbar.eraser" else "controls.boardPenPalette.inkOptionsTitle")
        val preview = if (tool == InkTool.ERASER) null else InkSamplePreview(host.activity, ui.dark, marker).apply {
            contentDescription = host.str("controls.penStrokePreview.name")
            background = ui.round(ui.card, 8)
            clipToOutline = true
            refresh(brushStyle())
        }
        settingsLayout = host.layout
        settings = InkSheet(ui, title, host.layout).apply {
            allowPin(pinned)
            mediaColumns({ toolOptions(preview) }, {
                if (preview != null && !marker) penAppearance(preview)
                touchOptions()
            })
            onClose = {
                tools.save()
                if (settings === this) {
                    settings = null
                    settingsLayout = null
                    onDialogClosed?.invoke()
                }
            }
            show()
        }
    }

    private fun InkSheet.toolOptions(preview: InkSamplePreview?) {
        if (tool == InkTool.ERASER) {
            fun mode(whole: Boolean, key: String, icon: String) =
                InkChoice(host.str(key), icon, tools.wholeStroke == whole) {
                    tools.wholeStroke = whole
                    dismiss()
                    sync()
                }
            choices(mode(true, "controls.eraserPalette.wholeStroke", "StrokeErase2"),
                mode(false, "controls.eraserPalette.area", "EraseTool"))
            eraserDiameterControls(ui, tools.eraserWidth, 4..200) { tools.eraserWidth = it }
        } else {
            checkNotNull(preview)
            add(preview)
            val width = if (marker) tools.markerWidth else tools.penWidth
            val label = if (marker) "controls.boardPenPalette.highlighterWidth" else "controls.boardPenPalette.penWidth"
            slider(host.str(label), width, 1..120) {
                if (marker) tools.markerWidth = it else tools.penWidth = it
                preview.refresh(brushStyle())
            }
            if (marker) {
                val opacity = tools.markerOpacity ?: (host.board.highlighterAlpha / 2.55f).roundToInt()
                slider(host.str("controls.boardPenPalette.highlighterOpacity"), opacity, 1..100, suffix = "%") {
                    tools.markerOpacity = it
                    preview.refresh(brushStyle())
                }
            } else {
                toggle(host.str("app.smartScript.readerTitle"), tools.smartScript) { tools.smartScript = it }
                text(host.str("app.smartScript.readerHint"))
            }
            val colors = if (marker) menus?.highlighters else menus?.palette
            val palette = (colors?.toList().orEmpty() + menus?.customColors().orEmpty() +
                listOf(color, host.board.inkColor)).distinct().toIntArray()
            swatches(palette, color, marker = marker) {
                if (marker) tools.markerColor = it else tools.penColor = it
                sync()
                if (pinned) options() else dismiss()
            }
        }
    }

    private fun InkSheet.penAppearance(preview: InkSamplePreview) {
        lateinit var nib: View
        strokeStyles(ui, penTaper) { taper ->
            tools.penTaper = taper
            tools.save()
            nib.visibility = if (taper == InkTaper.INK_WASH) View.GONE else View.VISIBLE
            preview.refresh(brushStyle())
        }
        nib = nibStyles(ui, ellipticalNib) { slanted ->
            tools.ellipticalNib = slanted
            tools.save()
            preview.refresh(brushStyle())
        }
        nib.visibility = if (penTaper == InkTaper.INK_WASH) View.GONE else View.VISIBLE
    }

    private fun brushStyle(): InkStyle {
        val board = host.board
        if (marker) {
            val alpha = tools.markerOpacity?.let { (it * 2.55f).roundToInt() } ?: board.highlighterAlpha
            return board.style(InkTool.HIGHLIGHTER).copy(color = color, width = tools.markerWidth.toFloat(), highlighterAlpha = alpha)
        }
        val taper = penTaper
        val base = board.style(if (taper == InkTaper.INK_WASH) InkTool.INK_WASH else InkTool.PEN)
        return base.copy(color = color, width = tools.penWidth.toFloat(), taper = taper,
            elliptical = taper != InkTaper.INK_WASH && ellipticalNib)
    }

    private fun InkSheet.touchOptions() {
        // Four-slot toolbars show undo until only redo is available. Offer both here
        // when redo would otherwise be hidden. Leave the space free on a clean page.
        if (host.layout.readerCapacity < 5 && journal.canUndo(historyPage) && journal.canRedo(historyPage))
            choices(InkChoice(host.str("board.toolbar.undo"), "Undo") { dismiss(); undo() },
                InkChoice(host.str("board.toolbar.redo"), "Redo") { dismiss(); redo() })
        section(host.str("app.shell.fingerMode"))
        choices(
            InkChoice(host.str("board.more.oneFingerPan"), "Move", !fingerDraw) { dismiss(); setFingerDraw(false) },
            InkChoice(host.str("controls.boardPenPalette.writingInk"), "PenPalette", fingerDraw) { dismiss(); setFingerDraw(true) }
        )
        if (tool == InkTool.ERASER && journal.strokes(page).isNotEmpty()) {
            val selectedPage = page
            choices(InkChoice(host.str("board.dock.clearPageInk"), "Delete", color = ui.danger) {
                dismiss()
                if (page == selectedPage) publish(journal.change(selectedPage, emptyList()))
            }, columns = 1)
        }
    }

    fun draw(canvas: Canvas, imageWidth: Int) {
        if (page < 0) return
        val context = canvas.save()
        val scale = imageWidth / INK_PAGE_WIDTH
        canvas.scale(scale, scale)
        drawPage(canvas, page)
        canvas.restoreToCount(context)
    }

    /** The caller clips and scales each page to its 1000-unit ink coordinates. */
    fun drawPage(canvas: Canvas, index: Int) {
        for (stroke in erasing?.get(index) ?: journal.strokes(index)) painter.draw(canvas, stroke)
        val draft = brush
        val eraser = last?.takeIf { erasing != null && !clipped }
        if (draft?.samples.isNullOrEmpty() && eraser == null) return
        val context = canvas.save()
        if (index != page) {
            val pages = checkNotNull(reading).pages
            val delta = pages[page].offsetFrom(pages[index])
            canvas.translate(delta.x, delta.y)
        }
        if (draft != null) painter.drawLive(canvas, draft)
        if (eraser != null) {
            // Draw only on the live overlay. Neither edge is part of the exported page.
            cursor.color = Color.WHITE
            cursor.strokeWidth = 3f * unitsPerDp
            canvas.drawCircle(eraser.x, eraser.y, radius, cursor)
            cursor.color = 0xff1b3147.toInt()
            cursor.strokeWidth = 1.25f * unitsPerDp
            canvas.drawCircle(eraser.x, eraser.y, radius, cursor)
        }
        canvas.restoreToCount(context)
    }

    private fun start(event: MotionEvent, index: Int) {
        cancel()
        pointer = event.getPointerId(index)
        val type = event.getToolType(index)
        stylus = event.pen(index)
        pressureInput = event.stylusPressure(stylus && host.board.useHardwarePressure)
        captureTilt = stylus && host.board.usePenTilt
        start = event.eventTime
        val erase = tool == InkTool.ERASER || type == MotionEvent.TOOL_TYPE_ERASER ||
            event.buttonState and MotionEvent.BUTTON_STYLUS_PRIMARY != 0
        if (erase) erasing = mutableMapOf()
        else brush = BrushDynamics(brushStyle())
    }

    private fun packet(event: MotionEvent, index: Int, history: Int, left: Float, top: Float, width: Float, height: Float) {
        if (clipped) return
        val current = history == event.historySize
        val x = (if (current) event.getX(index) else event.getHistoricalX(index, history)) - left
        val y = (if (current) event.getY(index) else event.getHistoricalY(index, history)) - top
        val factor = INK_PAGE_WIDTH / width
        unitsPerDp = factor * surface.resources.displayMetrics.density
        val point = if (reading != null) Vec(x * factor, y * factor)
            else Vec(x.coerceIn(0f, width) * factor, y.coerceIn(0f, height) * factor)
        if (!point.valid()) return
        val prior = last
        val stationary = prior != null && prior.distance(point) < .15f * factor
        if (stationary && (!stylus || brush == null || event.actionMasked != MotionEvent.ACTION_MOVE)) return
        last = point
        brush?.let {
            val packet = event.inkSample(index, history, point, stylus, start, pressureInput, captureTilt)
            if (stationary && (!packet.hasPressure || abs(it.lastInputPressure - packet.pressure) <= .025f)) return
            if (it.samples.size >= MAX_POINTS) { clipped = true; return }
            it.add(packet)
        }
        erasing?.let { erase(it, prior ?: point, point) }
    }

    private fun erase(changes: MutableMap<Int, List<Stroke>>, start: Vec, end: Vec) {
        val layout = reading
        val origin = layout?.pages?.get(page)
        val touched = if (layout == null || origin == null) page..page else
            layout.visible(origin.top + minOf(start.y, end.y) - radius, origin.top + maxOf(start.y, end.y) + radius)
        for (index in touched) {
            val old = changes[index] ?: journal.strokes(index)
            if (old.isEmpty()) continue
            val delta = if (layout == null || origin == null) Vec(0f, 0f) else origin.offsetFrom(layout.pages[index])
            val sweep = EraserSweep(start + delta, end + delta, radius)
            val remaining = sweep.erasePage(old, tools.wholeStroke)
            if (remaining == null) {
                clipped = true
                changes.clear()
                return
            }
            if (remaining !== old) changes[index] = remaining
        }
    }

    private fun commit(pageHeight: Float): Boolean {
        erasing?.let { return journal.change(it) }
        val pen = brush?.takeIf { it.samples.isNotEmpty() } ?: return true
        pen.complete()
        if (pen.samples.size > MAX_POINTS) return false
        val segments = try {
            reading?.split(page, pen.samples) ?: listOf(PdfInkPart(page, pen.samples.toList()))
        } catch (_: MediaLimitException) {
            return false
        }
        val resolvedStyle = pen.style.copy(writing = InkWritingOptions.DEFAULT)
        val strokes = if (tools.smartScript) PageInkSmartScript.refine(segments, page, pageHeight, resolvedStyle,
            journal.strokes(page), host.board.smartScriptSettings) else segments
        val next = strokes.groupBy { it.page }.mapValues { (index, parts) ->
            val old = journal.strokes(index)
            val layer = old.maxOfOrNull(Stroke::layer) ?: 0
            var order = (old.maxOfOrNull { it.order ?: 0L } ?: 0L).coerceAtMost(Long.MAX_VALUE - parts.size)
            old + parts.map { Stroke(it.samples, resolvedStyle, layer = layer, order = ++order) }
        }
        return journal.change(next)
    }

    fun touch(event: MotionEvent, left: Float, top: Float, width: Float, height: Float): Boolean {
        if (!active || page < 0) return false
        val action = event.actionMasked
        if (width <= 0f || height <= 0f) {
            if (pointer < 0) return false
            cancel()
            blockPalm = action != MotionEvent.ACTION_UP && action != MotionEvent.ACTION_CANCEL
            return true
        }
        val index = event.actionIndex
        if (blockPalm) {
            val newGesture = action == MotionEvent.ACTION_DOWN || (action == MotionEvent.ACTION_POINTER_DOWN && event.pen())
            if (newGesture || action == MotionEvent.ACTION_UP || action == MotionEvent.ACTION_CANCEL) blockPalm = false
            if (!newGesture) return true
        }
        if (action == MotionEvent.ACTION_DOWN || action == MotionEvent.ACTION_POINTER_DOWN) {
            if (stylusActive && action == MotionEvent.ACTION_POINTER_DOWN) return true
            cancel()
            val type = event.getToolType(index)
            if (!event.pen(index) && (action == MotionEvent.ACTION_POINTER_DOWN ||
                    (!fingerDraw && type != MotionEvent.TOOL_TYPE_MOUSE))) return false
            if (event.getX(index) !in left..left + width || event.getY(index) !in top..top + height) return false
            start(event, index)
            penFrame = PenFrame(left, top, width, height, host.layout)
        }
        if (pointer < 0) return false
        if (penFrame?.matches(left, top, width, height) != true) {
            cancel()
            blockPalm = action != MotionEvent.ACTION_UP && action != MotionEvent.ACTION_CANCEL
            return true
        }
        val ignorePalm = stylus && action == MotionEvent.ACTION_POINTER_UP
        if (action == MotionEvent.ACTION_CANCEL || (Build.VERSION.SDK_INT >= 33 &&
                event.flags and MotionEvent.FLAG_CANCELED != 0 && event.getPointerId(index) == pointer)) {
            cancel()
            blockPalm = ignorePalm
            return true
        }
        val id = event.findPointerIndex(pointer)
        if (id < 0) { cancel(); return false }
        val finish = action == MotionEvent.ACTION_UP || action == MotionEvent.ACTION_POINTER_UP
        if (finish && event.getPointerId(index) != pointer) return true
        for (i in 0..event.historySize) packet(event, id, i, left, top, width, height)
        if (!finish) { surface.postInvalidateOnAnimation(); return true }
        val pageHeight = reading?.pages?.getOrNull(page)?.height ?: (height / width * INK_PAGE_WIDTH)
        val accepted = !clipped && commit(pageHeight)
        cancel()
        blockPalm = ignorePalm
        publish(accepted)
        return true
    }

    fun cancel() {
        pointer = -1
        penFrame = null
        blockPalm = false
        brush = null
        erasing = null
        clipped = false
        last = null
        painter.endLive()
        surface.invalidate()
    }

    override fun close() {
        onDialogClosed = null
        recovery.close()
        settings?.dismiss()
        preview.ink = null
        useSurface(preview, null)
        onChanged = null
        reset()
    }
}
