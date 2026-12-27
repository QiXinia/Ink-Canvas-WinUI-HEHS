package hehs.inkcanvas.qiqi

import android.graphics.Color
import hehs.inkcanvas.qiqi.board.BoardBackground
import hehs.inkcanvas.qiqi.board.InkTaper
import hehs.inkcanvas.qiqi.board.InkTool
import kotlin.math.roundToInt

internal class BoardMenus(internal val host: MainActivity) {
    internal val board get() = host.board
    internal val ui get() = host.ui
    internal val files get() = host.files
    internal fun tr(key: String, vararg args: Any) = host.str(key, *args)
    internal val palette = intArrayOf(
        0xff172235.toInt(), 0xff0067c0.toInt(), 0xffd13438.toInt(), 0xff1c8b50.toInt(),
        0xff9651ba.toInt(), 0xfffa8c16.toInt(), 0xff008eaa.toInt(), 0xffffd335.toInt(),
        0xff8c5c42.toInt(), 0xffe8528c.toInt(), 0xff738195.toInt(), Color.WHITE
    )
    internal val highlighters = intArrayOf(
        0xffffdf32.toInt(), 0xffff8c00.toInt(), 0xfff64d9c.toInt(), 0xff3fd169.toInt(),
        0xff1acddc.toInt(), 0xff1877ff.toInt(), 0xffad5aff.toInt(), 0xffed3434.toInt()
    )
    private data class Pen(var color: Int, var width: Float)
    private val pen = Pen(palette[0], 3f)
    private val pencil = Pen(palette[0], 2f)
    private val inkWash = Pen(palette[0], 24f)
    private val marker = Pen(highlighters[0], 24f)
    private val styles = mapOf(InkTool.PEN to pen, InkTool.PENCIL to pencil,
        InkTool.INK_WASH to inkWash, InkTool.HIGHLIGHTER to marker)
    private var lastPen = InkTool.PEN
    private var lastSelect = InkTool.SELECT
    private var darkPaper = false
    val writing get() = board.tool in listOf(InkTool.PEN, InkTool.PENCIL, InkTool.INK_WASH)
    val selecting get() = board.tool == InkTool.SELECT || board.tool == InkTool.LASSO
    val drawingShape get() = board.tool in listOf(InkTool.LINE, InkTool.RECTANGLE, InkTool.ELLIPSE,
        InkTool.TRIANGLE, InkTool.ARROW)

    private fun remember() {
        if (writing) lastPen = board.tool
        if (selecting) lastSelect = board.tool
        val style = styles[board.tool] ?: if (drawingShape) pen else return
        style.color = board.inkColor
        style.width = board.penWidth
    }

    fun paperChanged() {
        val dark = board.backgroundStyle == BoardBackground.BLACK || board.backgroundStyle == BoardBackground.GREEN
        if (dark == darkPaper) return
        val from = if (dark) palette.first() else Color.WHITE
        val to = if (dark) Color.WHITE else palette.first()
        darkPaper = dark
        for (style in listOf(pen, pencil, inkWash)) if (style.color == from) style.color = to
        if (board.inkColor == from && board.tool != InkTool.HIGHLIGHTER) board.inkColor = to
    }

    fun restorePreferences() {
        val prefs = host.preferences
        for ((tool, style) in styles) {
            style.color = prefs.getInt("color-${tool.name}", style.color)
            style.width = prefs.getFloat("width-${tool.name}", style.width)
        }
        board.fingerDraw = prefs.getBoolean("finger", true)
        board.eraseWholeStroke = prefs.getBoolean("whole", board.eraseWholeStroke)
        board.eraserWidth = prefs.getFloat("eraser", board.eraserWidth)
        board.highlighterAlpha = prefs.getInt("opacity", board.highlighterAlpha)
        board.washDryness = prefs.getFloat("dryness", board.washDryness)
        board.washAngle = prefs.getFloat("angle", board.washAngle)
        board.washFlatness = prefs.getFloat("flatness", board.washFlatness)
        board.ellipticalNib = prefs.getBoolean("nib", board.ellipticalNib)
        board.penTaper = InkTaper.entries.firstOrNull { it.name == prefs.getString("taper", "") }
            ?: InkTaper.TAIL
        board.tool = styles.keys.firstOrNull {
            it != InkTool.HIGHLIGHTER && it.name == prefs.getString("pen", "")
        } ?: InkTool.PEN
        lastPen = board.tool
        board.inkColor = styles.getValue(board.tool).color
        board.penWidth = styles.getValue(board.tool).width
    }

