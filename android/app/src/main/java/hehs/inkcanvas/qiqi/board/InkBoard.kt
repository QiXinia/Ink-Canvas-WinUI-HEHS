package hehs.inkcanvas.qiqi.board

import android.content.Context
import android.graphics.Bitmap
import android.graphics.Canvas
import android.util.AttributeSet
import android.view.KeyEvent
import android.view.MotionEvent
import android.view.View
import hehs.inkcanvas.qiqi.lab.LabBridgeProtocol
import org.json.JSONObject
import java.io.InputStream
import java.io.OutputStream
import kotlin.math.ceil
import kotlin.math.max
import kotlin.math.min
import kotlin.math.roundToInt
import kotlin.random.Random

/** The same native canvas hosts quick notes on phones and the desktop-style tablet workbench. */
class InkBoard @JvmOverloads constructor(context: Context, attrs: AttributeSet? = null) : View(context, attrs) {
    internal val editor = BoardEngine()
    private val renderer = BoardRenderer(::postInvalidateOnAnimation)
    internal fun useTransparentPaper() {
        renderer.transparentPaper = true
        inkToShape = inkToShape.copy(enabled = false)
        invalidate()
    }
    private val input = BoardInput(this, editor, renderer)
    internal var inkToShape = InkToShapeOptions()
        set(value) {
            if (field != value) input.cancel()
            field = value
        }
    internal var requireFullRegionSelection = true
    internal var multiSelect = false
        set(value) {
            if (field == value) return
            field = value
            changed()
        }
    internal fun exitMultiSelect(): Boolean {
        if (!multiSelect) return false
        multiSelect = false
        return true
    }
    internal var palmOptions = BoardPalmOptions()
        set(value) {
            if (field != value) input.cancelGestureForBack()
            field = value
        }
    internal fun cancelSelectionGesture(): Boolean = input.cancelSelectionGesture()
    internal fun cancelGestureForBack(): Boolean = input.cancelGestureForBack()
    internal val selectionInteraction get() = input.selectionInteraction
    internal val selectionToolRegion get() = input.selectionToolRegion
    internal var onSelectionVisualChanged: (() -> Unit)? = null
    internal var onAdvancedSelectionChanged: (() -> Unit)? = null
    private var advancedSelectionSession: BoardAdvancedSelection? = null
    internal val advancedSelection get() = advancedSelectionSession?.takeIf {
        it.revision == editor.revision && it.ids === editor.selection
    }

    internal fun beginAdvancedSelection(mode: AdvancedSelectionMode): Boolean {
        if ((tool != InkTool.SELECT && tool != InkTool.LASSO) || input.active) return false
        val bounds = editor.selectionBounds ?: return false
        input.cancel()
        advancedSelectionSession = BoardAdvancedSelection(mode, bounds, editor.selection, editor.revision)
        refreshAdvancedSelection()
        return true
    }

    internal fun cancelAdvancedSelection(): Boolean {
        if (advancedSelectionSession == null) return false
        advancedSelectionSession = null
        input.cancel()
        refreshAdvancedSelection()
        return true
    }

    internal fun applyAdvancedSelection(): Boolean {
        val session = advancedSelection?.takeIf { it.canApply } ?: return false
        editor.transformSelection(session.transform.matrix, scaleWidth = false)
        return editor.revision != session.revision
    }

    internal fun refreshAdvancedSelection() {
        postInvalidateOnAnimation()
        onAdvancedSelectionChanged?.invoke()
    }
    internal fun selectionInteractionChanged() { onChanged?.invoke() }
    internal val smartPreview = SmartScriptPreview(::postInvalidateOnAnimation)
    private var handwriting: BoardSmartScript? = null
    internal var smartScriptTiming: ((SmartScriptWorkTiming) -> Unit)? = null
    internal var writingOptions = InkWritingOptions.DEFAULT
    internal var useHardwarePressure = true
    internal var usePenTilt = true
    internal var smartScriptSettings = SmartScriptSettings()
        set(value) {
            if (field == value) return
            handwriting?.invalidate(clearHistory = true)
            if (value.mode == SmartScriptMode.OFF) smartPreview.clear()
            field = value
        }
    internal val density get() = resources.displayMetrics.density.coerceAtLeast(.5f)
    private val fallback get() = if (width > 0 && height > 0) Vec(width / density, height / density) else Vec(1280f, 720f)
    private val display get() = Box(0f, 0f, max(1f, width.toFloat()), max(1f, height.toFloat()))
    internal val fit get() = Affine.fit(editor.page.frame(fallback), display)
    internal val worldToScreen get() = editor.page.view.then(fit)
    private val visible get() = display.transformed(worldToScreen.inverse())

