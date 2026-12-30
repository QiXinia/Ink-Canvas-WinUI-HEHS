package hehs.inkcanvas.qiqi

import android.content.Context
import android.graphics.Rect
import android.graphics.drawable.InsetDrawable
import android.text.TextUtils
import android.util.TypedValue
import android.view.Gravity
import android.widget.TextView
import android.view.View
import android.view.WindowInsets
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.FrameLayout
import android.widget.LinearLayout
import hehs.inkcanvas.qiqi.board.AdvancedSelectionMode
import hehs.inkcanvas.qiqi.board.AdvancedSelectionTransform
import hehs.inkcanvas.qiqi.board.Box
import hehs.inkcanvas.qiqi.board.InkTool
import hehs.inkcanvas.qiqi.board.MAX_PAGES
import hehs.inkcanvas.qiqi.board.SelectionToolRegion
import hehs.inkcanvas.qiqi.board.Vec
import kotlin.math.ceil
import kotlin.math.roundToInt

internal enum class TabletWritingLayout(val label: String, val glyph: String) {
    FLOATING("settings.appearance.toolbar.floating", "ReturnToWindow"),
    TOP("settings.appearance.toolbar.topWriting", "FitWidth"),
    FOCUS("settings.appearance.toolbar.focus", "FitPage")
}

/** Touch events outside the floating controls pass through to the board underneath. */
internal class CanvasChrome(context: Context) : FrameLayout(context) {
    private val host: MainActivity = context as MainActivity
    private val ui get() = host.ui
    private val board get() = host.board
    private val layout get() = controlsLayout ?: host.layout
    private val menus get() = host.menus
    private fun tr(key: String) = host.str(key)
    private fun dp(value: Int) = host.dp(value)
    private var pending = false
    private var previous: Display? = null
    private var offerStart = false
    private var start: View? = null
    private var focusDismissed = false
    private var gestures = SafeEdges()
    private var controlsLayout: BoardLayout? = null
    private var floatingSelection: View? = null
    private var advancedApply: View? = null
    private var advancedAngle: View? = null
    private var advancedHint: TextView? = null
    var shapeAnchor: View? = null
        private set

    fun offerStart() {
        offerStart = true
        refresh(force = true)
    }

    fun dismissStart(): Boolean {
        val visible = start?.visibility == View.VISIBLE
        start?.visibility = View.GONE
        offerStart = false
        return visible
    }

    override fun onInterceptTouchEvent(event: android.view.MotionEvent): Boolean {
        if (event.actionMasked == android.view.MotionEvent.ACTION_DOWN && offerStart) {
            val target = start
            if (target == null || event.x < target.left || event.x >= target.right ||
                event.y < target.top || event.y >= target.bottom) dismissStart()
        }
        return false
    }

    override fun onApplyWindowInsets(insets: WindowInsets): WindowInsets {
        val next = insets.workspaceGestureEdges()
        if (gestures != next) {
            gestures = next
            refresh(force = true)
        }
        return super.onApplyWindowInsets(insets)
    }
    var collapsed = false
        private set
    val captionsAvailable get() = !host.layout.side && resources.configuration.fontScale < 1.35f
    var showToolLabels: Boolean
        get() = host.toolbarLabelsEnabled
        set(value) {
            host.toolbarLabelsEnabled = value
            refresh(force = true)
        }
    var tabletWritingLayout: TabletWritingLayout
        get() {
            val saved = host.preferences.getString("tabletWritingLayout", null)
            return TabletWritingLayout.entries.firstOrNull { it.name == saved } ?: TabletWritingLayout.FLOATING
        }
        set(value) {
            focusDismissed = false
            host.preferences.edit().putString("tabletWritingLayout", value.name).apply()
            if (collapsed) toggleChrome() else refresh(force = true)
        }
    val usesTopWriting get() = host.layout.tablet && tabletWritingLayout != TabletWritingLayout.FLOATING

    private data class Display(
        val tool: InkTool, val color: Int, val undo: Boolean, val redo: Boolean,
        val page: Int, val pages: Int, val sideBoard: Boolean, val selection: Boolean, val formula: Boolean,
        val layer: Int, val layers: Int, val zoom: Int, val dirty: Boolean, val repeatShape: Boolean, val polygonSides: Int,
        val multiSelect: Boolean, val selectionInteraction: Boolean, val selectionRegion: SelectionToolRegion?,
        val hasSelectionStyle: Boolean, val advancedMode: AdvancedSelectionMode?,
    ) {
        val selectionGlyph get() = if (tool == InkTool.LASSO) "LassoSelect" else "Select"
        val showSelectionBar get() = (selection || multiSelect) && !selectionInteraction && advancedMode == null
    }

