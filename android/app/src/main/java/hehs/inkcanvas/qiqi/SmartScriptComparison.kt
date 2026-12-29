package hehs.inkcanvas.qiqi

import android.graphics.Canvas
import android.os.Handler
import android.os.Looper
import android.view.Gravity
import android.view.View
import android.widget.LinearLayout
import hehs.inkcanvas.qiqi.board.Box
import hehs.inkcanvas.qiqi.board.HANDWRITING_PREVIEW_HEIGHT
import hehs.inkcanvas.qiqi.board.HANDWRITING_PREVIEW_WIDTH
import hehs.inkcanvas.qiqi.board.InkPainter
import hehs.inkcanvas.qiqi.board.InkStyle
import hehs.inkcanvas.qiqi.board.InkTaper
import hehs.inkcanvas.qiqi.board.Sample
import hehs.inkcanvas.qiqi.board.SmartScriptEngine
import hehs.inkcanvas.qiqi.board.SmartScriptMode
import hehs.inkcanvas.qiqi.board.SmartScriptSettings
import hehs.inkcanvas.qiqi.board.SmartScriptTopology
import hehs.inkcanvas.qiqi.board.Stroke
import hehs.inkcanvas.qiqi.board.Vec
import hehs.inkcanvas.qiqi.board.handwritingSample
import java.util.concurrent.ExecutorService
import java.util.concurrent.Executors

/** A fixed example drawn by the same engine as the board, without accessing the current document. */
internal class SmartScriptSample(color: Int) {
    val original = handwritingSample().mapIndexed { index, coordinates ->
        val points = List(coordinates.size / 2) { point ->
            Sample(Vec(coordinates[point * 2], coordinates[point * 2 + 1]), width = 3f, time = point * 16L)
        }
        Stroke(points, InkStyle(color = color, width = 3f, taper = InkTaper.NONE), order = index.toLong(), id = "sample-$index")
    }

    fun refine(settings: SmartScriptSettings): List<Stroke> {
        if (settings.mode == SmartScriptMode.OFF) return original
        val options = settings.options()
        val owners = if (options.tracksGlyphs) HashMap<String, String>() else null
        val replacements = SmartScriptTopology.preserve(original, SmartScriptEngine.refine(original, options, owners),
            limitShift = options.protectsPlacement, glyphOwners = owners.orEmpty(), joinDetached = options.optimizeCjk)
        return original.map { replacements[it.id] ?: it }
    }
}

internal class SmartScriptComparison(private val ui: InkUi, initialSettings: SmartScriptSettings) : LinearLayout(ui.context) {
    private val sample = SmartScriptSample(ui.text)
    private val left = Drawing()
    private val right = Drawing()
    private val main = Handler(Looper.getMainLooper())
    private var settings = initialSettings
    private var generation = 0
    private var worker: ExecutorService? = null
    private val updateDrawing = Runnable {
        val active = worker ?: Executors.newSingleThreadExecutor().also { worker = it }
        val current = generation
        val options = settings
        active.execute {
            val refined = sample.refine(options)
            main.post { if (current == generation && isAttachedToWindow) right.display(refined) }
        }
    }

    init {
        orientation = HORIZONTAL
        layoutDirection = LAYOUT_DIRECTION_LTR
        val raw = column(ui.tr("app.smartScript.original"), left)
        val refined = column(ui.tr("app.smartScript.preview"), right)
        addView(raw, LayoutParams(0, LayoutParams.WRAP_CONTENT, 1f).apply {
            rightMargin = context.dp(6)
        })
        addView(refined, LayoutParams(0, LayoutParams.WRAP_CONTENT, 1f))
        left.display(sample.original)
        right.display(sample.original)
    }

    private fun column(title: String, drawing: Drawing) = ui.row(vertical = true).apply {
        background = ui.round(ui.card, 8)
        val label = ui.label(title, 13f, ui.secondary).apply {
            gravity = Gravity.CENTER
            setPadding(0, context.dp(6), 0, context.dp(2))
        }
        addView(label, LayoutParams.MATCH_PARENT, LayoutParams.WRAP_CONTENT)
        addView(drawing, LayoutParams.MATCH_PARENT, context.dp(130))
    }

    fun refresh(current: SmartScriptSettings) {
        if (settings == current) return
        settings = current
        schedule()
    }

    private fun schedule() {
        generation++
        main.removeCallbacks(updateDrawing)
        if (!isAttachedToWindow) return
        if (settings.mode == SmartScriptMode.OFF) right.display(sample.original)
        else main.postDelayed(updateDrawing, 28)
    }

    override fun onAttachedToWindow() {
        super.onAttachedToWindow()
        schedule()
    }

    override fun onDetachedFromWindow() {
        generation++
        main.removeCallbacksAndMessages(null)
        worker?.shutdownNow()
        worker = null
        super.onDetachedFromWindow()
    }

    private inner class Drawing : View(ui.context) {
        private val painter = InkPainter()
        private var strokes = emptyList<Stroke>()
        private var center = Vec(0f, 0f)

        init { importantForAccessibility = IMPORTANT_FOR_ACCESSIBILITY_NO }

        fun display(strokes: List<Stroke>) {
            this.strokes = strokes
            center = strokes.map(Stroke::bounds).reduce(Box::union).center
            invalidate()
        }

        override fun onDraw(canvas: Canvas) {
            val scale = minOf(width / HANDWRITING_PREVIEW_WIDTH, height / HANDWRITING_PREVIEW_HEIGHT)
            val state = canvas.save()
            canvas.translate(width * .5f, height * .5f)
            canvas.scale(scale, scale)
            canvas.translate(-center.x, -center.y)
            for (stroke in strokes) painter.draw(canvas, stroke)
            canvas.restoreToCount(state)
        }
    }
}
