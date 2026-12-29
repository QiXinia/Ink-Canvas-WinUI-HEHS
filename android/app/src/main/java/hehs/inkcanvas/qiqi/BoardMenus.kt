package hehs.inkcanvas.qiqi

import android.graphics.Color
import android.view.View
import android.view.accessibility.AccessibilityNodeInfo
import android.widget.LinearLayout
import hehs.inkcanvas.qiqi.board.BoardBackground
import hehs.inkcanvas.qiqi.board.BoardObject
import hehs.inkcanvas.qiqi.board.DEFAULT_POLYGON_SIDES
import hehs.inkcanvas.qiqi.board.InkTaper
import hehs.inkcanvas.qiqi.board.InkTool
import hehs.inkcanvas.qiqi.board.InkWritingOptions
import hehs.inkcanvas.qiqi.board.ObjectKind
import hehs.inkcanvas.qiqi.board.POLYGON_SIDES
import hehs.inkcanvas.qiqi.board.PressureCalibration
import hehs.inkcanvas.qiqi.board.PressureCurve
import hehs.inkcanvas.qiqi.board.SmartScriptMode
import hehs.inkcanvas.qiqi.board.SmartScriptSettings
import hehs.inkcanvas.qiqi.board.SmartScriptStyle
import hehs.inkcanvas.qiqi.board.Stroke
import hehs.inkcanvas.qiqi.board.StrokePathMode
import hehs.inkcanvas.qiqi.board.isHyperbola
import hehs.inkcanvas.qiqi.board.isShape
import hehs.inkcanvas.qiqi.board.needsSecondDrag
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
    private var continuousShapeChoice = false
    private var darkPaper = false
    val writing get() = board.tool in listOf(InkTool.PEN, InkTool.PENCIL, InkTool.INK_WASH)
    val selecting get() = board.tool == InkTool.SELECT || board.tool == InkTool.LASSO
    val drawingShape get() = board.tool.isShape

    init { board.onSingleShapeCommitted = ::cancelShape }

    fun cancelShape() = tool(lastPen)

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
        board.palmOptions = prefs.boardPalmOptions()
        board.requireFullRegionSelection = prefs.getBoolean("requireFullRegionSelection", true)
        board.inkToShape = prefs.inkToShapeOptions()
        board.eraseWholeStroke = prefs.getBoolean("whole", board.eraseWholeStroke)
        board.eraseLasso = prefs.getBoolean("lassoErase", false)
        board.speedEraser = prefs.getBoolean("speedEraser", false)
        board.eraserWidth = prefs.getFloat("eraser", board.eraserWidth)
        board.highlighterAlpha = prefs.getInt("opacity", board.highlighterAlpha)
        board.washDryness = prefs.getFloat("dryness", board.washDryness)
        board.washAngle = prefs.getFloat("angle", board.washAngle)
        board.washFlatness = prefs.getFloat("flatness", board.washFlatness)
        board.ellipticalNib = prefs.getBoolean("nib", board.ellipticalNib)
        board.penTaper = InkTaper.entries.firstOrNull { it.name == prefs.getString("taper", "") }
            ?: InkTaper.TAIL
        board.polygonSides = prefs.getInt("polygon-sides", DEFAULT_POLYGON_SIDES)
        board.useHardwarePressure = prefs.getBoolean("useHardwarePressure", true)
        board.usePenTilt = prefs.getBoolean("usePenTilt", true)
        board.writingOptions = InkWritingOptions(
            path = StrokePathMode.entries.getOrNull(prefs.getInt("strokePathMode", 0)) ?: StrokePathMode.SIMPLE,
            curve = PressureCurve.entries.getOrNull(prefs.getInt("pressureCurve", 0)) ?: PressureCurve.LINEAR,
            calibration = PressureCalibration(prefs.getFloat("pressureMin", 0f), prefs.getFloat("pressureMax", 1f),
                prefs.getFloat("pressureSensitivity", 1f)).normalized(),
        )
        board.smartScriptSettings = SmartScriptSettings(
            mode = SmartScriptMode.entries.firstOrNull { it.name == prefs.getString("smartScript", null) }
                ?: SmartScriptMode.OFF,
            characterSpacing = prefs.getFloat("smartScriptCharacterSpacing", 1f).takeIf(Float::isFinite)?.coerceIn(.6f, 1.8f) ?: 1f,
            lineSpacing = prefs.getFloat("smartScriptLineSpacing", 1f).takeIf(Float::isFinite)?.coerceIn(.8f, 2f) ?: 1f,
            straighten = prefs.getBoolean("smartScriptStraightenStrokes", true),
            alignLines = prefs.getBoolean("smartScriptAlignLines", true),
            optimizeCjk = prefs.getBoolean("smartScriptOptimizeCjk", true),
            style = SmartScriptStyle.entries.firstOrNull { it.name == prefs.getString("smartScriptStyle", null) }
                ?: SmartScriptStyle.NATURAL,
        )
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
            putInt("polygon-sides", board.polygonSides)
            putString("taper", board.penTaper.name)
            putBoolean("finger", board.fingerDraw)
            putBoolean("whole", board.eraseWholeStroke)
            putBoolean("lassoErase", board.eraseLasso)
            putBoolean("speedEraser", board.speedEraser)
            putFloat("eraser", board.eraserWidth)
            putInt("opacity", board.highlighterAlpha)
            putFloat("dryness", board.washDryness)
            putFloat("angle", board.washAngle)
            putFloat("flatness", board.washFlatness)
            putBoolean("nib", board.ellipticalNib)
            val writing = board.writingOptions
            putBoolean("useHardwarePressure", board.useHardwarePressure)
            putBoolean("usePenTilt", board.usePenTilt)
            putInt("strokePathMode", writing.path.ordinal)
            putInt("pressureCurve", writing.curve.ordinal)
            putFloat("pressureMin", writing.calibration.min)
            putFloat("pressureMax", writing.calibration.max)
            putFloat("pressureSensitivity", writing.calibration.sensitivity)
            val smart = board.smartScriptSettings
            putString("smartScript", smart.mode.name)
            putString("smartScriptStyle", smart.style.name)
            putFloat("smartScriptCharacterSpacing", smart.characterSpacing)
            putFloat("smartScriptLineSpacing", smart.lineSpacing)
            putBoolean("smartScriptStraightenStrokes", smart.straighten)
            putBoolean("smartScriptAlignLines", smart.alignLines)
            putBoolean("smartScriptOptimizeCjk", smart.optimizeCjk)
        }.apply()
    }

    fun tool(value: InkTool, repeatShape: Boolean = false) {
        remember()
        val style = styles[value] ?: pen
        board.inkColor = style.color
        board.penWidth = style.width
        if (value.isShape) board.armShape(value, repeatShape) else board.tool = value
        if (writing) lastPen = value
        if (selecting) lastSelect = value
        host.chrome.refresh()
    }

    fun pickPen() {
        when {
            !writing -> tool(lastPen)
            host.layout.tablet -> pen()
            else -> quickInk()
        }
    }

    fun pickHighlighter() {
        when {
            board.tool != InkTool.HIGHLIGHTER -> tool(InkTool.HIGHLIGHTER)
            host.layout.tablet -> highlighter()
            else -> quickInk()
        }
    }
    fun pickEraser() { if (board.tool == InkTool.ERASER) eraser() else tool(InkTool.ERASER) }
    fun pickSelection() { if (selecting || board.hasSelection) selection() else tool(lastSelect) }
    fun toggleMultiSelect() {
        if (!selecting) tool(lastSelect)
        board.multiSelect = !board.multiSelect
    }
    fun restoreSelectionWidth() {
        board.editor.restoreSelectionWidth(styles[lastPen]?.width ?: pen.width, inkWash.width)
    }
    fun shapeTitle(shape: InkTool): String = if (shape == InkTool.POLYGON)
        "${tr("controls.shapeMenu.polygons")} · ${tr("controls.shapeMenu.verticesFormat", board.polygonSides)}"
    else tr("controls.shape.${requireNotNull(shape.shapeLabel)}")

    private fun selectShape(shape: InkTool, repeat: Boolean) {
        tool(shape, repeatShape = repeat)
        if (repeat) host.message("${shapeTitle(shape)} · ${tr("controls.a11y.continuousDraw")}")
    }

    internal fun InkSheet.option(
        key: String, glyph: String = "", selected: Boolean = false, enabled: Boolean = true,
        color: Int? = null, click: () -> Unit
    ) = InkChoice(tr(key), glyph, selected, enabled, color) {
        dismiss()
        click()
    }

    // Opening settings must not switch drawing mode, even when a lasso selection is active.
    private inner class Brush(val kind: InkTool) {
        private val preset = styles.getValue(kind)
        private val active get() = board.tool == kind || kind == InkTool.PEN && drawingShape
        val color get() = if (active) board.inkColor else preset.color
        val width get() = if (active) board.penWidth else preset.width
        fun setColor(value: Int) {
            preset.color = value
            if (active) inkColor(value)
        }
        fun setWidth(value: Float) {
            preset.width = value
            if (active) {
                board.penWidth = value
                board.invalidate()
            }
        }
        fun draw(preview: InkSamplePreview) {
            preview.refresh(board.style(kind).copy(color = color, width = width))
        }
        fun sample() = InkSamplePreview(host, ui.dark, kind == InkTool.HIGHLIGHTER).also {
            it.contentDescription = tr("controls.penStrokePreview.name")
            it.background = ui.round(ui.card, 12)
            it.clipToOutline = true
            draw(it)
        }
    }

    private fun InkSheet.colorOptions(colors: IntArray, brush: Brush, back: (() -> Unit)?, reopenPinned: () -> Unit) {
        fun pick(color: Int) {
            brush.setColor(color)
            dismiss()
            if (pinned) reopenPinned() else back?.invoke()
        }
        fun edit(color: Int?) = editColor(color, brush.color, if (pinned) reopenPinned else back, brush::setColor)
        val marker = brush.kind == InkTool.HIGHLIGHTER
        val custom = customColors()
        val visible = if (brush.color in colors || brush.color in custom) colors else colors + brush.color
        swatches(visible, brush.color, marker = marker, click = ::pick)
        if (custom.isNotEmpty()) {
            section(tr("controls.colorPalette.custom"))
            swatches(custom.toIntArray(), brush.color, hold = { edit(it) }, marker = marker, click = ::pick)
        }
        val current = if (custom.size == 9) brush.color.takeIf { it in custom } ?: custom.first() else null
        choices(option(if (current == null) "controls.colorPalette.addCustom" else "controls.colorPalette.editCustomColors",
            if (current == null) "Add" else "Edit") { edit(current) }, columns = 1)
    }

    private fun InkSheet.widthControl(brush: Brush, preview: InkSamplePreview, target: WritingSetting? = null) {
        val widthKey = when (brush.kind) {
            InkTool.HIGHLIGHTER -> WritingSetting.MARKER_WIDTH
            InkTool.INK_WASH -> WritingSetting.WASH_WIDTH
            else -> WritingSetting.PEN_WIDTH
        }
        val maximum = if (brush.kind == InkTool.HIGHLIGHTER || brush.kind == InkTool.INK_WASH) 120 else 30
        setting(target?.key, widthKey.key) { label ->
            slider(label, brush.width.roundToInt(), 1..maximum) {
                brush.setWidth(it.toFloat())
                brush.draw(preview)
            }
        }
    }

    /** Re-tapping a phone pen keeps the page in view. A long press opens the full editor directly. */
    private fun quickInk() {
        val marker = board.tool == InkTool.HIGHLIGHTER
        val title = when (board.tool) {
            InkTool.HIGHLIGHTER -> "controls.boardPenPalette.highlighter"
            InkTool.PENCIL -> "mobile.pencil"
            InkTool.INK_WASH -> "settings.writing.section.inkWash"
            else -> "app.toolHint.pen"
        }
        host.sheet(tr(title)) {
            val brush = Brush(board.tool)
            val preview = brush.sample()
            val colors = if (marker) highlighters else palette
            val visible = if (board.inkColor in colors) colors else colors + board.inkColor
            mediaColumns({
                swatches(visible, board.inkColor, marker = marker) { inkColor(it); dismiss() }
            }, {
                if (host.layout.height >= 450) add(preview)
                widthControl(brush, preview)
            })
            divider()
            command(option("controls.boardPenPalette.inkOptionsTitle", "Settings") {
                if (marker) highlighter() else pen()
            }, opensMenu = true)
        }
    }

    fun pen() = penOptions(null)

    fun penOptions(back: (() -> Unit)?) {
        remember()
        configurePen(lastPen, back)
    }

    internal fun openWritingSetting(target: WritingSetting, back: () -> Unit) {
        when (target.editor) {
            WritingEditor.PRESSURE -> pressureSettings(back, target)
            WritingEditor.SCRIPT -> smartScript(target = target, back = back)
            WritingEditor.PEN -> configurePen(InkTool.PEN, back, target = target)
            WritingEditor.WASH -> configurePen(InkTool.INK_WASH, back, target = target)
            WritingEditor.MARKER -> highlighterOptions(back, fromSettings = true, target = target)
            WritingEditor.ERASER -> eraserOptions(back, target)
        }
    }

    private fun configurePen(kind: InkTool, back: (() -> Unit)?, pin: Boolean = false, target: WritingSetting? = null) {
        if (back == null && board.tool != kind) tool(kind)
        val brush = Brush(kind)
        host.sheet(tr("controls.boardPenPalette.inkOptionsTitle")) {
            parent(back)
            if (back == null) allowPin(pin)
            val preview = brush.sample()
            val wide = host.layout.tablet && host.layout.width >= 760 || host.layout.side && host.layout.width >= 600
            fun reopen() = configurePen(kind, back, pinned, target)
            fun InkSheet.colors() {
                val colors = if (kind == InkTool.INK_WASH) WritingSetting.WASH_COLOR else WritingSetting.PEN_COLOR
                setting(target?.key, colors.key) { label ->
                    section(label)
                    colorOptions(palette, brush, if (back != null) ::reopen else null, ::reopen)
                }
            }
            fun InkSheet.nibs() {
                nibStyles(ui, board.ellipticalNib) { slanted ->
                    board.ellipticalNib = slanted
                    brush.draw(preview)
                }
            }
            mediaColumns({
                choices(
                    option("app.toolHint.pen", "Pen", kind == InkTool.PEN) { configurePen(InkTool.PEN, back, pinned) },
                    option("mobile.pencil", "Pen", kind == InkTool.PENCIL) { configurePen(InkTool.PENCIL, back, pinned) },
                    option("settings.writing.section.inkWash", "InkWashStroke", kind == InkTool.INK_WASH) {
                        configurePen(InkTool.INK_WASH, back, pinned)
                    },
                    option("controls.boardPenPalette.highlighter", "Highlight") {
                        highlighterOptions(::reopen, fromSettings = back != null, pin = pinned)
                    }
                )
                add(preview)
                widthControl(brush, preview, target)
                if (wide && kind != InkTool.INK_WASH) nibs()
                if (!wide || kind != InkTool.PEN && kind != InkTool.INK_WASH) colors()
            }, {
                if (kind == InkTool.PEN || kind == InkTool.INK_WASH) {
                    strokeStyles(ui, if (kind == InkTool.INK_WASH) InkTaper.INK_WASH else board.penTaper) { taper ->
                        val chosen = if (taper == InkTaper.INK_WASH) InkTool.INK_WASH else InkTool.PEN
                        if (chosen == InkTool.PEN) board.penTaper = taper
                        if (kind != chosen) {
                            dismiss()
                            configurePen(chosen, back, pinned)
                        } else brush.draw(preview)
                    }
                }
                if (kind == InkTool.INK_WASH) {
                    setting(target?.key, WritingSetting.WASH_DRYNESS.key) { label ->
                        slider(label, (board.washDryness * 100).roundToInt(),
                            0..100, suffix = "%") { board.washDryness = it / 100f; brush.draw(preview) }
                    }
                    setting(target?.key, WritingSetting.WASH_FLATNESS.key) { label ->
                        slider(label, (board.washFlatness * 100).roundToInt(),
                            0..90, suffix = "%") { board.washFlatness = it / 100f; brush.draw(preview) }
                    }
                    setting(target?.key, WritingSetting.WASH_ANGLE.key) { label ->
                        slider(label, (board.washAngle.roundToInt() + 360) % 360,
                            0..359, suffix = "°") { board.washAngle = it.toFloat(); brush.draw(preview) }
                    }
                }
                if (!wide && kind != InkTool.INK_WASH) nibs()
                if (wide && (kind == InkTool.PEN || kind == InkTool.INK_WASH)) colors()
            })
        }
    }

    fun highlighter() = highlighterOptions(null)

    internal fun highlighterSettings(back: () -> Unit) = highlighterOptions(back, fromSettings = true)

    internal fun inkWashSettings(back: () -> Unit) = configurePen(InkTool.INK_WASH, back)

    private fun highlighterOptions(back: (() -> Unit)?, fromSettings: Boolean = false, pin: Boolean = false,
                                   target: WritingSetting? = null) {
        if (!fromSettings && board.tool != InkTool.HIGHLIGHTER) tool(InkTool.HIGHLIGHTER)
        host.sheet(tr("controls.boardPenPalette.highlighter")) {
            parent(back)
            if (!fromSettings) allowPin(pin)
            val brush = Brush(InkTool.HIGHLIGHTER)
            val preview = brush.sample()
            add(preview)
            widthControl(brush, preview, target)
            setting(target?.key, WritingSetting.MARKER_OPACITY.key) { label ->
                slider(label, (board.highlighterAlpha / 2.55f).roundToInt(), 0..100, suffix = "%") {
                    board.highlighterAlpha = (it * 2.55f).roundToInt()
                    brush.draw(preview)
                }
            }
            colorOptions(highlighters, brush, back.takeIf { fromSettings }) {
                highlighterOptions(back, fromSettings, pin = true)
            }
        }
    }

    fun eraser() = eraserOptions(null)

    internal val eraserModeKey get() = when {
        board.eraseLasso -> "controls.eraserPalette.lasso"
        board.eraseWholeStroke -> "controls.eraserPalette.wholeStroke"
        else -> "controls.eraserPalette.area"
    }

    fun eraserOptions(back: (() -> Unit)?, target: WritingSetting? = null) {
        if (back == null && board.tool != InkTool.ERASER) tool(InkTool.ERASER)
        host.sheet(tr("board.toolbar.eraser")) {
            parent(back)
            fun mode(key: String, glyph: String, lasso: Boolean, whole: Boolean = board.eraseWholeStroke) =
                option(key, glyph, eraserModeKey == key) {
                    board.eraseLasso = lasso
                    board.eraseWholeStroke = whole
                    savePreferences()
                    back?.invoke()
                }
            val modes = listOf(WritingSetting.STROKE_ERASE, WritingSetting.AREA_ERASE, WritingSetting.LASSO_ERASE)
            toolTiles(listOf(
                mode(WritingSetting.STROKE_ERASE.key, "EraserOverlayStroke", lasso = false, whole = true),
                mode(WritingSetting.AREA_ERASE.key, "EraserOverlayCircle", lasso = false, whole = false),
                mode(WritingSetting.LASSO_ERASE.key, "LassoErase", lasso = true)
            ), columns = 3, highlight = target?.let { modes.indexOf(it) to it.key }, icon = { glyph, tint ->
                if (glyph == "LassoErase") SelectionOutline(ui.context).apply { color = tint } else null
            })
            if (!board.eraseLasso) eraserDiameterControls(ui, board.eraserWidth, 4..240) { board.eraserWidth = it }
            if (!board.eraseLasso && !board.eraseWholeStroke) {
                toggle(tr("settings.writing.speedEraser.title"), board.speedEraser) {
                    board.speedEraser = it
                    savePreferences()
                }
            }
            onClose = ::savePreferences
            if (back == null) choices(option("board.toolbar.clear", "Delete", color = ui.danger, click = ::clear), columns = 1)
        }
    }

    private enum class ShapeCategory(val label: String, vararg val tools: InkTool) {
        LINES("controls.shapeMenu.category.linesAndCoordinates", InkTool.LINE, InkTool.DASHED_LINE,
            InkTool.DOTTED_LINE, InkTool.ARROW, InkTool.PARALLEL_LINES, InkTool.COORDINATE_BOTH,
            InkTool.COORDINATE_X, InkTool.COORDINATE_Y, InkTool.COORDINATE_FIRST_QUADRANT, InkTool.COORDINATE_3D,
            InkTool.COORDINATE_TWO_POINT),
        PLANE("controls.shapeMenu.category.plane", InkTool.RECTANGLE, InkTool.SQUARE, InkTool.CIRCLE,
            InkTool.ELLIPSE, InkTool.TRIANGLE, InkTool.CENTER_RECTANGLE, InkTool.CENTER_CIRCLE,
            InkTool.CENTER_ELLIPSE, InkTool.ELLIPSE_FOCI, InkTool.CENTER_ELLIPSE_FOCI, InkTool.DASHED_CIRCLE,
            InkTool.CENTER_DASHED_CIRCLE, InkTool.RIGHT_TRIANGLE, InkTool.DIAMOND, InkTool.PARALLELOGRAM,
            InkTool.TRAPEZOID, InkTool.SECTOR),
        CURVES("controls.shapeMenu.category.curves", InkTool.HYPERBOLA, InkTool.HYPERBOLA_FOCI,
            InkTool.HYPERBOLA_ASYMPTOTES, InkTool.HYPERBOLA_FOCI_ASYMPTOTES, InkTool.PARABOLA_VERTICAL,
            InkTool.PARABOLA_HORIZONTAL, InkTool.PARABOLA_VERTICAL_FOCUS, InkTool.PARABOLA_HORIZONTAL_FOCUS),
        SOLIDS("controls.shapeMenu.category.solids", InkTool.CYLINDER, InkTool.CONE, InkTool.CONE_FRUSTUM,
            InkTool.SPHERE, InkTool.HEMISPHERE, InkTool.CUBOID, InkTool.CUBE, InkTool.TRIANGULAR_PRISM,
            InkTool.PENTAGONAL_PRISM, InkTool.HEXAGONAL_PRISM, InkTool.TETRAHEDRON, InkTool.SQUARE_PYRAMID,
            InkTool.TRIANGULAR_FRUSTUM, InkTool.SQUARE_FRUSTUM, InkTool.PENTAGONAL_FRUSTUM,
            InkTool.HEXAGONAL_FRUSTUM),
        EXTRA("controls.shapeMenu.extensions", InkTool.ROUNDED_RECTANGLE, InkTool.SUPER_ROUNDED_RECTANGLE,
            InkTool.ROUNDED_RECTANGLE_RING, InkTool.SQUARE_GRID, InkTool.RULED_LINES, InkTool.TABLE_GRID,
            InkTool.POLAR_GRID, InkTool.NUMBER_LINE, InkTool.ISOSCELES_TRIANGLE, InkTool.EQUILATERAL_TRIANGLE,
            InkTool.RIGHT_TRAPEZOID, InkTool.CIRCULAR_ARC, InkTool.CIRCULAR_SEGMENT, InkTool.POLYGON),
    }

    private fun savedShapeCategory(): Int {
        val current = host.preferences.getString("shape-category", null)
        return ShapeCategory.entries.indexOfFirst { it.name == current }
    }

    private fun saveShapeCategory(index: Int) {
        host.preferences.edit().putString("shape-category", ShapeCategory.entries.getOrNull(index)?.name).apply()
    }

    private var quickCategory = -1

    fun shapes() {
        quickCategory = if (drawingShape) ShapeCategory.entries.indexOfFirst { board.tool in it.tools } else -1
        if (drawingShape) continuousShapeChoice = board.repeatShape
        showQuickShapes()
    }

    private fun showQuickShapes() {
        val categories = ShapeCategory.entries
        val symbols = listOf(InkTool.LINE, InkTool.RECTANGLE, InkTool.PARABOLA_VERTICAL, InkTool.CUBOID, InkTool.SQUARE_GRID)
        val favorites = arrayOf(InkTool.LINE, InkTool.ARROW, InkTool.DASHED_LINE, InkTool.RECTANGLE,
            InkTool.CIRCLE, InkTool.TRIANGLE, InkTool.ELLIPSE, InkTool.SQUARE, InkTool.ROUNDED_RECTANGLE,
            InkTool.COORDINATE_BOTH, InkTool.PARABOLA_VERTICAL, InkTool.CUBOID)
        host.sheet(tr("board.toolbar.shape")) {
            hideHeader()
            anchor = if (host.chrome.usesTopWriting) SheetAnchor.TOP_TOOLS else SheetAnchor.TOOLS
            alignWith = host.chrome.shapeAnchor
            preferredWidth = 352
            val navigation = InkGrid(host, 7, 44, spacingDp = 2).apply { layoutDirection = ui.strings.direction }
            val gridHost = ui.row(vertical = true)
            fun updateGrid() {
                for (index in categories.indices) navigation.getChildAt(index).apply {
                    isSelected = index == quickCategory
                    background = ui.clickable(if (isSelected) ui.highlight else Color.TRANSPARENT, 7)
                }
                val items = categories.getOrNull(quickCategory)?.tools ?: favorites
                gridHost.removeAllViews()
                gridHost.addView(shapeGrid(items, named = false, ::showQuickShapes), -1, -2)
                updateSize()
            }
            for ((index, category) in categories.withIndex()) {
                navigation.addView(ui.action(tr(category.label), "", caption = false) {
                    quickCategory = if (quickCategory == index) -1 else index
                    saveShapeCategory(quickCategory)
                    updateGrid()
                }.apply { addView(BoardShapePreview(host, symbols[index], ui.secondary), host.dp(27), host.dp(25)) })
            }
            val repeatName = tr("controls.a11y.continuousDraw")
            navigation.addView(ui.action(repeatName, "Pin", caption = false) {}.apply {
                foreground = ui.round(ui.border, 0).apply { setSize(host.dp(1), host.dp(24)) }
                foregroundGravity = android.view.Gravity.START or android.view.Gravity.CENTER_VERTICAL
                fun mark() {
                    isSelected = if (drawingShape) board.repeatShape else continuousShapeChoice
                    background = ui.clickable(if (isSelected) ui.highlight else Color.TRANSPARENT, 7)
                    if (android.os.Build.VERSION.SDK_INT >= 30) stateDescription = if (isSelected) repeatName else null
                }
                setOnClickListener {
                    setShapeContinuous(!isSelected)
                    mark()
                }
                mark()
            })
            navigation.addView(ui.action(tr("controls.shapeMenu.chooseLibrary"), "Library", caption = false) {
                if (quickCategory >= 0) saveShapeCategory(quickCategory)
                dismiss()
                shapeLibrary()
            })
            // Keep category targets at the toolbar edge when a section gains another row.
            if (anchor == SheetAnchor.TOP_TOOLS) add(navigation)
            add(gridHost)
            if (anchor != SheetAnchor.TOP_TOOLS) add(navigation)
            updateGrid()
        }
    }

    private fun shapeLibrary() {
        val categories = ShapeCategory.entries
        host.sheet(tr("controls.shapeMenu.chooseLibrary")) {
            parent(::showQuickShapes)
            if (host.layout.tablet) preferredWidth = 620
            pickerTabs(categories.map { tr(it.label) }, savedShapeCategory().coerceAtLeast(0),
                toolbar = { shapeStyleControls() }, contentFor = { shapeGrid(categories[it].tools, named = true, ::shapeLibrary) },
                changed = ::saveShapeCategory)
        }
    }

    private fun setShapeContinuous(enabled: Boolean) {
        continuousShapeChoice = enabled
        board.setShapeContinuous(enabled)
        host.chrome.refresh()
    }

    @Suppress("UseSwitchCompatOrMaterialCode")
    private fun InkSheet.shapeStyleControls() {
        val brush = Brush(InkTool.PEN)
        if (drawingShape) section(shapeTitle(board.tool))
        val compact = host.layout.panelWidth < 300 || host.resources.configuration.fontScale >= 1.4f
        val controls = ui.row(vertical = compact)
        val colors = ui.row()
        fun showColors() {
            colors.removeAllViews()
            val quick = palette.take(3).toMutableList()
            if (brush.color !in quick) quick[quick.lastIndex] = brush.color
            for (color in quick) colors.addView(ui.swatch(color, brush.color == color, diameter = 23) {
                brush.setColor(color)
                showColors()
            }, host.dp(46), host.dp(48))
            colors.addView(ui.action(tr("controls.colorPalette.penColors"), "More", caption = false) {
                dismiss()
                shapeColors()
            }, host.dp(46), host.dp(48))
        }
        showColors()
        controls.addView(colors)
        val continuous = android.widget.Switch(host).apply {
            text = tr("controls.a11y.continuousDraw")
            textSize = 13f
            maxLines = 2
            setTextColor(ui.text)
            minimumHeight = host.dp(48)
            setPaddingRelative(host.dp(6), 0, host.dp(6), 0)
            switchPadding = host.dp(7)
            isChecked = if (drawingShape) board.repeatShape else continuousShapeChoice
            setOnCheckedChangeListener { _, enabled -> setShapeContinuous(enabled) }
        }
        controls.addView(continuous, if (compact) LinearLayout.LayoutParams(-1, -2)
            else LinearLayout.LayoutParams(0, -2, 1f))
        add(controls)
        slider(tr("controls.boardPenPalette.penWidth"), brush.width.roundToInt(), 1..30, inline = true) {
            brush.setWidth(it.toFloat())
        }
    }

    private fun shapeColors() {
        host.sheet(tr("controls.colorPalette.penColors")) {
            parent(::shapeLibrary)
            colorOptions(palette, Brush(InkTool.PEN), ::shapeLibrary, ::shapeColors)
        }
    }

    private fun View.continuousAction(action: () -> Unit) {
        val description = tr("controls.a11y.continuousDraw")
        setOnLongClickListener { action(); true }
        accessibilityDelegate = object : View.AccessibilityDelegate() {
            override fun onInitializeAccessibilityNodeInfo(host: View, info: AccessibilityNodeInfo) {
                super.onInitializeAccessibilityNodeInfo(host, info)
                info.addAction(AccessibilityNodeInfo.AccessibilityAction(AccessibilityNodeInfo.ACTION_LONG_CLICK, description))
            }
        }
    }

    private fun InkSheet.shapeGrid(tools: Array<out InkTool>, named: Boolean, back: () -> Unit): View {
        val grid = InkGrid(host, if (named) 5 else 6, if (named) 88 else 48, spacingDp = 4).apply {
            layoutDirection = ui.strings.direction
            setPadding(0, host.dp(4), 0, 0)
        }
        for (shape in tools) {
            val name = if (shape == InkTool.POLYGON) tr("controls.shapeMenu.polygons") else shapeTitle(shape)
            val selected = board.tool == shape
            fun choose(repeat: Boolean) {
                dismiss()
                if (shape == InkTool.POLYGON) polygonOptions(repeat, back) else selectShape(shape, repeat)
            }
            val button = ui.action(name, "", stacked = named, caption = named, selected = selected, tinted = true,
                action = { choose(continuousShapeChoice) }).apply {
                if (named) (getChildAt(0) as android.widget.TextView).maxLines = 2
                addView(BoardShapePreview(host, shape, if (selected) ui.accent else ui.text, board.polygonSides), 0,
                    LinearLayout.LayoutParams(host.dp(42), host.dp(30)))
                val hint = when (shape) {
                    InkTool.CUBE -> "controls.shapeMenu.hintCube"
                    InkTool.COORDINATE_TWO_POINT -> "controls.shapeMenu.hintCoordinateTwoPoint"
                    InkTool.SQUARE_PYRAMID -> "controls.shapeMenu.hintSquarePyramid"
                    else -> if (shape.needsSecondDrag && !shape.isHyperbola) "controls.shapeMenu.hintTwoStrokeSolid"
                        else "controls.shapeMenu.hintDefault"
                }
                tooltipText = tr("controls.shapeMenu.tooltipFormat", name, tr(hint))
                if (android.os.Build.VERSION.SDK_INT >= 30 && selected && board.repeatShape)
                    stateDescription = tr("controls.a11y.continuousDraw")
                continuousAction { choose(true) }
            }
            grid.addView(button)
        }
        return grid
    }

    private fun polygonOptions(repeat: Boolean, back: () -> Unit) {
        host.sheet(tr("controls.shapeMenu.polygons")) {
            parent(back)
            val grid = InkGrid(host, 5, 56, spacingDp = 4).apply { layoutDirection = ui.strings.direction }
            for (sides in POLYGON_SIDES) {
                val name = tr("controls.shapeMenu.verticesFormat", sides)
                val selected = board.tool == InkTool.POLYGON && board.polygonSides == sides
                fun pick(continuous: Boolean) {
                    board.polygonSides = sides
                    dismiss()
                    selectShape(InkTool.POLYGON, continuous)
                }
                grid.addView(ui.action(name, "", stacked = true, selected = selected, tinted = true, action = { pick(repeat) }).apply {
                    addView(BoardShapePreview(host, InkTool.POLYGON, if (selected) ui.accent else ui.text, sides), 0,
                        android.widget.LinearLayout.LayoutParams(host.dp(38), host.dp(30)))
                    tooltipText = tr("controls.shapeMenu.tooltipFormat", name, tr("controls.shapeMenu.hintDefault"))
                    continuousAction { pick(true) }
                })
            }
            add(grid)
        }
    }

    fun clear() = host.confirm(tr("board.sideBoard.clearCurrentPage"), tr("board.toolbar.clear")) {
        if (host.preferences.getBoolean("clearSaveInk", false) && board.canClearLayer) {
            val snapshot = board.snapshot()
            host.task("app.board.snapshotFailed", { LocalBoardStore(host.filesDir).checkpoint(snapshot) }) {
                if (board.revision == snapshot.revision) board.clearPage()
            }
        } else board.clearPage()
    }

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
            lateinit var multi: LinearLayout
            fun updateMulti() {
                val active = board.multiSelect
                val tint = if (active) ui.accent else ui.text
                multi.isSelected = active
                multi.background = ui.clickable(if (active) ui.highlight else ui.card)
                for (i in 0 until multi.childCount) (multi.getChildAt(i) as? android.widget.TextView)?.setTextColor(tint)
            }
            add(selectionModeControls(ui, tr("controls.selectionPalette.rectangle"), tr("controls.selectionPalette.lasso"),
                board.tool) { tool(it); updateMulti() })
            multi = ui.action(tr("controls.selectionPalette.multiSelect"), "MultiselectLtr", tinted = true) {
                toggleMultiSelect()
                updateMulti()
            }.apply { tooltipText = tr("controls.selectionPalette.multiSelectHint") }
            updateMulti()
            add(multi)
            toggle(tr("settings.canvas.fullRegion.title"), board.requireFullRegionSelection) { enabled ->
                board.requireFullRegionSelection = enabled
                host.preferences.edit().putBoolean("requireFullRegionSelection", enabled).apply()
            }
            val selected = board.editor.selection
            val elements = board.editor.page.elements
            add(selectionActionStrip(ui, buildList {
                add(option("controls.selectionPalette.selectAll", "Select") { board.selectAll() })
                add(option("controls.selectionPalette.invert", "LRSwitch") { board.invertSelection() })
                add(option("modules.infinite.command.pan", "Move") { tool(InkTool.HAND) })
                if (selected.isNotEmpty()) {
                    add(option("controls.selectionToolbar.clone", "Copy") { board.duplicateSelection() })
                    add(option("controls.selectionToolbar.deselect", "Cancel") { board.deselect() })
                    add(option("dialogs.common.delete", "Delete", color = ui.danger) { board.deleteSelection() })
                }
            }))
            if (selected.isNotEmpty()) {
                val chosen = elements.filter { it.id in selected }
                val formula = board.selectedFormula
                val labChart = board.selectedLabChart
                val widthEditable = board.canAdjustSelectionWidth
                if (board.selectedText != null || formula != null || labChart != null) {
                    val key = if (formula == null) "modules.infinite.command.editObject" else "modules.infinite.objects.editFormula"
                    command(option(key, "Edit") {
                        when {
                            labChart != null -> host.features.openLab(labChart)
                            formula != null -> formulaEditor(formula)
                            else -> textEditor(editing = true)
                        }
                    }, opensMenu = true)
                }
                val groups = buildList {
                    if (board.hasHandwritingSelection) add(option("controls.selectionToolbar.smartScript", "Assistant") {
                        smartScript(selected = true, back = ::selection)
                    })
                    add(option("controls.selectionToolbar.transform", "Switch") { selectionTransform(widthEditable) })
                    add(option("controls.selectionToolbar.more", "More") {
                        val rearrange = elements.any { it.id !in selected && board.editor.page.active(it) }
                        val recolor = chosen.any { it is Stroke || it is BoardObject &&
                            (it.kind == ObjectKind.TEXT || it.kind == ObjectKind.FORMULA) }
                        selectionMore(rearrange, if (recolor) palette + customColors() else null)
                    })
                }
                toolTiles(groups, columns = groups.size)
            }
        }
    }
}
