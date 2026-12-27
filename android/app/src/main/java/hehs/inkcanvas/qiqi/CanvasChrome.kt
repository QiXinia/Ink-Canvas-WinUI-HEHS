package hehs.inkcanvas.qiqi

import android.content.Context
import android.graphics.drawable.InsetDrawable
import android.text.TextUtils
import android.util.TypedValue
import android.view.Gravity
import android.widget.TextView
import android.view.View
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.FrameLayout
import android.widget.LinearLayout
import hehs.inkcanvas.qiqi.board.InkTool
import kotlin.math.roundToInt

/** Touch events outside the floating controls pass through to the board underneath. */
internal class CanvasChrome(context: Context) : FrameLayout(context) {
    private val host: MainActivity = context as MainActivity
    private val ui get() = host.ui
    private val board get() = host.board
    private val layout get() = host.layout
    private val menus get() = host.menus
    private fun tr(key: String) = host.str(key)
    private fun dp(value: Int) = host.dp(value)
    private var pending = false
    private var previous: Display? = null
    var collapsed = false
        private set

    private data class Display(
        val tool: InkTool, val color: Int, val undo: Boolean, val redo: Boolean,
        val page: Int, val pages: Int, val sideBoard: Boolean, val selection: Boolean, val formula: Boolean,
        val layer: Int, val layers: Int, val zoom: Int, val dirty: Boolean,
    )

    fun toggleChrome() {
        collapsed = !collapsed
        host.navigator.arrange()
        refresh(force = true)
    }