    var onChanged: (() -> Unit)? = null
    var onDrawingStarted: (() -> Unit)? = null
    var onLimitReached: (() -> Unit)? = null
    var onVideoRequested: ((ByteArray, String) -> Unit)? = null
    internal var onEditLabChart: ((BoardObject) -> Unit)? = null
    internal var onSingleShapeCommitted: (() -> Unit)? = null
    internal var repeatShape = false
        private set
    internal var polygonSides = DEFAULT_POLYGON_SIDES
        set(value) { field = value.coerceIn(POLYGON_SIDES) }
    var tool: InkTool = InkTool.PEN
        set(value) {
            if (field == value) return
            handwriting?.invalidate(clearHistory = true)
            input.cancel()
            repeatShape = false
            field = value
            cancelAdvancedSelection()
            multiSelect = false
            if (value != InkTool.SELECT && value != InkTool.LASSO) editor.deselect()
            changed()
        }
    internal fun armShape(value: InkTool, repeat: Boolean) {
        check(value.isShape)
        if (tool == value) input.cancel() else tool = value
        repeatShape = repeat
    }

    internal fun finishShape() {
        if (!repeatShape) onSingleShapeCommitted?.invoke() ?: run { tool = InkTool.PEN }
    }

    internal fun setShapeContinuous(enabled: Boolean) {
        if (tool.isShape) repeatShape = enabled
    }

    var fingerDraw = true
    var inkColor: Int = 0xff101828.toInt()
    var penWidth: Float = 3f
        set(value) {
            if (!value.isFinite()) return
            val width = value.coerceIn(.1f, 120f)
            if (field == width) return
            handwriting?.invalidate(clearHistory = true)
            field = width
        }
    var penTaper = InkTaper.TAIL
    var ellipticalNib = false
    var highlighterAlpha = 96
        set(value) { field = value.coerceIn(0, 255) }
    var washDryness = .42f
        set(value) { if (value.isFinite()) field = value.coerceIn(0f, 1f) }
    var washAngle = 44f
        set(value) { if (value.isFinite()) field = normalizeAngle(value) }
    var washFlatness = .44f
        set(value) { if (value.isFinite()) field = value.coerceIn(0f, .9f) }
    var eraserWidth = 32f
        set(value) { if (value.isFinite()) field = value.coerceIn(4f, 240f) }
    var eraseWholeStroke = true
    var speedEraser = false
    internal var eraseLasso = false
        set(value) {
            if (field == value) return
            input.cancelSelectionGesture()
            field = value
        }
    var backgroundStyle: BoardBackground
        get() = editor.page.paper
        set(value) = editor.setPaper(value)
    var gridSpacing: Float
        get() = editor.page.spacing
        set(value) = editor.setSpacing(value)
    var pageName: String
        get() = editor.page.name
        set(value) = editor.rename(value)
    val canUndo get() = editor.canUndo
    val canRedo get() = editor.canRedo
    val dirty get() = editor.dirty
    val revision get() = editor.revision
    val hasSelection get() = editor.selection.isNotEmpty()
    internal val canAdjustSelectionWidth get() = hasSelection && editor.page.elements.any {
        it is Stroke && it.id in editor.selection && it.source?.contours.isNullOrEmpty()
    }
    internal val canRecolorSelection get() = hasSelection && editor.page.elements.any {
        it.id in editor.selection && (it is Stroke || it is BoardObject && (it.kind == ObjectKind.TEXT || it.kind == ObjectKind.FORMULA))
    }
    internal val hasHandwritingSelection get() = editor.selection.isNotEmpty() && editor.page.elements.any {
        it is Stroke && it.id in editor.selection && !it.shape && it.source == null && !it.style.highlighter
    }
    val selectedText get() = editor.selectedText
    internal val selectedFormula get() = editor.selectedFormula
    internal val selectedLabChart get() = (editor.page.elements.singleOrNull { it.id in editor.selection } as? BoardObject)
        ?.takeIf { it.kind == ObjectKind.IMAGE && !it.locked && LabBridgeProtocol.looksLikeChart(it.metadata) }
    val pageCount get() = editor.file.deck.pages.size
    val pageIndex get() = editor.file.deck.index
    val layerCount get() = editor.page.layers
    val layerIndex get() = editor.page.layer
    val canClearLayer get() = editor.page.elements.any(editor.page::active)
    val zoom get() = editor.page.view.scale
    val isSideBoard get() = editor.file.inSide
    val availableBackgroundPages get() = MAX_PAGES - pageCount +
        if (editor.page.elements.isEmpty() && layerCount == 1 && pageName.isEmpty()) 1 else 0

