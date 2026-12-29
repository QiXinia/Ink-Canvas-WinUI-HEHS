package hehs.inkcanvas.qiqi

import android.annotation.SuppressLint
import android.content.SharedPreferences
import android.graphics.PixelFormat
import android.graphics.Point
import android.graphics.Rect
import android.os.Build
import android.view.Gravity
import android.view.MotionEvent
import android.view.View
import android.view.ViewConfiguration
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.WindowManager
import android.widget.FrameLayout
import android.widget.LinearLayout
import hehs.inkcanvas.qiqi.board.InkBoard
import hehs.inkcanvas.qiqi.board.InkTool
import kotlin.math.abs
import kotlin.math.roundToInt

/** The touch-mode window is physically just the pen capsule. No invisible full-screen input layer. */
internal class ScreenInkOverlay(private val ui: InkUi, prefs: SharedPreferences, private val exit: () -> Unit) {
    private val context = ui.context
    private val manager = requireNotNull(context.getSystemService(WindowManager::class.java))
    private val root = FrameLayout(context)
    private val dock = ScreenInkDock()
    private val panel = ui.bar(vertical = true).apply { isClickable = true }
    private val params = WindowManager.LayoutParams(
        1, 1, WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY,
        WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or WindowManager.LayoutParams.FLAG_NOT_TOUCH_MODAL,
        PixelFormat.TRANSLUCENT
    ).apply {
        gravity = Gravity.TOP or Gravity.LEFT
        title = ui.tr("app.desktopToolbar.inkWindowTitle")
        if (Build.VERSION.SDK_INT >= 28) {
            layoutInDisplayCutoutMode = WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_NEVER
        }
    }

    private var attached = false
    private var drawing = false
    private var palette = false
    private var more = false
    private var penColor = 0xffdb2b3b.toInt()
    private var markerColor = 0xfff8cc20.toInt()
    private var edges = SafeEdges()
    private var area = Rect()
    private var panelWidth = 1
    private var panelHeight = 1
    private var position = Point()
    private var undo: View? = null
    private var redo: View? = null
    private var clear: View? = null

    private val board = InkBoard(context).apply {
        useTransparentPaper()
        inkColor = penColor
        penWidth = prefs.getFloat("width-PEN", 3.5f)
        eraserWidth = prefs.getFloat("eraser", eraserWidth)
        eraseWholeStroke = prefs.getBoolean("whole", eraseWholeStroke)
        highlighterAlpha = prefs.getInt("opacity", highlighterAlpha)
        useHardwarePressure = prefs.getBoolean("useHardwarePressure", true)
        usePenTilt = prefs.getBoolean("usePenTilt", true)
        onChanged = ::history
    }
    private val penWidth = board.penWidth
    private val markerWidth = prefs.getFloat("width-HIGHLIGHTER", 18f)

    fun show(hostWindow: android.os.IBinder? = null) {
        if (hostWindow != null) {
            params.type = WindowManager.LayoutParams.TYPE_APPLICATION_PANEL
            params.token = hostWindow
        }
        root.addView(panel)
        root.setOnApplyWindowInsetsListener { _, insets ->
            val safe = insets.workspaceEdges()
            if (safe != edges) {
                edges = safe
                root.post { if (attached) resize() }
            }
            insets
        }
        root.addOnLayoutChangeListener { _, l, t, r, b, ol, ot, or, ob ->
            if (drawing && (r - l != or - ol || b - t != ob - ot)) root.post { if (attached) resize() }
        }
        resize()
        manager.addView(root, params)
        attached = true
    }

    fun close() {
        board.onChanged = null
        if (attached) {
            attached = false
            runCatching { manager.removeViewImmediate(root) }
        }
        root.removeAllViews()
    }

    @Suppress("DEPRECATION")
    fun resize() {
        val size = Point()
        if (Build.VERSION.SDK_INT >= 30) {
            val metrics = manager.currentWindowMetrics
            val bounds = metrics.bounds
            size.set(bounds.width(), bounds.height())
            edges = metrics.windowInsets.workspaceEdges()
        } else manager.defaultDisplay.getSize(size)
        if (drawing && root.width > 0 && root.height > 0 && params.width == MATCH_PARENT) {
            size.set(root.width, root.height)
        }
        val margin = context.dp(8)
        area = workspaceRegion(size.x, size.y, edges, emptyList(), false)
        if (area.width() > margin * 2 && area.height() > margin * 2) area.inset(margin, margin)
        rebuild()
    }

    private fun toggleDrawing() {
        drawing = !drawing
        more = false
        palette = false
        if (drawing) root.addView(board, 0, FrameLayout.LayoutParams(MATCH_PARENT, MATCH_PARENT))
        else root.removeView(board)
        resize()
    }

    private fun tool(value: InkTool) {
        more = false
        palette = value != InkTool.ERASER && value == board.tool && !palette
        board.tool = value
        board.inkColor = if (value == InkTool.HIGHLIGHTER) markerColor else penColor
        board.penWidth = if (value == InkTool.HIGHLIGHTER) markerWidth else penWidth
        rebuild()
    }

    private fun history() {
        fun View?.enable(value: Boolean) {
            this?.isEnabled = value
            this?.alpha = if (value) 1f else .38f
        }
        undo.enable(board.canUndo)
        redo.enable(board.canRedo)
        clear.enable(board.canClearLayer)
    }