    private val compactSelectionRail get() = layout.compactSelection

    fun toggleChrome() {
        collapsed = !collapsed
        host.navigator.arrange()
        refresh(force = true)
    }

    fun leaveFocus(): Boolean {
        if (!host.layout.tablet || tabletWritingLayout != TabletWritingLayout.FOCUS || focusDismissed) return false
        focusDismissed = true
        refresh(force = true)
        return true
    }

    fun refresh(force: Boolean = false) {
        if (force) previous = null
        if (pending) return
        pending = true
        postOnAnimation {
            pending = false
            val state = Display(board.tool, board.inkColor, board.canUndo, board.canRedo, board.pageIndex,
                board.pageCount, board.isSideBoard, board.hasSelection, board.selectedFormula != null, board.layerIndex, board.layerCount,
                (board.zoom * 100).roundToInt(), host.hasUnsavedBoard, board.repeatShape, board.polygonSides,
                board.multiSelect, board.selectionInteraction, board.selectionToolRegion,
                board.canAdjustSelectionWidth || board.canRecolorSelection, board.advancedSelection?.transform?.mode)
            if (state != previous) {
                previous = state
                rebuild(state)
            }
        }
    }

    private fun place(view: View, gravity: Int, horizontal: Int = layout.margin,
                      vertical: Int = layout.margin, width: Int = WRAP_CONTENT) {
        val params = LayoutParams(width, WRAP_CONTENT, gravity)
        params.setMargins(dp(horizontal), dp(vertical), dp(horizontal), dp(vertical))
        addView(view, params)
    }

    private fun fitControlMargins() {
        fun screenBounds(view: View): Rect {
            val origin = IntArray(2)
            view.getLocationOnScreen(origin)
            return Rect(origin[0], origin[1], origin[0] + view.width, origin[1] + view.height)
        }
        val margins = if (width <= 0 || height <= 0) SafeEdges() else
            toolbarGestureMargins(screenBounds(host.window.decorView), screenBounds(this), gestures)
        if (paddingLeft != margins.left || paddingTop != margins.top ||
            paddingRight != margins.right || paddingBottom != margins.bottom) {
            // Only the chrome moves inward. The underlying canvas stays the size of the safe pane.
            setPadding(margins.left, margins.top, margins.right, margins.bottom)
        }
        val density = resources.displayMetrics.density
        controlsLayout = host.layout.copy(
            width = (host.layout.width - ceil((margins.left + margins.right) / density).toInt()).coerceAtLeast(1),
            height = (host.layout.height - ceil((margins.top + margins.bottom) / density).toInt()).coerceAtLeast(1),
        )
    }

    private fun barButton(title: String, glyph: String, selected: Boolean = false,
                          enabled: Boolean = true, click: () -> Unit) =
        ui.action(title, glyph, caption = false, selected = selected, enabled = enabled, action = click)
            .apply { minimumWidth = dp(48) }

    private fun View.badge(color: Int, diameter: Int) {
        val mark = ui.round(color, diameter, ui.border).apply { setSize(dp(diameter), dp(diameter)) }
        foreground = InsetDrawable(mark, dp(4))
        foregroundGravity = Gravity.TOP or Gravity.END
    }

    private fun compactButton(key: String, icon: String, enabled: Boolean = true, click: () -> Unit) =
        barButton(tr(key), icon, enabled = enabled, click = click)

    private fun editFormula() { board.selectedFormula?.let { menus.formulaEditor(it) } }