    init {
        isFocusable = true
        isFocusableInTouchMode = true
        isClickable = true
        setWillNotDraw(false)
        editor.onChanged = ::changed
        editor.onLimitReached = { onLimitReached?.invoke() }
    }

    private fun changed() {
        if (advancedSelectionSession != null && advancedSelection == null) cancelAdvancedSelection()
        if (width > 0 && height > 0) editor.setViewport(fallback)
        postInvalidateOnAnimation()
        onChanged?.invoke()
    }

    internal fun style(tool: InkTool): InkStyle {
        val taper = when (tool) {
            InkTool.PENCIL -> InkTaper.NATURAL
            InkTool.INK_WASH -> InkTaper.INK_WASH
            InkTool.PEN -> penTaper
            else -> InkTaper.NONE
        }
        val wash = taper == InkTaper.INK_WASH
        return InkStyle(inkColor, penWidth, taper, tool == InkTool.HIGHLIGHTER, highlighterAlpha,
            elliptical = ellipticalNib && !wash && !tool.isShape,
            wash = if (wash) InkWash(washDryness, washAngle, washFlatness) else null,
            seed = if (wash) Random.nextInt(1, Int.MAX_VALUE) else 0,
            writing = if (tool.isShape) InkWritingOptions.DEFAULT else writingOptions)
    }

    fun markSaved() = editor.markSaved()
    fun undo() { input.cancel(); editor.undo() }
    fun redo() { input.cancel(); editor.redo() }
    private fun endSelectionScope() {
        input.cancel()
        cancelAdvancedSelection()
        multiSelect = false
    }

    fun clearPage() { endSelectionScope(); editor.clear(false) }
    fun clearLayer() { endSelectionScope(); editor.clear(true) }
    fun addPage() { endSelectionScope(); editor.addPage() }
    fun duplicatePage() { endSelectionScope(); editor.addPage(duplicate = true) }
    fun deletePage() { endSelectionScope(); editor.deletePage() }
    fun movePage(to: Int) { endSelectionScope(); editor.movePage(to) }
    fun goToPage(index: Int) { endSelectionScope(); editor.goTo(index) }
    fun toggleSideBoard() { endSelectionScope(); editor.toggleSideBoard() }
    fun addLayer() { endSelectionScope(); editor.addLayer() }
    fun selectLayer(index: Int) { endSelectionScope(); editor.selectLayer(index) }
    fun deleteLayer() { endSelectionScope(); editor.deleteLayer() }
    fun selectAll() {
        if (tool != InkTool.SELECT && tool != InkTool.LASSO) tool = InkTool.SELECT
        editor.selectAll()
    }
    fun invertSelection() {
        if (tool != InkTool.SELECT && tool != InkTool.LASSO) tool = InkTool.SELECT
        editor.invertSelection()
    }
    fun deselect() { multiSelect = false; editor.deselect() }
    fun deleteSelection() = editor.deleteSelection()
    fun duplicateSelection() = editor.duplicateSelection()
    fun replaceSelectedText(text: String) = editor.replaceText(text)
    fun recolorSelection(color: Int) = editor.recolorSelection(color)
    fun adjustSelectionWidth(factor: Float) = editor.setWidth(factor)