    fun savePreferences() {
        remember()
        host.preferences.edit().apply {
            for ((tool, style) in styles) {
                val neutral = darkPaper && tool != InkTool.HIGHLIGHTER && style.color == Color.WHITE
                putInt("color-${tool.name}", if (neutral) palette.first() else style.color)
                putFloat("width-${tool.name}", style.width)
            }
            putString("pen", lastPen.name)
            putString("taper", board.penTaper.name)
            putBoolean("finger", board.fingerDraw)
            putBoolean("whole", board.eraseWholeStroke)
            putFloat("eraser", board.eraserWidth)
            putInt("opacity", board.highlighterAlpha)
            putFloat("dryness", board.washDryness)
            putFloat("angle", board.washAngle)
            putFloat("flatness", board.washFlatness)
            putBoolean("nib", board.ellipticalNib)
        }.apply()
    }

    fun tool(value: InkTool) {
        remember()
        val style = styles[value] ?: pen
        board.inkColor = style.color
        board.penWidth = style.width
        board.tool = value
        if (writing) lastPen = value
        if (selecting) lastSelect = value
        host.chrome.refresh()
    }

    fun pickPen() { if (writing) pen() else tool(lastPen) }
    fun pickHighlighter() { if (board.tool == InkTool.HIGHLIGHTER) highlighter() else tool(InkTool.HIGHLIGHTER) }
    fun pickEraser() { if (board.tool == InkTool.ERASER) eraser() else tool(InkTool.ERASER) }
    fun pickSelection() { if (selecting || board.hasSelection) selection() else tool(lastSelect) }

    internal fun InkSheet.option(
        key: String, glyph: String = "", selected: Boolean = false, enabled: Boolean = true,
        color: Int? = null, click: () -> Unit
    ) = InkChoice(tr(key), glyph, selected, enabled, color) {
        dismiss()
        click()
    }

    private fun InkSheet.colorOptions(colors: IntArray) {
        swatches(colors, board.inkColor) { inkColor(it); dismiss() }
        val custom = customColors()
        if (custom.isNotEmpty()) {
            section(tr("controls.colorPalette.custom"))
            swatches(custom.toIntArray(), board.inkColor, hold = { editColor(it) }) { inkColor(it); dismiss() }
        }
        val edit = if (custom.size == 9) board.inkColor.takeIf { it in custom } ?: custom.first() else null
        choices(option(if (edit == null) "controls.colorPalette.addCustom" else "controls.colorPalette.editCustomColors",
            if (edit == null) "Add" else "Edit") { editColor(edit) }, columns = 1)
    }

    private fun sample() = InkSamplePreview(host).also {
        it.contentDescription = tr("controls.penStrokePreview.name")
        it.background = ui.round(ui.card, 12)
        it.clipToOutline = true
        it.refresh(board)
    }