    fun refresh(force: Boolean = false) {
        if (force) previous = null
        if (pending) return
        pending = true
        postOnAnimation {
            pending = false
            val state = Display(board.tool, board.inkColor, board.canUndo, board.canRedo, board.pageIndex,
                board.pageCount, board.isSideBoard, board.hasSelection, board.selectedFormula != null, board.layerIndex, board.layerCount,
                (board.zoom * 100).roundToInt(), host.hasUnsavedBoard)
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
        removeAllViews()
        layoutDirection = ui.strings.direction
        if (collapsed) {
            val bar = ui.bar()
            bar.addView(compactButton("board.dock.tools", "ChevronUp", click = ::toggleChrome))
            place(bar, Gravity.BOTTOM or Gravity.END)
            return
        }
        buildTools(state)
        if (layout.tablet) tabletHeader(state) else phoneHeader(state)
    }

    private fun tools(state: Display): List<InkChoice> {
        val choices = mutableListOf<InkChoice>()
        fun item(key: String, glyph: String, active: Boolean = false, enabled: Boolean = true, click: () -> Unit) {
            choices += InkChoice(tr(key), glyph, active, enabled, click = click)
        }
        val cap = layout.barCapacity
        if (state.selection && layout.compactSelection) {
            item("board.toolbar.selectionOptions", "Click", active = true) { menus.selection() }
            if (cap >= 5 && state.formula) item("modules.infinite.objects.editFormula", "Edit") { editFormula() }
            else if (cap >= 5) item("board.dock.pen", "PenPalette") { menus.pickPen() }
            if (cap >= 4) item("controls.selectionToolbar.clone", "Copy") { board.duplicateSelection() }
            item("controls.selectionToolbar.deselect", "Cancel") { board.deselect() }
            item("board.toolbar.more", "More") { menus.more() }
            return choices
        }
        if (layout.tablet) {
            item("board.toolbar.select", "Click", menus.selecting || state.selection) { menus.pickSelection() }
            item("modules.infinite.command.pan", "Move", state.tool == InkTool.HAND) { menus.tool(InkTool.HAND) }
        }
        item("board.dock.pen", "PenPalette", menus.writing) { menus.pickPen() }
        if (layout.tablet || cap >= 6) {
            item("controls.boardPenPalette.highlighter", "Highlight", state.tool == InkTool.HIGHLIGHTER) {
                menus.pickHighlighter()
            }
        }
        item("board.toolbar.eraser", "EraseTool", state.tool == InkTool.ERASER) { menus.pickEraser() }
        if (!layout.tablet && cap >= 5) {
            item("board.toolbar.select", "Click", menus.selecting || state.selection) { menus.pickSelection() }
        }
        if (layout.tablet) {
            item("board.toolbar.shape", "DialShape3", menus.drawingShape) { menus.shapes() }
        }
        if (layout.tablet) {
            item("board.more.laser", "Laser", state.tool == InkTool.LASER) { menus.tool(InkTool.LASER) }
            item("board.toolbar.clear", "Delete") { menus.clear() }
            item("board.toolbar.undo", "Undo", enabled = state.undo) { board.undo() }
            item("board.toolbar.redo", "Redo", enabled = state.redo) { board.redo() }
            if (cap >= 17) item("app.module.library", "Library") { host.files.library.open() }
            if (cap >= 13) item("app.board.insertImage", "ImageExport") { host.files.chooseImage() }
            if (cap >= 14) item("app.courseware.text", "KeyboardClassic") { menus.textEditor() }
            if (cap >= 18) item("modules.infinite.objects.insertFormula", "∑") { menus.formulaEditor() }
            if (cap >= 15) item("board.toolbar.canvas", "TVMonitor") { menus.canvas() }
            if (cap >= 16) item("board.more.sideBoard", "BackgroundToggle", state.sideBoard) {
                board.toggleSideBoard()
            }
        } else if (cap >= 4) {
            item("modules.other.visualizer.toolbar.capture", "Camera") { host.capture() }
            if (cap >= 7) item("board.more.insertImage", "ImageExport") { host.files.chooseImage() }
        }
        item("board.toolbar.more", "More") { menus.more() }
        return choices
    }

    private fun buildTools(state: Display) {
        val bar = ui.bar(layout.side)
        val captions = layout.tablet && resources.configuration.fontScale < 1.35f
        val actions = tools(state)
        val visible = if (actions.size <= layout.barCapacity) actions else
            actions.take((layout.barCapacity - 1).coerceAtLeast(0)) + actions.last()
        for (item in visible) {
            val button = ui.action(item.title, item.glyph, stacked = true, caption = captions,
                selected = item.selected, enabled = item.enabled, action = item.click)
            if (item.selected && item.glyph in setOf("PenPalette", "Highlight", "DialShape3")) {
                button.badge(state.color, 10)
            }
            val hold: (() -> Unit)? = when (item.glyph) {
                "PenPalette" -> menus::pen
                "Highlight" -> menus::highlighter
                "EraseTool" -> menus::eraser
                "Click" -> menus::selection
                "Camera" -> host.files::chooseImage
                "More" -> ::toggleChrome
                else -> null
            }
            if (hold != null) button.setOnLongClickListener { hold(); true }
            bar.addView(button, dp(layout.button), dp(if (captions) 56 else 48))
        }
        place(bar, if (layout.side) Gravity.CENTER_VERTICAL or Gravity.END
            else Gravity.BOTTOM or Gravity.CENTER_HORIZONTAL)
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
        setOnLongClickListener { board.addPage(); true }
    }

    private fun phoneHeader(state: Display) {
        val slots = layout.phoneHeaderSlots()
        val header = ui.bar()
        header.addView(compactButton("board.more.file", "Folder", click = menus::file))
        if (slots.pageWidth > 0) header.addView(pageButton(state), dp(slots.pageWidth), dp(48))
        if (slots.addPage) header.addView(compactButton("board.toolbar.addPage", "Add") { board.addPage() })
        if (slots.undo) header.addView(compactButton("board.toolbar.undo", "Undo", state.undo) { board.undo() })
        if (slots.redo) header.addView(compactButton("board.toolbar.redo", "Redo", state.redo) { board.redo() })
        header.addView(compactButton("mobile.share", "Share", click = menus::share))
        place(header, Gravity.TOP or if (layout.side) Gravity.START else Gravity.CENTER_HORIZONTAL)
        if (state.selection && !layout.compactSelection) {
            val selection = ui.bar()
            selection.addView(barButton(tr("board.toolbar.selectionOptions"), "Click", selected = true, click = menus::selection))
            if (state.formula) selection.addView(compactButton("modules.infinite.objects.editFormula", "Edit", click = ::editFormula))
            selection.addView(compactButton("controls.selectionToolbar.clone", "Copy") { board.duplicateSelection() })
            selection.addView(compactButton("controls.selectionToolbar.deselect", "Cancel") { board.deselect() })
            place(selection, Gravity.TOP or Gravity.START, vertical = layout.margin + 66)
        }
    }

    private fun tabletHeader(state: Display) {
        val file = ui.bar()
        file.addView(compactButton("board.more.file", "Folder", click = menus::file))
        file.addView(compactButton("board.more.save", "Save") { host.files.export(OutputKind.BOARD) }.apply {
            isActivated = state.dirty
            if (state.dirty) badge(ui.accent, 8)
        })
        file.addView(compactButton("mobile.share", "Share", click = menus::share))
        place(file, Gravity.TOP or Gravity.START)

        if (layout.wide && (menus.writing || state.tool == InkTool.HIGHLIGHTER || menus.drawingShape)) {
            val swatches = ui.bar()
            val colors = if (state.tool == InkTool.HIGHLIGHTER) menus.highlighters else menus.palette
            val visible = colors.take(4).toMutableList()
            if (state.color !in visible) visible[3] = state.color
            for (color in visible) {
                swatches.addView(ui.swatch(color, color == state.color, diameter = 25) {
                    menus.inkColor(color)
                }, dp(48), dp(48))
            }
            place(swatches, Gravity.TOP or Gravity.START, horizontal = layout.margin + 166)
        }
        val pages = ui.bar()
        pages.addView(compactButton("board.toolbar.previousPage", "ChevronLeft", state.page > 0) {
            board.goToPage(state.page - 1)
        })
        pages.addView(pageButton(state), dp(86), dp(48))
        pages.addView(compactButton("board.toolbar.nextPage", "ChevronRight", state.page + 1 < state.pages) {
            board.goToPage(state.page + 1)
        })
        pages.addView(compactButton("board.toolbar.addPage", "Add") { board.addPage() })
        place(pages, Gravity.TOP or Gravity.CENTER_HORIZONTAL)

        val view = ui.bar()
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

        if (state.selection) {
            val selection = ui.bar()
            selection.addView(compactButton("board.toolbar.selectionOptions", "Click", click = menus::selection))
            if (state.formula) selection.addView(compactButton("modules.infinite.objects.editFormula", "Edit", click = ::editFormula))
            selection.addView(compactButton("controls.selectionToolbar.clone", "Copy") { board.duplicateSelection() })
            if (state.formula) {
                selection.addView(compactButton("controls.selectionToolbar.enlarge", "ZoomIn") { board.scaleSelection(1.25f) })
                selection.addView(compactButton("controls.selectionToolbar.shrink", "ZoomOut") { board.scaleSelection(.8f) })
            } else {
                selection.addView(compactButton("controls.selectionToolbar.thicker", "Add") { board.adjustSelectionWidth(1.25f) })
                selection.addView(compactButton("controls.selectionToolbar.thinner", "ChromeMinimize") { board.adjustSelectionWidth(.8f) })
            }
            selection.addView(compactButton("dialogs.common.delete", "Delete") { board.deleteSelection() })
            place(selection, Gravity.BOTTOM or Gravity.CENTER_HORIZONTAL, vertical = layout.margin + 76)
        }
    }
}