    internal fun commitInk(stroke: Stroke) {
        if (smartScriptSettings.mode == SmartScriptMode.OFF) editor.append(stroke)
        else handwriting().commit(stroke, smartScriptSettings)
    }

    internal fun finishInkGesture() { handwriting?.gestureFinished() }

    internal fun beginInkGesture() { handwriting?.gestureStarted() }

    internal fun setHandwritingPreviewForeground(visible: Boolean) = smartPreview.setForeground(visible)

    internal fun refineHandwriting(selectionOnly: Boolean, complete: (SmartScriptEditResult) -> Unit) {
        handwriting().arrange(smartScriptSettings, selectionOnly, complete)
    }

    internal fun refineSelectionStyle(style: SmartScriptStyle, complete: (SmartScriptEditResult) -> Unit) {
        handwriting().arrange(smartScriptSettings.copy(style = style), true, complete)
    }

    internal fun handwritingStyle() = handwriting?.style()

    internal fun adjustHandwritingSpacing(characters: Float?, lines: Float?, complete: (SmartScriptEditResult) -> Unit) {
        handwriting().spaceSelection(characters, lines, smartScriptSettings.optimizeCjk, complete)
    }

    internal fun handwritingSpacing() = handwriting?.spacing() ?: HandwritingSpacing.STANDARD

    private fun handwriting() = handwriting ?: BoardSmartScript(editor, { input.active }, smartScriptTiming, smartPreview::begin)
        .also { handwriting = it }

    fun rotateSelection(degrees: Float) {
        val frame = editor.selectionFrame ?: return
        val pivot = frame.transform(frame.bounds.center)
        editor.transformSelection(Affine.about(pivot, Affine.rotate(Math.toRadians(degrees.toDouble()).toFloat())))
    }

    fun scaleSelection(factor: Float) {
        val frame = editor.selectionFrame ?: return
        val pivot = frame.transform(frame.bounds.center)
        if (factor > 0 && factor.isFinite()) editor.transformSelection(Affine.about(pivot, Affine.scale(factor)))
    }

    fun resetView() {
        smartPreview.clear()
        editor.setView(Affine.IDENTITY)
    }
    fun fitAll() {
        val bounds = editor.page.elements.map { it.bounds }.reduceOrNull(Box::union)
        if (bounds == null) resetView() else {
            smartPreview.clear()
            val target = editor.page.frame(fallback)
            val scale = Affine.fit(bounds, target, .88f).scale.coerceIn(.05f, 32f)
            editor.setView(Affine.translate(bounds.center * -1f).then(Affine.scale(scale)).then(Affine.translate(target.center)))
        }
    }
    fun zoomBy(factor: Float) = zoomAround(factor, display.center)
    internal fun zoomAround(factor: Float, screen: Vec) {
        if (!factor.isFinite() || factor <= 0f) return
        smartPreview.clear()
        val ratio = (zoom * factor).coerceIn(.05f, 32f) / zoom
        editor.setView(editor.page.view.then(Affine.about(fit.inverse()(screen), Affine.scale(ratio))))
    }

    fun newDocument() {
        endSelectionScope()
        handwriting?.resetDocument()
        renderer.clear()
        editor.load(BoardFile())
    }
    fun save(output: OutputStream) = snapshot().save(output)
    fun load(input: InputStream) = load(BoardSnapshot.load(input))
    fun load(snapshot: BoardSnapshot) {
        endSelectionScope()
        handwriting?.resetDocument()
        renderer.clear()
        editor.load(snapshot.document)
    }
    fun snapshot() = BoardSnapshot(editor.file, revision, fallback)

    /** Isolate selected elements, including their affine transforms, before sharing a cropped attachment. */
    internal fun selectionSnapshot(): BoardSnapshot? {
        val ids = editor.selection
        if (ids.isEmpty()) return null
        val items = editor.page.elements.filter { it.id in ids }
        if (items.size != ids.size || items.mapTo(mutableSetOf()) { it.id } != ids) return null
        val bounds = items.map { it.bounds }.reduce(Box::union)
        val region = bounds.inflated(max(6f, max(bounds.width, bounds.height) * .05f))
        val viewport = Vec(region.width, region.height)
        val isolated = BoardPage(items, layers = editor.page.layers, paper = editor.page.paper,
            spacing = editor.page.spacing, viewport = viewport, view = Affine.translate(Vec(-region.left, -region.top)))
        return BoardSnapshot(BoardFile(Deck(listOf(isolated))), revision, viewport)
    }