    fun pen() {
        if (!writing) tool(lastPen)
        host.sheet(tr("controls.boardPenPalette.inkOptionsTitle")) {
            val preview = sample()
            columns({
                choices(
                    option("app.toolHint.pen", "Pen", board.tool == InkTool.PEN) { tool(InkTool.PEN); pen() },
                    option("mobile.pencil", "PenPalette", board.tool == InkTool.PENCIL) { tool(InkTool.PENCIL); pen() },
                    option("settings.writing.section.inkWash", "PenPalette", board.tool == InkTool.INK_WASH) {
                        tool(InkTool.INK_WASH); pen()
                    },
                    option("controls.boardPenPalette.highlighter", "Highlight") { highlighter() }
                )
                add(preview)
                slider(tr("controls.boardPenPalette.penWidth"), board.penWidth.roundToInt(),
                    if (board.tool == InkTool.INK_WASH) 1..120 else 1..30) {
                    board.penWidth = it.toFloat()
                    preview.refresh(board)
                }
                section(tr("controls.colorPalette.penColors"))
                colorOptions(palette)
            }, {
                if (board.tool == InkTool.INK_WASH) {
                    slider(tr("settings.writing.inkWashDryness.title"), (board.washDryness * 100).roundToInt(),
                        0..100) { board.washDryness = it / 100f; preview.refresh(board) }
                    slider(tr("settings.writing.inkWashFlatness.title"), (board.washFlatness * 100).roundToInt(),
                        0..90) { board.washFlatness = it / 100f; preview.refresh(board) }
                    slider(tr("settings.writing.inkWashAngle.title"), (board.washAngle.roundToInt() + 360) % 360,
                        0..359) { board.washAngle = it.toFloat(); preview.refresh(board) }
                } else if (board.tool == InkTool.PEN) {
                    section(tr("controls.penPalette.inkStyle"))
                    val styles = listOf("none", "tail", "velocity", "smooth", "soft", "natural", "calligraphy")
                    choices(styles.mapIndexed { index, name ->
                        val style = InkTaper.entries[index]
                        option("settings.inkOptions.style.$name", selected = board.penTaper == style) {
                            board.penTaper = style
                            pen()
                        }
                    })
                }
                if (board.tool != InkTool.INK_WASH) {
                    section(tr("controls.penPalette.nib"))
                    choices(
                        option("controls.penPalette.round", selected = !board.ellipticalNib) {
                            board.ellipticalNib = false
                            pen()
                        },
                        option("controls.penPalette.slantedEllipse", selected = board.ellipticalNib) {
                            board.ellipticalNib = true
                            pen()
                        }
                    )
                }
            })
        }
    }

    fun highlighter() {
        if (board.tool != InkTool.HIGHLIGHTER) tool(InkTool.HIGHLIGHTER)
        host.sheet(tr("controls.boardPenPalette.highlighter")) {
            val preview = sample()
            add(preview)
            slider(tr("controls.boardPenPalette.highlighterWidth"), board.penWidth.roundToInt(), 1..120) {
                board.penWidth = it.toFloat()
                preview.refresh(board)
            }
            slider(tr("controls.boardPenPalette.highlighterOpacity"),
                (board.highlighterAlpha / 2.55f).roundToInt(), 0..100) {
                board.highlighterAlpha = (it * 2.55f).roundToInt()
                preview.refresh(board)
            }
            colorOptions(highlighters)
        }
    }

    fun eraser() {
        if (board.tool != InkTool.ERASER) tool(InkTool.ERASER)
        host.sheet(tr("board.toolbar.eraser")) {
            choices(
                option("controls.eraserPalette.wholeStroke", "StrokeErase2", board.eraseWholeStroke) {
                    board.eraseWholeStroke = true
                },
                option("controls.eraserPalette.area", "EraseTool", !board.eraseWholeStroke) {
                    board.eraseWholeStroke = false
                }
            )
            slider(tr("controls.eraserPalette.diameter"), board.eraserWidth.roundToInt(),
                4..240) { board.eraserWidth = it.toFloat() }
            choices(option("board.toolbar.clear", "Delete", color = ui.danger, click = ::clear), columns = 1)
        }
    }