    private fun rebuild() {
        panel.removeAllViews()
        val row = ui.row()
        val extra = ui.row()
        undo = null
        redo = null
        clear = null
        val wide = area.width() >= context.dp(9 * 48 + 10)
        val columns = if (wide) 9 else 6
        val cell = minOf(context.dp(48), (area.width() - context.dp(10)) / columns).coerceAtLeast(1)
        val captions = drawing && context.toolbarLabelsEnabled && cell >= context.dp(48) &&
            context.resources.configuration.fontScale < 1.35f
        val height = context.dp(if (captions) 58 else 48)
        fun LinearLayout.add(key: String, glyph: String, active: Boolean = false, action: () -> Unit): View {
            val button = ui.action(ui.tr(key), glyph, stacked = captions, caption = captions, selected = active, action = action)
            button.tooltipText = null
            addView(button, cell, height)
            return button
        }
        val handle = if (!drawing) {
            row.add("app.desktopToolbar.screenPen", "PenWpf", true, ::toggleDrawing)
        } else {
            val grip = row.add("app.desktopToolbar.dragTooltip", "Move") { cyclePosition() }
            row.add("app.screenInk.touch", "Hand", action = ::toggleDrawing)
            row.add("app.desktopToolbar.pen", "PenWpf", board.tool == InkTool.PEN) { tool(InkTool.PEN) }
            val detail = if (wide) row else extra
            detail.add("floatingBar.highlighter.label", "Highlight", board.tool == InkTool.HIGHLIGHTER) {
                tool(InkTool.HIGHLIGHTER)
            }
            row.add("board.toolbar.eraser", "EraserOverlayCircle", board.tool == InkTool.ERASER) { tool(InkTool.ERASER) }
            undo = detail.add("board.toolbar.undo", "Undo", action = board::undo)
            redo = detail.add("board.toolbar.redo", "Redo", action = board::redo)
            clear = detail.add("floatingBar.clear.label", "Delete", action = board::clearPage)
            if (!wide) row.add("app.desktopToolbar.moreTools", "Tools", more) {
                more = !more
                palette = false
                rebuild()
            }
            grip
        }
        enableDrag(handle)
        row.add("app.countdown.exitFloating", "Cancel", action = exit)
        if (drawing && more && !wide) panel.addView(extra)
        if (drawing && palette) {
            val marker = board.tool == InkTool.HIGHLIGHTER
            val colors = if (marker) intArrayOf(0xfff8cc20.toInt(), 0xff84cc16.toInt(), 0xff0ea5e9.toInt(),
                0xffed72ce.toInt(), 0xfff57618.toInt())
            else intArrayOf(0xffdb2b3b.toInt(), 0xff1465de.toInt(), 0xff179659.toInt(), 0xff15191c.toInt(), -1)
            val options = ui.row()
            for (color in colors) {
                val choice = ui.swatch(color, color == board.inkColor, 24, marker) {
                    if (marker) markerColor = color else penColor = color
                    board.inkColor = color
                    palette = false
                    rebuild()
                }
                choice.tooltipText = null
                options.addView(choice, cell, height)
            }
            panel.addView(options)
        }
        panel.addView(row)
        history()
        panel.measure(View.MeasureSpec.makeMeasureSpec(area.width().coerceAtLeast(1), View.MeasureSpec.AT_MOST),
            View.MeasureSpec.makeMeasureSpec(area.height().coerceAtLeast(1), View.MeasureSpec.AT_MOST))
        panelWidth = panel.measuredWidth.coerceAtLeast(1)
        panelHeight = panel.measuredHeight.coerceAtLeast(1)
        place()
    }

    private fun cyclePosition() {
        dock.drag(area, panelWidth, panelHeight,
            if (position.x < area.centerX()) area.right else area.left,
            if (position.y < area.centerY()) area.bottom else area.top)
        place()
    }

    @SuppressLint("ClickableViewAccessibility")
    private fun enableDrag(handle: View) {
        val slop = ViewConfiguration.get(context).scaledTouchSlop
        var startX = 0f
        var startY = 0f
        var origin = Point()
        var dragging = false
        handle.setOnTouchListener { view, event ->
            when (event.actionMasked) {
                MotionEvent.ACTION_DOWN -> {
                    startX = event.rawX
                    startY = event.rawY
                    origin = Point(position)
                    dragging = false
                    view.isPressed = true
                }
                MotionEvent.ACTION_MOVE -> {
                    val dx = event.rawX - startX
                    val dy = event.rawY - startY
                    if (abs(dx) > slop || abs(dy) > slop) dragging = true
                    if (dragging) {
                        view.isPressed = false
                        dock.drag(area, panelWidth, panelHeight, origin.x + dx.roundToInt(), origin.y + dy.roundToInt())
                        place()
                    }
                }
                MotionEvent.ACTION_UP -> {
                    view.isPressed = false
                    if (!dragging) view.performClick()
                }
                MotionEvent.ACTION_CANCEL, MotionEvent.ACTION_POINTER_DOWN -> {
                    view.isPressed = false
                    dragging = true
                }
            }
            true
        }
    }

    private fun place() {
        position = dock.place(area, panelWidth, panelHeight)
        val width = if (drawing) MATCH_PARENT else panelWidth
        val height = if (drawing) MATCH_PARENT else panelHeight
        val x = if (drawing) 0 else position.x
        val y = if (drawing) 0 else position.y
        panel.layoutParams = FrameLayout.LayoutParams(panelWidth, panelHeight, Gravity.LEFT or Gravity.TOP).apply {
            leftMargin = if (drawing) position.x else 0
            topMargin = if (drawing) position.y else 0
        }
        if (params.width == width && params.height == height && params.x == x && params.y == y) return
        params.width = width
        params.height = height
        params.x = x
        params.y = y
        if (attached) {
            try { manager.updateViewLayout(root, params) } catch (_: RuntimeException) { exit() }
        }
    }
}