    private fun rebuild(state: Display) {
        fitControlMargins()
        removeAllViews()
        floatingSelection = null
        advancedApply = null
        advancedAngle = null
        advancedHint = null
        shapeAnchor = null
        start = null
        if (state.dirty || state.pages > 1 || state.selection || state.multiSelect || state.undo || state.redo || state.sideBoard)
            offerStart = false
        layoutDirection = ui.strings.direction
        if (collapsed) {
            val bar = ui.commandBar()
            bar.addView(backButton())
            place(bar, Gravity.TOP or Gravity.START)
            return
        }
        if (offerStart && !layout.side && layout.width >= 300 && layout.height >= 438 &&
            resources.configuration.fontScale <= 1.5f) {
            val actions = host.startActions { dismissStart() }
            start = actions
            place(actions, Gravity.CENTER, 0, 0, dp(minOf(540, layout.width - 40)))
        }
        val writingLayout = tabletWritingLayout
        if (layout.tablet && writingLayout != TabletWritingLayout.FLOATING) {
            writingHeader(state, writingLayout == TabletWritingLayout.FOCUS && !focusDismissed)
        } else {
            buildTools(state)
            if (layout.tablet) tabletHeader(state) else phoneHeader(state)
        }
        if (state.showSelectionBar && !compactSelectionRail) selectionBar(state)
        if (state.advancedMode != null && !compactSelectionRail && !state.selectionInteraction)
            advancedSelectionBar(state.advancedMode)
    }

    private fun tools(state: Display): List<InkChoice> {
        val choices = mutableListOf<InkChoice>()
        fun item(key: String, glyph: String, active: Boolean = false, enabled: Boolean = true, click: () -> Unit) {
            choices += InkChoice(tr(key), glyph, active, enabled, click = click)
        }
        val cap = layout.barCapacity
        if (state.advancedMode != null && compactSelectionRail) return advancedChoices(state.advancedMode)
        if ((state.selection || state.multiSelect) && compactSelectionRail) {
            item("board.toolbar.selectionOptions", state.selectionGlyph, active = true) { menus.selection() }
            item("controls.selectionPalette.multiSelect", "MultiselectLtr", active = state.multiSelect, click = menus::toggleMultiSelect)
            if (cap >= 6 && state.formula) item("modules.infinite.objects.editFormula", "Edit") { editFormula() }
            if (cap >= 5 && state.selection) item("controls.selectionToolbar.clone", "Copy") { board.duplicateSelection() }
            if (cap >= 4) item("controls.selectionToolbar.deselect", "Cancel") { board.deselect() }
            item("board.toolbar.more", "Tools") { menus.more() }
            return choices
        }
        val selectionKey = if (state.selection || state.multiSelect) "board.toolbar.selectionOptions" else "board.toolbar.select"
        if (layout.tablet) {
            item(selectionKey, state.selectionGlyph, menus.selecting || state.selection) { menus.pickSelection() }
            item("modules.infinite.command.pan", "Move", state.tool == InkTool.HAND) { menus.tool(InkTool.HAND) }
        }
        item("board.dock.pen", "Pen", menus.writing) { menus.pickPen() }
        if (layout.tablet || cap >= 6) {
            item("controls.boardPenPalette.highlighter", "Highlight", state.tool == InkTool.HIGHLIGHTER) {
                menus.pickHighlighter()
            }
        }
        item("board.toolbar.eraser", "Eraser", state.tool == InkTool.ERASER) { menus.pickEraser() }
        if (!layout.tablet && cap >= 5) {
            item(selectionKey, state.selectionGlyph, menus.selecting || state.selection) { menus.pickSelection() }
        }
        if (layout.tablet || cap >= 6 || menus.drawingShape) {
            item("board.toolbar.shape", "ShapesWpf", menus.drawingShape) { menus.shapes() }
        }
        if (layout.tablet) {
            item("board.more.laser", "Laser", state.tool == InkTool.LASER) { menus.tool(InkTool.LASER) }
            item("board.toolbar.clear", "Delete") { menus.clear() }
            item("board.toolbar.undo", "Undo", enabled = state.undo) { board.undo() }
            item("board.toolbar.redo", "Redo", enabled = state.redo) { board.redo() }
            if (cap >= 17) item("app.module.library", "Library") { host.files.library.open() }
            if (cap >= 13) item("app.board.insertImage", "ImageExport") { host.files.chooseImage() }
            if (cap >= 14) item("app.courseware.text", "KeyboardClassic") { menus.textEditor() }
            if (cap >= 18) item("modules.infinite.objects.insertFormula", "Formula") { menus.formulaEditor() }
            if (cap >= 15) item("board.toolbar.canvas", "TVMonitor") { menus.canvas() }
            if (cap >= 16) item("board.more.sideBoard", "BackgroundToggle", state.sideBoard) {
                board.toggleSideBoard()
            }
        } else if (cap >= 4) {
            item("modules.other.visualizer.toolbar.capture", "Camera") { host.capture() }
            if (cap >= 7) item("board.more.insertImage", "ImageExport") { host.files.chooseImage() }
        }
        item("board.toolbar.more", "Tools") { menus.more() }
        return choices
    }