    fun shapes() {
        host.sheet(tr("board.toolbar.shape")) {
            val shapes = listOf(
                Triple(InkTool.LINE, "controls.shape.line", "╱"),
                Triple(InkTool.ARROW, "controls.shape.arrow", "↗"),
                Triple(InkTool.RECTANGLE, "app.snap.rectangle", "▭"),
                Triple(InkTool.ELLIPSE, "modules.geometry.coreLabels.ellipse", "◯"),
                Triple(InkTool.TRIANGLE, "controls.shape.triangle", "△")
            )
            choices(shapes.map { (shape, title, symbol) ->
                option(title, symbol, board.tool == shape) { tool(shape) }
            } + option("app.courseware.text", "KeyboardClassic") { textEditor() }
                + option("modules.infinite.objects.insertFormula", "∑") { formulaEditor() })
        }
    }

    fun clear() = host.confirm(tr("board.sideBoard.clearCurrentPage"), tr("board.toolbar.clear"), board::clearPage)

    fun textEditor(editing: Boolean = false, shared: String = "") {
        host.sheet(tr("modules.infinite.command.textBox")) {
            val field = input(if (editing) board.selectedText.orEmpty() else shared,
                tr("app.courseware.text"), singleLine = false)
            field.filters = arrayOf(android.text.InputFilter.LengthFilter(20_000))
            var fontSize = 24f
            if (!editing) slider(tr("board.object.fontSize"), 24, 12..96) { fontSize = it.toFloat() }
            choices(InkChoice(tr("board.common.confirm"), "CheckMark", color = ui.accent) {
                val text = field.text.toString().trim()
                if (text.isBlank()) field.error = tr("app.courseware.text")
                else {
                    dismiss()
                    if (editing) board.replaceSelectedText(text) else board.insertText(text, fontSize)
                }
            }, columns = 1)
        }
    }

    fun selection() {
        host.sheet(tr("board.toolbar.selectionOptions")) {
            if (board.hasSelection) {
                val formula = board.selectedFormula
                choices(
                    option("controls.selectionToolbar.deselect", "Cancel") { board.deselect() },
                    option("controls.selectionToolbar.clone", "Copy") { board.duplicateSelection() },
                    option(if (formula == null) "modules.infinite.command.editObject" else "modules.infinite.objects.editFormula",
                        "Edit", enabled = board.selectedText != null || formula != null) {
                        if (formula == null) textEditor(editing = true) else formulaEditor(formula)
                    },
                    option("dialogs.common.delete", "Delete", color = ui.danger) { board.deleteSelection() }
                )
            }
            choices(
                option("controls.selectionPalette.rectangle", "Click", board.tool == InkTool.SELECT) {
                    tool(InkTool.SELECT)
                },
                option("controls.selectionPalette.lasso", "PointerHand", board.tool == InkTool.LASSO) {
                    tool(InkTool.LASSO)
                },
                option("controls.selectionPalette.selectAll", "SelectAll") { board.selectAll() },
                option("modules.infinite.command.pan", "Move", board.tool == InkTool.HAND) { tool(InkTool.HAND) }
            )
            if (board.hasSelection) {
                section(tr("board.toolbar.selected"))
                if (board.selectedFormula == null) choices(
                    option("controls.selectionToolbar.thicker", "Add") { board.adjustSelectionWidth(1.25f) },
                    option("controls.selectionToolbar.thinner", "ChromeMinimize") { board.adjustSelectionWidth(.8f) }
                )
                choices(
                    option("modules.infinite.command.zoomIn", "ZoomIn") { board.scaleSelection(1.25f) },
                    option("modules.infinite.command.zoomOut", "ZoomOut") { board.scaleSelection(.8f) },
                    option("controls.selectionToolbar.bringToFront", "ChevronUp") { board.bringSelectionToFront() },
                    option("controls.selectionToolbar.sendToBack", "ChevronDown") { board.sendSelectionToBack() },
                    option("controls.pdfOrganizer.rotate", "Rotate") { board.rotateSelection(90f) }
                )
                swatches(palette + customColors(), Color.TRANSPARENT) { board.recolorSelection(it); dismiss() }
            }
        }
    }
}