    fun addImage(bytes: ByteArray): Boolean {
        val info = BoardImages.inspect(bytes)
        val area = visible
        val scale = min(area.width / info.size.x, area.height / info.size.y) * .65f
        val half = info.size * (scale / 2)
        val item = BoardObject(ObjectKind.IMAGE, Box.between(area.center - half, area.center + half),
            data = bytes.copyOf(), contentType = info.mime, name = "Image")
        return insert(item)
    }

    internal fun planLabChart(bytes: ByteArray, size: Vec, name: String, metadata: String, replacing: BoardObject?): LabImageChange? {
        val area = visible
        val half = size * (min(area.width / size.x, area.height / size.y) * .325f)
        val image = replacing?.copy(data = bytes, name = name, contentType = "image/png", metadata = metadata)
            ?: BoardObject(ObjectKind.IMAGE, Box.between(area.center - half, area.center + half), data = bytes,
                name = name, contentType = "image/png", metadata = metadata, id = "lab-${newId()}")
        return editor.planImage(image, replacing)
    }

    internal fun applyLabChart(edit: LabImageChange): Boolean {
        input.cancel()
        val inserted = editor.applyImage(edit)
        if (inserted) tool = InkTool.SELECT
        return inserted
    }

    fun addVideo(bytes: ByteArray, poster: ByteArray?, mime: String = "video/mp4", name: String = "Video"): Boolean {
        require(bytes.size in 1..MAX_MEDIA && mime.startsWith("video/"))
        val size = poster?.let { BoardImages.inspect(it).size } ?: Vec(16f, 9f)
        val area = visible
        val half = size * (min(area.width / size.x, area.height / size.y) * .32f)
        return insert(BoardObject(ObjectKind.VIDEO, Box.between(area.center - half, area.center + half),
            data = bytes.copyOf(), poster = poster?.copyOf(), contentType = mime, name = name))
    }

    private fun insert(item: BoardObject): Boolean {
        input.cancel()
        val inserted = editor.insertObject(item)
        if (inserted) tool = InkTool.SELECT
        return inserted
    }

    fun insertText(text: String, size: Float = 24f): Boolean {
        if (text.isBlank() || !size.isFinite()) return false
        val value = text.take(20_000)
        val area = visible
        val font = size.coerceIn(8f, 400f)
        val width = min(area.width * .8f, max(5f * font, value.lineSequence().maxOf { it.length } * font + font))
        val lines = value.lineSequence().sumOf { max(1, ceil(it.length * font / max(width, 1f)).toInt()) }
        val half = Vec(width * .5f, min(10_000f, max(1f, lines * .9f) * font))
        return insert(BoardObject(ObjectKind.TEXT, Box.between(area.center - half, area.center + half),
            text = value, textSize = font, color = inkColor))
    }

    internal fun putFormula(latex: String, size: Float = 32f, editing: BoardObject? = null,
                            fromAssistant: Boolean = false): Boolean {
        if (latex.length > FormulaSource.MAX_EDITABLE || latex.isBlank() || size !in 8f..400f) return false
        val area = visible
        val color = editing?.color ?: inkColor
        val drawing = FormulaDrawing(latex, size, color)
        val frame = drawing.frame(editing?.rect?.center ?: area.center,
            max(editing?.rect?.width ?: 0f, area.width * .88f).coerceAtMost(20_000f),
            max(editing?.rect?.height ?: 0f, area.height * .72f).coerceAtMost(20_000f))
        if (!frame.corners().all(Vec::valid)) return false
        if (editing != null) {
            input.cancel()
            return editor.replaceFormula(editing, latex, size, frame)
        }
        val attributes = JSONObject().put("Source", if (fromAssistant) "ai" else "manual")
            .put("CreatedAt", System.currentTimeMillis()).toString()
        return insert(BoardObject(ObjectKind.FORMULA, frame, text = latex, textSize = size,
            color = color, attributes = attributes))
    }