    private fun buildTools(state: Display) {
        val bar = ui.commandBar(layout.side)
        val captions = captionsAvailable && showToolLabels
        val actions = tools(state)
        val visible = if (actions.size <= layout.barCapacity) actions else
            actions.take((layout.barCapacity - 1).coerceAtLeast(0)) + actions.last()
        for (item in visible) {
            val button = if (item.glyph == "ShapesWpf") shapeButton(state, captions) else
                ui.action(item.title, item.glyph, stacked = true, caption = captions,
                    selected = item.selected, enabled = item.enabled, action = item.click)
            if (item.selected && item.glyph in setOf("Pen", "Highlight", "ShapesWpf")) {
                button.badge(state.color, 10)
            }
            val hold: (() -> Unit)? = when (item.glyph) {
                "Pen" -> menus::pen
                "Highlight" -> menus::highlighter
                "Eraser" -> menus::eraser
                "ShapesWpf" -> menus::shapes
                "Select", "LassoSelect" -> menus::selection
                "Camera" -> host.files::chooseImage
                "Tools" -> ::toggleChrome
                else -> null
            }
            if (hold != null) button.setOnLongClickListener { hold(); true }
            if (item.glyph == "MultiselectLtr") button.tooltipText = tr("controls.selectionPalette.multiSelectHint")
            if (state.advancedMode != null) attachAdvancedCommand(item, button)
            bar.addView(button, dp(layout.button), dp(if (captions) 56 else 48))
        }
        place(bar, if (layout.side) Gravity.CENTER_VERTICAL or Gravity.END
            else Gravity.BOTTOM or Gravity.CENTER_HORIZONTAL)
        if (state.advancedMode != null && compactSelectionRail) syncAdvancedSelection()
    }

    private fun shapeButton(state: Display, caption: Boolean): LinearLayout {
        val selected = menus.drawingShape
        val title = tr("board.toolbar.shape")
        val button = ui.action(title, if (selected) "" else "ShapesWpf", stacked = true, caption = caption,
            selected = selected, action = menus::shapes)
        if (selected) {
            val name = menus.shapeTitle(state.tool)
            val label = if (state.repeatShape) "$name · ${tr("controls.a11y.continuousDraw")}" else name
            val thumbnail = FrameLayout(context)
            thumbnail.addView(BoardShapePreview(context, state.tool, ui.accent, state.polygonSides),
                LayoutParams(dp(31), dp(25), Gravity.CENTER))
            if (state.repeatShape) thumbnail.addView(ui.icon("SyncFolder", 10f, ui.accent),
                LayoutParams(dp(12), dp(12), Gravity.END or Gravity.BOTTOM))
            button.addView(thumbnail, 0, LinearLayout.LayoutParams(dp(42), dp(26)))
            button.tooltipText = label
            if (android.os.Build.VERSION.SDK_INT >= 30) button.stateDescription = label
        }
        button.setOnLongClickListener { menus.shapes(); true }
        shapeAnchor = button
        return button
    }

    private fun pageButton(state: Display) = ui.action(
        "${ui.strings.number(state.page + 1)} / ${ui.strings.number(state.pages)}", "", selected = state.sideBoard, action = menus::pages
    ).apply {
        val number = getChildAt(0) as TextView
        number.maxLines = 1
        number.ellipsize = TextUtils.TruncateAt.END
        number.setAutoSizeTextTypeUniformWithConfiguration(9, 16, 1, TypedValue.COMPLEX_UNIT_DIP)
        setPaddingRelative(dp(3), 0, dp(3), 0)
        contentDescription = host.str("mobile.page", state.page + 1) + ", " +
            host.str("board.pageNavigator.pageCount", state.pages)
        tooltipText = tr("board.toolbar.pageOverview")
        if (state.pages < MAX_PAGES) setOnLongClickListener { board.addPage(); true }
    }

    private fun previousPage(state: Display) =
        compactButton("board.toolbar.previousPage", "ChevronLeft", state.page > 0) { board.goToPage(state.page - 1) }

