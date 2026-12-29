package hehs.inkcanvas.qiqi.board

import android.graphics.Canvas
import android.os.SystemClock

/**
 * One recognition session per board. No classification runs on normal move packets. The original
 * brush stays live until the dwell succeeds, and is kept intact for undo while the user refines.
 */
internal class BoardShapeHold(private val board: InkBoard) {
    private data class Recent(val stroke: Stroke, val trace: List<Vec>)
    private class Trace(val page: BoardPage, val screen: Affine, val style: InkStyle,
                        val options: InkToShapeOptions, first: Vec, time: Long) {
        val points = arrayListOf(first)
        var endpoint = first
        var endpointTime = time
        var due = 0L
        var tried = false
    }
    private class Preview(val shape: FittedShape, val anchor: Vec, val sources: List<Stroke>,
                          val page: BoardPage, val style: InkStyle) {
        var pointer = anchor
        var samples = emptyList<List<Sample>>()
    }

    private val editor get() = board.editor
    private val recent = ArrayDeque<Recent>()
    private var trace: Trace? = null
    private var preview: Preview? = null
    private var timerPending = false
    val held get() = preview != null
    val previewPage get() = preview?.page?.takeIf { trace?.page === editor.page }

    private val timer = object : Runnable {
        override fun run() {
            timerPending = false
            val current = trace ?: return
            if (current.tried || !valid(current)) return
            val delay = current.due - SystemClock.uptimeMillis()
            if (delay > 0) timerPending = board.postDelayed(this, delay)
            else fit(current)
        }
    }

    private fun valid(current: Trace) = board.isEnabled && board.tool == InkTool.PEN &&
        editor.page === current.page && board.worldToScreen == current.screen &&
        board.inkToShape == current.options

    fun clear(forgetInk: Boolean = false) {
        if (timerPending) board.removeCallbacks(timer)
        timerPending = false
        preview = null
        trace = null
        if (forgetInk) recent.clear()
    }

    fun start(first: Vec, time: Long, style: InkStyle) {
        val options = board.inkToShape
        if (!options.enabled || style.highlighter || !first.valid()) return
        if (recent.lastOrNull()?.stroke !== editor.page.elements.lastOrNull()) recent.clear()
        trace = Trace(editor.page, board.worldToScreen, style, options, first, time)
    }

    /** Return true when movement is adjusting a fit, so the original stroke no longer grows. */
    fun move(point: Vec, time: Long): Boolean {
        val current = trace ?: return false
        val shown = preview
        if (shown != null) {
            if (!valid(current)) {
                clear(true)
                return false
            }
            if (point != shown.pointer) refine(current, shown, point)
            return true
        }
        if (point == current.points.last()) return false
        if (current.points.size >= BoardShapeRecognizer.MAX_SAMPLES) {
            clear(true)
            return false
        }
        current.points += point
        if (point.distance(current.endpoint) * current.screen.scale > 3f * board.density) {
            current.endpoint = point
            current.endpointTime = time
            current.tried = false
            val delay = current.options.holdMillis.coerceIn(300, 1500).toLong()
            current.due = SystemClock.uptimeMillis() + delay
            if (!timerPending) timerPending = board.postDelayed(timer, delay)
        }
        return false
    }

    private fun fit(current: Trace) {
        current.tried = true
        val direct = BoardShapeRecognizer.held(current.points)
        var shape = direct
        var sources = emptyList<Stroke>()
        if ((direct == null || direct.kind == FittedKind.LINE) && recent.isNotEmpty()) {
            // Only immediately preceding strokes from this gesture sequence may be taken.
            // An undo, edit, layer switch, stylus eraser or color change breaks the sequence.
            val previous = recent.asReversed().takeWhile {
                it.stroke.layer == current.page.layer && it.stroke.style.displayColor == current.style.displayColor
            }.asReversed()
            val paths = previous.map { it.trace } + listOf(current.points)
            val match = BoardWireframe.match(paths, current.options)
            if (match != null) {
                val matched = previous.takeLast(match.count - 1).map { it.stroke }
                if (matched.size <= current.page.elements.size &&
                    matched.indices.all { i -> current.page.elements[current.page.elements.size - matched.size + i] === matched[i] }) {
                    sources = matched
                    shape = match.shape
                }
            }
        }
        if (shape != null && current.options.permits(shape.kind)) show(current, shape, sources)
    }

    private fun show(current: Trace, shape: FittedShape, sources: List<Stroke>) {
        val page = if (sources.isEmpty()) current.page else
            current.page.copy(elements = current.page.elements.dropLast(sources.size))
        val shown = Preview(shape, current.points.last(), sources, page, current.style.copy(taper = InkTaper.NONE))
        refine(current, shown, shown.anchor)
        if (shown.samples.isNotEmpty()) {
            preview = shown
            board.postInvalidateOnAnimation()
        }
    }

    private fun refine(current: Trace, shown: Preview, point: Vec) {
        val shape = shown.shape.adjusted(shown.anchor, point)
        val paths = shape.paths(current.options, current.screen, shown.style.width)
        if (paths.isEmpty()) return
        shown.samples = paths.map { shapeSamples(it, shown.style.width) }
        shown.pointer = point
    }

    fun draw(canvas: Canvas, painter: InkPainter) {
        val shown = preview ?: return
        for (samples in shown.samples) painter.drawPreview(canvas, shown.style, samples)
    }

    fun finish(stroke: Stroke, time: Long) {
        val current = trace
        if (current == null || !valid(current)) {
            recent.clear()
            board.commitInk(stroke)
            return
        }
        if (!current.tried && time - current.endpointTime >= current.options.holdMillis.coerceIn(300, 1500)) {
            fit(current)
        } else if (!current.tried && current.options.roundShapes && current.points.size >= 8) {
            // Like the desktop, allow a closed round stroke to finish immediately on pen-up.
            BoardShapeRecognizer.recognize(listOf(current.points), roundOnly = true)?.let { show(current, it, emptyList()) }
        }
        val shown = preview
        if (shown != null) {
            val source = compoundShapeSource(shown.shape.kind.tool)
            val shapes = shown.samples.map { Stroke(it, shown.style, shape = true, source = source) }
            if (editor.commitRecognition(stroke, shown.sources, shapes)) {
                recent.clear()
                return
            }
        }
        board.commitInk(stroke)
        val saved = editor.page.elements.lastOrNull() as? Stroke
        if (saved == null || saved.id != stroke.id || saved.shape || saved.style.highlighter) {
            recent.clear()
            return
        }
        recent += Recent(saved, current.points)
        while (recent.size > 12) recent.removeFirst()
    }
}