    fun addBackgroundPage(bytes: ByteArray) = addBackgroundPages(listOf(bytes))
    fun addBackgroundPages(images: List<ByteArray>, ink: List<String> = emptyList()): Boolean {
        if (images.isEmpty() || images.size > availableBackgroundPages) return false
        return addBackgroundPages(BackgroundPages.prepare(images, ink))
    }
    fun addBackgroundPages(prepared: BackgroundPages): Boolean {
        input.cancel()
        return editor.insertPages(prepared.pages, reuseBlank = true)
    }

    internal fun exportStrokes(activeLayerOnly: Boolean = false) = editor.exportStrokes(activeLayerOnly)
    internal fun insertStrokes(strokes: List<Stroke>): Boolean {
        input.cancel()
        val inserted = editor.insertStrokes(strokes, visible)
        if (inserted) tool = InkTool.SELECT
        return inserted
    }

    fun exportBitmap(): Bitmap = exportPageBitmap(pageIndex)
    fun exportPageBitmap(index: Int): Bitmap {
        val snap = snapshot()
        val ratio = snap.pageRatio(index)
        val longEdge = max(1600, max(width, height)).coerceAtMost(3840)
        val w = if (ratio >= 1f) longEdge else (longEdge * ratio).roundToInt().coerceAtLeast(1)
        val h = if (ratio <= 1f) longEdge else (longEdge / ratio).roundToInt().coerceAtLeast(1)
        return snap.exportPageBitmap(index, w, h)
    }

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) {
        super.onSizeChanged(w, h, oldw, oldh)
        input.cancel()
        if (w > 0 && h > 0) editor.setViewport(fallback)
    }
    override fun onDraw(canvas: Canvas) {
        super.onDraw(canvas)
        input.draw(canvas)
    }
    override fun onDetachedFromWindow() {
        handwriting?.close()
        handwriting = null
        input.cancel()
        renderer.clear()
        super.onDetachedFromWindow()
    }
    // BoardInput.finish invokes performClick only for taps, excluding drags and pinch gestures.
    @android.annotation.SuppressLint("ClickableViewAccessibility")
    override fun onTouchEvent(event: MotionEvent) = if (isEnabled) input.touch(event) else false
    override fun performClick(): Boolean {
        super.performClick()
        return true
    }
    override fun onGenericMotionEvent(event: MotionEvent): Boolean {
        if (event.actionMasked == MotionEvent.ACTION_SCROLL) {
            val steps = event.getAxisValue(MotionEvent.AXIS_VSCROLL)
            if (steps != 0f) {
                zoomAround(Math.pow(1.12, steps.toDouble()).toFloat(), Vec(event.x, event.y))
                return true
            }
        }
        return super.onGenericMotionEvent(event)
    }
    override fun onKeyDown(keyCode: Int, event: KeyEvent): Boolean {
        when {
            event.isCtrlPressed && keyCode == KeyEvent.KEYCODE_Z -> if (event.isShiftPressed) redo() else undo()
            event.isCtrlPressed && keyCode == KeyEvent.KEYCODE_Y -> redo()
            event.isCtrlPressed && keyCode == KeyEvent.KEYCODE_A -> selectAll()
            event.isCtrlPressed && keyCode == KeyEvent.KEYCODE_D -> duplicateSelection()
            event.isCtrlPressed && keyCode == KeyEvent.KEYCODE_0 -> resetView()
            keyCode == KeyEvent.KEYCODE_ESCAPE -> { input.cancel(); deselect() }
            keyCode == KeyEvent.KEYCODE_FORWARD_DEL || keyCode == KeyEvent.KEYCODE_DEL -> deleteSelection()
            keyCode == KeyEvent.KEYCODE_PAGE_DOWN -> goToPage(pageIndex + 1)
            keyCode == KeyEvent.KEYCODE_PAGE_UP -> goToPage(pageIndex - 1)
            else -> return super.onKeyDown(keyCode, event)
        }
        return true
    }
}