    private fun nextPage(state: Display) =
        compactButton("board.toolbar.nextPage", "ChevronRight", state.page + 1 < state.pages) { board.goToPage(state.page + 1) }

    private fun addPage(state: Display) =
        compactButton("board.toolbar.addPage", "Add", state.pages < MAX_PAGES) { board.addPage() }

    private fun backButton() = compactButton("dialogs.common.back", "ChevronLeft", click = host::back)

    private fun writingHeader(state: Display, focus: Boolean) {
        val roomy = layout.width >= 920 && !focus
        val showShape = !focus || menus.drawingShape
        val compact = layout.compactWritingSlots(showShape)
        val header = ui.commandBar()
        fun separator() {
            header.addView(View(context).apply { setBackgroundColor(ui.border) }, LinearLayout.LayoutParams(dp(1), dp(24)).apply {
                marginStart = dp(2)
                marginEnd = dp(2)
            })
        }
        fun add(button: View) = header.addView(button, dp(48), dp(48))
        add(backButton())
        if (!state.sideBoard && !focus && layout.width >= 1100) add(compactButton("board.more.file", "Folder", click = menus::file).apply {
            if (state.dirty) badge(ui.accent, 8)
        })
        separator()
        add(barButton(tr("board.dock.pen"), "Pen", menus.writing, click = menus::pickPen).apply {
            setOnLongClickListener { menus.pen(); true }
        })
        add(barButton(tr("controls.boardPenPalette.highlighter"), "Highlight", state.tool == InkTool.HIGHLIGHTER,
            click = menus::pickHighlighter).apply { setOnLongClickListener { menus.highlighter(); true } })
        add(barButton(tr("board.toolbar.eraser"), "Eraser", state.tool == InkTool.ERASER,
            click = menus::pickEraser).apply { setOnLongClickListener { menus.eraser(); true } })
        if (showShape) add(shapeButton(state, caption = false))
        val selectionKey = if (state.selection || state.multiSelect) "board.toolbar.selectionOptions" else "board.toolbar.select"
        if (roomy) add(barButton(tr(selectionKey), state.selectionGlyph, menus.selecting || state.selection,
            click = menus::pickSelection).apply { setOnLongClickListener { menus.selection(); true } })
        separator()
        val marker = state.tool == InkTool.HIGHLIGHTER
        val colors = if (marker) menus.highlighters else menus.palette
        val swatches = colors.take(if (roomy) 4 else compact.swatches).toMutableList()
        if (swatches.isNotEmpty() && state.color !in swatches) swatches[swatches.lastIndex] = state.color
        for (color in swatches) {
            add(ui.swatch(color, state.color == color, diameter = 25, marker = marker) {
                if (!menus.writing && !menus.drawingShape && !marker) menus.pickPen()
                menus.inkColor(color)
            })
        }
        separator()
        if (roomy || compact.pageTurns) add(previousPage(state))
        header.addView(pageButton(state), dp(if (roomy) 78 else 66), dp(48))
        if (roomy || compact.pageTurns) add(nextPage(state))
        if (roomy) add(addPage(state))
        if (!roomy && !state.undo && state.redo) add(compactButton("board.toolbar.redo", "Redo") { board.redo() })
        else add(compactButton("board.toolbar.undo", "Undo", state.undo) { board.undo() })
        if (roomy) add(compactButton("board.toolbar.redo", "Redo", state.redo) { board.redo() })
        if (roomy && layout.width >= 1024) {
            add(compactButton("board.toolbar.clear", "Delete", click = menus::clear))
            add(barButton(tr("app.shell.fingerMode"), "Move", selected = !board.fingerDraw) { menus.fingerMode() })
        }
        add(compactButton("board.toolbar.more", "Tools") { menus.more(false) }.apply {
            setOnLongClickListener { toggleChrome(); true }
        })
        place(header, Gravity.TOP or Gravity.START)
    }

    private fun phoneHeader(state: Display) {
        val slots = layout.phoneHeaderSlots(state.pages > 1)
        val grouped = slots.pageWidth >= 74
        val dividerMargin = dp(2)
        val dividerWidth = dp(1).coerceAtLeast(1)
        val pageWidth = dp(slots.pageWidth) - if (grouped) 2 * (dividerWidth + 2 * dividerMargin) else 0
        val header = ui.commandBar()
        fun divider() {
            val separator = View(context).apply { setBackgroundColor(ui.border) }
            val bounds = LinearLayout.LayoutParams(dividerWidth, dp(24))
            bounds.setMargins(dividerMargin, 0, dividerMargin, 0)
            header.addView(separator, bounds)
        }
        header.addView(backButton())
        header.addView(compactButton("board.more.file", "Folder", click = menus::file).apply {
            if (state.dirty) {
                badge(ui.accent, 8)
                tooltipText = listOf(tr("board.more.file"), tr("modules.pdf.status.unsaved")).joinToString(" · ")
            }
        })
        if (grouped) divider()
        if (slots.pageTurns) header.addView(previousPage(state))
        if (slots.pageWidth > 0) header.addView(pageButton(state), pageWidth, dp(48))
        if (slots.pageTurns) header.addView(nextPage(state))
        if (slots.addPage) header.addView(addPage(state))
        if (slots.undo) header.addView(compactButton("board.toolbar.undo", "Undo", state.undo) { board.undo() })
        if (slots.redo) header.addView(compactButton("board.toolbar.redo", "Redo", state.redo) { board.redo() })
        if (slots.share) {
            if (grouped) divider()
            header.addView(compactButton("mobile.share", "Share", click = menus::share))
        }
        place(header, Gravity.TOP or Gravity.START)
    }

    private fun tabletHeader(state: Display) {
        val file = ui.commandBar()
        file.addView(backButton())
        file.addView(compactButton("board.more.file", "Folder", click = menus::file))
        file.addView(compactButton("board.more.save", "Save") { host.files.export(OutputKind.BOARD) }.apply {
            isActivated = state.dirty
            if (state.dirty) badge(ui.accent, 8)
        })
        file.addView(compactButton("mobile.share", "Share", click = menus::share))
        place(file, Gravity.TOP or Gravity.START)

        val swatchStart = layout.margin + 214
        val pageStart = layout.width / 2 - 120
        val swatchCount = ((pageStart - swatchStart - 20) / 48).coerceAtMost(4)
        if (swatchCount >= 3 && (menus.writing || state.tool == InkTool.HIGHLIGHTER || menus.drawingShape)) {
            val swatches = ui.commandBar()
            val colors = if (state.tool == InkTool.HIGHLIGHTER) menus.highlighters else menus.palette
            val visible = colors.take(swatchCount).toMutableList()
            if (state.color !in visible) visible[visible.lastIndex] = state.color
            for (color in visible) {
                swatches.addView(ui.swatch(color, color == state.color, diameter = 25) {
                    menus.inkColor(color)
                }, dp(48), dp(48))
            }
            place(swatches, Gravity.TOP or Gravity.START, horizontal = swatchStart)
        }
        val pages = ui.commandBar()
        pages.addView(previousPage(state))
        pages.addView(pageButton(state), dp(86), dp(48))
        pages.addView(nextPage(state))
        pages.addView(addPage(state))
        place(pages, Gravity.TOP or Gravity.CENTER_HORIZONTAL)

        val view = ui.commandBar()
        if (layout.width >= 780) {
            view.addView(ui.action("${ui.strings.number(state.zoom)}%", "", action = menus::canvas)
                .apply { contentDescription = tr("board.more.canvasAndView") + ", ${ui.strings.number(state.zoom)}%" })
        }
        view.addView(compactButton("app.module.inkLayers", "MapLayers", click = menus::layers).apply {
            contentDescription = host.str("app.board.layerLabel", state.layer + 1, state.layers)
        })
        view.addView(compactButton("board.more.settings", "Settings", click = menus::settings))
        view.addView(compactButton("board.toolbar.collapse", "FoldWpf", click = ::toggleChrome))
        place(view, Gravity.TOP or Gravity.END)

    }

    private fun selectionBar(state: Display) {
        val reset = InkChoice(tr("controls.selectionToolbar.deselect"), "Cancel", click = board::deselect)
        val multi = InkChoice(tr("controls.selectionPalette.multiSelect"), "MultiselectLtr", selected = state.multiSelect,
            click = menus::toggleMultiSelect)
        val primary = buildList {
            if (state.selection) {
                add(SelectionToolbarSection.CLONE)
                if (state.hasSelectionStyle) add(SelectionToolbarSection.STYLE)
                add(SelectionToolbarSection.TRANSFORM)
                add(SelectionToolbarSection.LAYERS)
            }
        }
        val capacity = ((layout.width - (layout.margin + MobileSizing.RAIL_PADDING) * 2) / MobileSizing.TOOL).coerceAtLeast(3)
        val formulaAction = if (state.selection && state.formula)
            InkChoice(tr("modules.infinite.objects.editFormula"), "Edit", click = ::editFormula) else null
        val reserved = if (formulaAction != null) 4 else 3
        val showDelete = state.selection && primary.size + reserved + 1 <= capacity
        val direct = primary.take((capacity - reserved - if (showDelete) 1 else 0).coerceAtLeast(0))
        val visible = mutableListOf(multi)
        if (formulaAction != null) visible += formulaAction
        visible += direct.map { menus.selectionToolbarAction(it) }
        if (state.selection) {
            val overflow = primary.drop(direct.size) + if (showDelete) emptyList() else listOf(SelectionToolbarSection.DELETE)
            visible += InkChoice(tr("controls.selectionToolbar.more"), "Tools") { menus.selectionToolbarMore(overflow) }
            if (showDelete) visible += menus.selectionToolbarAction(SelectionToolbarSection.DELETE)
            visible += reset
        } else {
            visible += InkChoice(tr("board.toolbar.selectionOptions"), state.selectionGlyph, click = menus::selection)
            if (visible.size < capacity) visible += reset
        }

        val captions = captionsAvailable && showToolLabels
        val available = layout.width - 2 * (layout.margin + MobileSizing.RAIL_PADDING)
        val cell = if (captions) (available / visible.size).coerceIn(MobileSizing.TOOL, 84) else MobileSizing.TOOL
        val bar = ui.commandBar()
        for (item in visible) {
            val button = ui.action(item.title, item.glyph, stacked = captions, caption = captions, selected = item.selected,
                color = item.color, action = item.click)
            if (captions) (button.getChildAt(button.childCount - 1) as? TextView)?.maxLines = 2
            if (item.glyph == "MultiselectLtr") button.tooltipText = tr("controls.selectionPalette.multiSelectHint")
            bar.addView(button, dp(cell), dp(if (captions) 60 else MobileSizing.TOOL))
        }
        floatingSelection = bar
        // The placement solver reports physical window coordinates for either layout direction.
        place(bar, Gravity.TOP or Gravity.LEFT, horizontal = 0, vertical = 0)
    }

    override fun onLayout(changed: Boolean, l: Int, t: Int, r: Int, b: Int) {
        super.onLayout(changed, l, t, r, b)
        positionSelectionBar()
    }

    override fun onAttachedToWindow() {
        super.onAttachedToWindow()
        board.onSelectionVisualChanged = { postOnAnimation(::positionSelectionBar) }
        board.onAdvancedSelectionChanged = ::syncAdvancedSelection
    }

    override fun onDetachedFromWindow() {
        board.onSelectionVisualChanged = null
        board.onAdvancedSelectionChanged = null
        super.onDetachedFromWindow()
    }

    private fun positionSelectionBar() {
        val bar = floatingSelection ?: return
        if (board.selectionInteraction) {
            bar.visibility = INVISIBLE
            return
        }
        val margin = dp(layout.margin)
        val work = Box((paddingLeft + margin).toFloat(), (paddingTop + margin).toFloat(),
            (width - paddingRight - margin).toFloat(), (height - paddingBottom - margin).toFloat())
        val obstacles = ((0 until childCount).map(::getChildAt) + host.navigator).filter {
            it !== bar && it.visibility == VISIBLE && it.width > 0 && it.height > 0
        }.map { Box(it.x, it.y, it.x + it.width, it.y + it.height) }
        val region = board.selectionToolRegion
        if (region != null && !work.intersects(region.bounds)) {
            bar.visibility = INVISIBLE
            return
        }
        val anchor = region?.bounds ?: Box.at(Vec(work.center.x, work.top + dp(MobileSizing.TOOL)))
        val position = placeSelectionToolbar(work, anchor, region?.handles.orEmpty(), obstacles,
            Vec(bar.width.toFloat(), bar.height.toFloat()), dp(10).toFloat(), dp(15).toFloat())
        bar.visibility = if (position != null) VISIBLE else INVISIBLE
        if (position != null) {
            bar.translationX = position.left - bar.left
            bar.translationY = position.top - bar.top
        }
    }

    private fun advancedChoices(mode: AdvancedSelectionMode) = buildList {
        add(InkChoice(tr("controls.selectionToolbar.cancel"), "Cancel") { board.cancelAdvancedSelection() })
        if (mode == AdvancedSelectionMode.ROTATE) {
            add(InkChoice(tr("controls.selectionToolbar.selectionCenter"), "SelectionTarget") {
                board.advancedSelection?.useCenter()
                board.refreshAdvancedSelection()
            })
            add(InkChoice(tr("controls.selectionToolbar.rotationAngle"), "Rotate", click = menus::advancedSelectionAngle))
        } else {
            add(InkChoice(tr("controls.selectionToolbar.pointSymmetry"), "SelectionTarget",
                selected = mode == AdvancedSelectionMode.POINT_REFLECTION) {
                menus.startAdvancedSelection(AdvancedSelectionMode.POINT_REFLECTION)
            })
            add(InkChoice(tr("controls.selectionToolbar.axisSymmetry"), "LRSwitch",
                selected = mode == AdvancedSelectionMode.AXIS_REFLECTION) {
                menus.startAdvancedSelection(AdvancedSelectionMode.AXIS_REFLECTION)
            })
        }
        add(InkChoice(tr("controls.selectionToolbar.apply"), "CheckMark", enabled = board.advancedSelection?.canApply == true,
            click = menus::applyAdvancedSelection))
    }

    private fun attachAdvancedCommand(item: InkChoice, button: View) {
        when (item.title) {
            tr("controls.selectionToolbar.apply") -> advancedApply = button
            tr("controls.selectionToolbar.rotationAngle") -> advancedAngle = button
        }
    }

    private fun advancedStatus(value: AdvancedSelectionTransform): String = tr(when (value.mode) {
        AdvancedSelectionMode.ROTATE -> if (value.first == null) "controls.selectionToolbar.rotateHintIdle"
            else "controls.selectionToolbar.rotateHintActive"
        AdvancedSelectionMode.POINT_REFLECTION -> if (value.first == null) "controls.selectionToolbar.pointHintIdle"
            else "controls.selectionToolbar.pointHintActive"
        AdvancedSelectionMode.AXIS_REFLECTION -> when {
            value.first == null -> "controls.selectionToolbar.axisHintIdle"
            value.second == null -> "controls.selectionToolbar.axisHintFirst"
            else -> "controls.selectionToolbar.axisHintReady"
        }
    })

    private fun advancedSelectionBar(mode: AdvancedSelectionMode) {
        val bar = ui.commandBar(vertical = true)
        val buttons = ui.row()
        val captions = captionsAvailable && showToolLabels
        for (item in advancedChoices(mode)) {
            val button = ui.action(item.title, item.glyph, stacked = captions, caption = captions,
                selected = item.selected, enabled = item.enabled, action = item.click)
            attachAdvancedCommand(item, button)
            buttons.addView(button, dp(if (captions) 62 else MobileSizing.TOOL), dp(if (captions) 58 else MobileSizing.TOOL))
        }
        bar.addView(buttons)
        val hintWidth = (layout.width - (layout.margin + MobileSizing.RAIL_PADDING) * 2).coerceAtMost(280)
        advancedHint = ui.label("", 12f, ui.secondary).apply {
            maxLines = 3
            gravity = Gravity.CENTER
            setPadding(dp(6), dp(2), dp(6), dp(4))
            accessibilityLiveRegion = View.ACCESSIBILITY_LIVE_REGION_POLITE
        }
        bar.addView(advancedHint, dp(hintWidth), WRAP_CONTENT)
        floatingSelection = bar
        place(bar, Gravity.TOP or Gravity.LEFT, horizontal = 0, vertical = 0)
        syncAdvancedSelection()
    }

    private fun syncAdvancedSelection() {
        val advanced = board.advancedSelection
        if (advanced?.transform?.mode != previous?.advancedMode) {
            refresh()
            return
        }
        if (advanced == null) return
        advancedApply?.apply {
            isEnabled = advanced.canApply
            alpha = if (isEnabled) 1f else .38f
        }
        val angle = host.str("controls.selectionToolbar.angleValue", advanced.transform.degrees.roundToInt())
        advancedAngle?.tooltipText = angle
        val hint = advancedStatus(advanced.transform)
        advancedHint?.takeIf { it.text != hint }?.text = hint
        if (!board.selectionInteraction) postOnAnimation(::positionSelectionBar)
    }
}
