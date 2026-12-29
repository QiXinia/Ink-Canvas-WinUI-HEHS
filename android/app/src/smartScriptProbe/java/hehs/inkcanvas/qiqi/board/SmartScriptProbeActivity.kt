package hehs.inkcanvas.qiqi.board

import android.app.Activity
import android.graphics.Bitmap
import android.os.Bundle
import android.os.Handler
import android.os.HandlerThread
import android.os.Looper
import android.os.SystemClock
import android.view.FrameMetrics
import android.view.MotionEvent
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.util.Collections
import kotlin.math.abs
import kotlin.math.ceil

/** Device-only exercise of the production native board with an isolated synthetic document. */
class SmartScriptProbeActivity : Activity() {
    private class Run(val mode: SmartScriptMode, val frameBudget: Long) {
        val down = ArrayList<Long>()
        val up = ArrayList<Long>()
        val work = ArrayList<Long>()
        val contextual = ArrayList<Long>()
        val publish = ArrayList<Long>()
        var applied = 0
        val frames: MutableList<Long> = Collections.synchronizedList(ArrayList())

        fun report(): JSONObject {
            val samples = synchronized(frames) { frames.toList() }
            return JSONObject().put("mode", mode.name).put("downMs", distribution(down)).put("upMs", distribution(up))
                .put("workMs", distribution(work)).put("contextWorkMs", distribution(contextual))
                .put("publishMs", distribution(publish)).put("applied", applied)
                .put("framesMs", distribution(samples)).put("framesOverBudget", samples.count { it > frameBudget })
        }
    }

    private val main = Handler(Looper.getMainLooper())
    private val frameThread = HandlerThread("SmartScriptFrames")
    private lateinit var board: InkBoard
    @Volatile private var current: Run? = null
    private val reports = JSONArray()
    private var finalWork: SmartScriptWorkTiming? = null
    private val frames = android.view.Window.OnFrameMetricsAvailableListener { _, data, _ ->
        val duration = data.getMetric(FrameMetrics.TOTAL_DURATION)
        if (duration > 0L && data.getMetric(FrameMetrics.FIRST_DRAW_FRAME) == 0L) current?.frames?.add(duration)
    }
    private val profiles = listOf(SmartScriptMode.OFF, SmartScriptMode.BALANCED, SmartScriptMode.BALANCED, SmartScriptMode.OFF)
    private val existing by lazy {
        List(EXISTING_STROKES) { i ->
            val x = 32f * (i % 44)
            val y = 50f * (i / 44)
            val points = List(14) { j ->
                val position = if (j < 7) Vec(x + 3f * j, y + (if (j % 2 == 0) 1.1f else -1.1f))
                    else Vec(x + 18f, y + 3f * (j - 6))
                Sample(position, width = 2.5f, time = j * 16L)
            }
            Stroke(points, InkStyle(taper = InkTaper.NONE), order = i.toLong())
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        board = InkBoard(this)
        board.smartScriptTiming = { event ->
            if (event.automatic) current?.let { run ->
                if (event.contextual) run.contextual += event.work else run.work += event.work
                if (event.applied) {
                    run.applied++
                    run.publish += event.writeBack
                }
            } else finalWork = event
        }
        setContentView(board)
        frameThread.start()
        window.addOnFrameMetricsAvailableListener(frames, Handler(frameThread.looper))
        main.postDelayed({
            when {
                intent.getBooleanExtra("budget", false) -> proveOnlineBudget()
                intent.getBooleanExtra("writing", false) -> proveWritingPipeline(board, filesDir)
                intent.getBooleanExtra("topology", false) -> proveConnections()
                intent.getBooleanExtra("axis", false) -> proveAxisStraightening()
                intent.getBooleanExtra("crossbars", false) -> proveCrossbarSpacing()
                intent.getBooleanExtra("batch", false) -> proveLocalBatch()
                else -> runProfile(0)
            }
        }, 750)
    }

    private fun proveLocalBatch() {
        val style = InkStyle(width = 2.5f, taper = InkTaper.NONE)
        fun turn(x: Float, id: String) = Stroke(List(17) { i ->
            val position = if (i <= 8) Vec(x + i * 4f, 204f + if (i % 2 == 0) 1.3f else -1.3f)
                else Vec(x + 32f, 204f + (i - 8) * 3f)
            Sample(position, width = style.width, time = i * 10L)
        }, style, id = id)
        val left = turn(90f, "left")
        val right = turn(72_000f, "right")
        val middle = List(18_000) { i -> Stroke(List(4) { point ->
            Sample(Vec(500f + i * 3f + point * 3f, 212f), width = style.width, time = point * 10L)
        }, style, id = "middle-$i") }
        val original = listOf(left, right) + middle
        val lasso = listOf(Vec(45f, 120f), Vec(72_060f, 120f), Vec(72_060f, 260f), Vec(71_930f, 260f),
            Vec(71_930f, 170f), Vec(170f, 170f), Vec(170f, 260f), Vec(45f, 260f))
        val trials = JSONArray()
        board.smartScriptSettings = SmartScriptSettings(SmartScriptMode.STRONG)

        fun reportLimits() {
            val dense = left.copy(samples = List(8_193) { i -> left.samples[i % left.samples.size].copy(time = i.toLong()) })
            board.editor.load(BoardFile(main = Deck(listOf(BoardPage(elements = listOf(dense))))))
            board.editor.selectAll()
            val revision = board.revision
            val selected = board.editor.selection
            board.refineHandwriting(selectionOnly = true) { limited ->
                check(limited == SmartScriptEditResult.WORK_LIMIT && board.revision == revision && !board.canUndo)
                check(board.editor.selection == selected && board.editor.page.elements.single() === dense)
                val marker = left.copy(style = style.copy(highlighter = true))
                board.editor.load(BoardFile(main = Deck(listOf(BoardPage(elements = listOf(marker))))))
                board.editor.selectAll()
                board.refineHandwriting(selectionOnly = true) { noChange ->
                    check(noChange == SmartScriptEditResult.NO_CHANGE && !board.canUndo)
                    val result = JSONObject().put("trials", trials).put("fixedStrokes", middle.size).put("selectedStrokes", 2)
                        .put("workLimit", limited.name).put("noChange", noChange.name)
                        .put("viewport", "${board.width}x${board.height}").put("density", resources.displayMetrics.densityDpi)
                    File(filesDir, "local-smartscript-batch.json").writeText(result.toString(2))
                }
            }
        }

        fun measure(index: Int) {
            if (isFinishing || isDestroyed) return
            if (index == 5) { reportLimits(); return }
            board.editor.load(BoardFile(main = Deck(listOf(BoardPage(elements = original, viewport = Vec(360f, 300f))))))
            board.editor.selectLasso(lasso)
            check(board.editor.selection == setOf(left.id, right.id))
            val started = System.nanoTime()
            board.refineHandwriting(selectionOnly = true) { outcome ->
                val elapsed = (System.nanoTime() - started) / 1_000_000.0
                val timing = checkNotNull(finalWork)
                check(outcome == SmartScriptEditResult.APPLIED)
                check(board.editor.page.elements.drop(2).zip(middle).all { (a, b) -> a === b })
                board.undo()
                check(board.editor.page.elements == original && board.editor.selection == setOf(left.id, right.id))
                if (index > 0) trials.put(JSONObject().put("wallMs", elapsed).put("workerMs", timing.work / 1_000_000.0)
                    .put("writeBackMs", timing.writeBack / 1_000_000.0))
                main.post { measure(index + 1) }
            }
        }
        measure(0)
    }

    private fun proveCrossbarSpacing() {
        val fixture = JSONObject(assets.open("ink-crossbars.json").bufferedReader().use { it.readText() })
        val source = fixture.getJSONArray("deviceStrokes")
        val style = InkStyle(0xff152b49.toInt(), width = fixture.getDouble("baseWidth").toFloat(), taper = InkTaper.NONE)
        val original = List(source.length()) { index ->
            val data = source.getJSONArray(index)
            val samples = List(data.length() / 2) { point ->
                Sample(Vec(36f + data.getDouble(2 * point).toFloat(), 85f + data.getDouble(2 * point + 1).toFloat()),
                    width = style.width, pressure = .3f + point % 5 * .08f, hasPressure = true, time = 9L * point)
            }
            Stroke(samples, style, order = index.toLong(), id = "crossbar-$index")
        }
        board.editor.load(BoardFile(main = Deck(listOf(BoardPage(elements = original, viewport = Vec(360f, 250f))))))
        board.tool = InkTool.SELECT
        board.editor.selectAll()
        val selection = board.editor.selection
        val presets = fixture.getJSONArray("characterSpacing")
        val results = JSONArray()
        fun picture(name: String) {
            val image = board.snapshot().exportPageBitmap(0, 480, 330)
            try { File(filesDir, name).outputStream().use { image.compress(Bitmap.CompressFormat.PNG, 100, it) } }
            finally { image.recycle() }
        }
        picture("crossbars-before.png")
        fun distance(strokes: List<Stroke>, a: Int, b: Int) = abs(strokes[a].bounds.center.x - strokes[b].bounds.center.x)
        fun apply(index: Int) {
            if (index == presets.length()) {
                val growth = List(2) { pair -> results.getJSONObject(results.length() - 1).getJSONArray("between").getDouble(pair) -
                    results.getJSONObject(0).getJSONArray("between").getDouble(pair) }
                check(growth.all { it >= fixture.getDouble("minSpacingResponse") })
                val wide = board.editor.exportStrokes(false)
                val revision = board.revision
                board.adjustHandwritingSpacing(presets.getDouble(index - 1).toFloat(), null) { repeated ->
                    check(repeated == SmartScriptEditResult.NO_CHANGE && board.revision == revision)
                    board.adjustHandwritingSpacing(1f, null) { reset ->
                        check(reset.changed && board.editor.exportStrokes(false) == original)
                        board.undo()
                        check(board.editor.exportStrokes(false) == wide && board.editor.selection == selection)
                        val result = JSONObject().put("cases", results).put("growth", JSONArray(growth)).put("standardReset", true)
                            .put("singleUndo", true).put("samePresetDoesNotChangeHistory", true)
                            .put("size", "${board.width}x${board.height}").put("density", resources.displayMetrics.densityDpi)
                        File(filesDir, "crossbar-spacing.json").writeText(result.toString(2))
                    }
                }
                return
            }
            val preset = presets.getDouble(index).toFloat()
            board.adjustHandwritingSpacing(preset, null) { applied ->
                check(applied.changed && board.editor.selection == selection)
                val spaced = board.editor.exportStrokes(false)
                val drift = maxOf(abs(distance(spaced, 2, 3) - distance(original, 2, 3)),
                    abs(distance(spaced, 3, 4) - distance(original, 3, 4)))
                check(drift <= fixture.getDouble("maxInternalDrift"))
                results.put(JSONObject().put("spacing", preset.toDouble()).put("drift", drift.toDouble())
                    .put("between", JSONArray().put(distance(spaced, 1, 3).toDouble()).put(distance(spaced, 3, 5).toDouble())))
                if (preset == 1.2f) picture("crossbars-120.png")
                main.post { apply(index + 1) }
            }
        }
        apply(0)
    }

    private fun proveAxisStraightening() {
        val results = JSONArray()
        val cases = listOf("right", "left", "down", "up", "disabled")
        var finishStroke: (() -> Unit)? = null
        board.smartScriptTiming = { timing ->
            if (timing.automatic && !timing.contextual) {
                val complete = finishStroke
                finishStroke = null
                if (complete != null) main.post { complete() }
            }
        }
        fun test(index: Int) {
            if (isFinishing || isDestroyed) return
            if (index == cases.size) {
                val report = JSONObject().put("cases", results).put("size", "${board.width}x${board.height}")
                    .put("density", resources.displayMetrics.densityDpi)
                File(filesDir, "axis-straightening.json").writeText(report.toString(2))
                return
            }
            val name = cases[index]
            val alongX = name != "up" && name != "down"
            val reversed = name == "up" || name == "left"
            val enabled = name != "disabled"
            val strength = SmartScriptMode.STRONG.strength
            val points = List(11) { point ->
                val offset = if (reversed) 10 - point else point
                val x = 80f + offset * 15f
                val y = 96f + offset * 2.4f
                Sample(if (alongX) Vec(x, y) else Vec(y, x), pressure = .2f + .055f * point, width = 3f,
                    time = point * 12L, tiltX = 4f, tiltY = -10f, hasPressure = true)
            }
            board.editor.load(BoardFile(main = Deck(listOf(BoardPage(viewport = Vec(360f, 300f))))))
            board.smartScriptSettings = SmartScriptSettings(SmartScriptMode.STRONG, straighten = enabled)
            val ink = Stroke(points, InkStyle(taper = InkTaper.NONE))
            finishStroke = finish@{
                if (isFinishing || isDestroyed) return@finish
                val edited = board.editor.exportStrokes(false).single()
                fun minor(stroke: Stroke): List<Float> = stroke.samples.map { if (alongX) it.pos.y else it.pos.x }
                fun span(values: List<Float>): Float = abs(values.first() - values.last())
                val values = minor(edited)
                val ratio = span(values) / span(minor(ink))
                val direction = if (reversed) -1f else 1f
                val monotone = values.zipWithNext().all { (a, b) -> (b - a) * direction >= -.002f }
                val expected = if (enabled) 1f - .65f * strength * strength else 1f
                check(abs(ratio - expected) < .002f && monotone)
                check(edited.id == ink.id && edited.samples.mapIndexed { i, sample -> sample.copy(pos = points[i].pos) } == points)
                board.undo()
                check(board.editor.page.elements.isEmpty())
                board.redo()
                check(board.editor.exportStrokes(false).single() === edited)
                results.put(JSONObject().put("direction", name).put("ratio", ratio).put("monotone", monotone)
                    .put("metadataPreserved", true).put("singleUndo", true))
                test(index + 1)
            }
            board.commitInk(ink)
        }
        test(0)
    }

    @Suppress("DEPRECATION")
    private fun runProfile(index: Int) {
        if (index == profiles.size) return refineWholeLayer()
        val mode = profiles[index]
        board.smartScriptSettings = SmartScriptSettings(mode)
        loadSyntheticBoard()
        val budget = (1_000_000_000 / windowManager.defaultDisplay.refreshRate.toDouble()).toLong()
        val run = Run(mode, budget)
        main.postDelayed({
            current = run
            write(run, 0, 0, SystemClock.uptimeMillis()) {
                main.postDelayed({
                    check(board.editor.page.elements.size == EXISTING_STROKES + CONTACTS)
                    current = null
                    reports.put(run.report())
                    runProfile(index + 1)
                }, 700)
            }
        }, 320)
    }

    private fun loadSyntheticBoard() {
        val dimensions = Vec(board.width / board.density, board.height / board.density)
        board.editor.load(BoardFile(Deck(listOf(BoardPage(elements = existing, viewport = dimensions)))))
    }

    private fun write(run: Run, index: Int, point: Int, contactTime: Long, complete: () -> Unit) {
        val action = when (point) {
            0 -> MotionEvent.ACTION_DOWN
            8 -> MotionEvent.ACTION_UP
            else -> MotionEvent.ACTION_MOVE
        }
        val x = board.width * (.08f + (index % 6) * .14f) + minOf(point, 5) * board.width * .012f
        val y = board.height * (.12f + (index / 6) * .12f) + if (point > 5) (point - 5) * board.width * .015f
            else if (point > 0 && point < 5) (if (point % 2 == 0) 3f else -3f) * board.density else 0f
        val event = MotionEvent.obtain(contactTime, contactTime + point * 16L, action, x, y, 0)
        try {
            val started = System.nanoTime()
            check(board.dispatchTouchEvent(event))
            val nanos = System.nanoTime() - started
            if (action == MotionEvent.ACTION_DOWN) run.down += nanos
            if (action == MotionEvent.ACTION_UP) run.up += nanos
        } finally { event.recycle() }

        if (action == MotionEvent.ACTION_UP) {
            if (index + 1 == CONTACTS) complete()
            else main.postDelayed({ write(run, index + 1, 0, SystemClock.uptimeMillis(), complete) }, 20)
        } else main.postDelayed({ write(run, index, point + 1, contactTime, complete) }, 16)
    }

    @Suppress("DEPRECATION")
    private fun refineWholeLayer() {
        loadSyntheticBoard()
        val start = SystemClock.elapsedRealtime()
        board.refineHandwriting(selectionOnly = false) { accepted ->
            val measured = checkNotNull(finalWork)
            val result = JSONObject().put("initialStrokes", EXISTING_STROKES).put("contactsPerTrial", CONTACTS)
                .put("pixelWidth", board.width).put("pixelHeight", board.height)
                .put("densityDpi", resources.displayMetrics.densityDpi)
                .put("refreshRate", windowManager.defaultDisplay.refreshRate.toDouble())
                .put("trials", reports).put("manualLayer", JSONObject().put("applied", accepted.changed)
                    .put("wallMs", SystemClock.elapsedRealtime() - start)
                    .put("workMs", measured.work / 1_000_000.0).put("publishMs", measured.writeBack / 1_000_000.0))
            File(filesDir, "smartscript-performance.json").writeText(result.toString(2))
            finish()
        }
    }

    private fun proveConnections() {
        val sample = assets.open("ink-continuous.json").bufferedReader().use { JSONObject(it.readText()) }
        val rows = sample.getJSONArray("segments")
        val count = sample.getInt("pointsPerSegment")
        val scale = minOf(board.width * .82f / 1006f, board.height * .48f / 330f)
        val origin = Vec((board.width - 1006f * scale) * .5f, (board.height - 330f * scale) * .45f)
        board.backgroundStyle = BoardBackground.BLACK
        board.inkColor = -1
        board.smartScriptSettings = SmartScriptSettings(SmartScriptMode.BALANCED)

        fun verify(stage: String, finish: () -> Unit) {
            val ink = board.exportStrokes()
            check(ink.size == rows.length())
            val contacts = sample.getJSONArray("contacts")
            var intact = 0
            for (i in 0 until contacts.length()) {
                val pair = contacts.getJSONArray(i)
                val a = ink[pair.getInt(0)].samples.map(Sample::pos)
                val b = ink[pair.getInt(1)].samples.map(Sample::pos)
                if (SmartScriptTopology.near(a, b, maxOf(5.2f, scale * 21f / board.density))) intact++
            }
            val result = JSONObject().put("stage", stage).put("sample", sample.getString("id"))
                .put("strokes", ink.size).put("contacts", contacts.length()).put("intact", intact)
            File(filesDir, "smartscript-topology-$stage.json").writeText(result.toString(2))
            finish()
        }

        fun draw(stroke: Int, point: Int, started: Long) {
            val row = rows.getJSONArray(stroke)
            val a = Vec(row.number(0) - 600f, row.number(1) - 591f)
            val b = Vec(row.number(2) - 600f, row.number(3) - 591f)
            val p = origin + mix(a, b, point / (count - 1f)) * scale
            val action = when (point) {
                0 -> MotionEvent.ACTION_DOWN
                count - 1 -> MotionEvent.ACTION_UP
                else -> MotionEvent.ACTION_MOVE
            }
            val event = MotionEvent.obtain(started, started + point * 16L, action, p.x, p.y, 0)
            try { check(board.dispatchTouchEvent(event)) } finally { event.recycle() }
            if (point < count - 1) main.postDelayed({ draw(stroke, point + 1, started) }, 12)
            else if (stroke < rows.length() - 1) main.postDelayed({ draw(stroke + 1, 0, SystemClock.uptimeMillis()) }, 75)
            else main.postDelayed({ verify("online") {
                if (intent.getBooleanExtra("manual", false)) board.refineHandwriting(selectionOnly = false) {
                    main.postDelayed({ verify("manual") {} }, 300)
                }
            } }, 850)
        }
        draw(0, 0, SystemClock.uptimeMillis())
    }

    private fun proveOnlineBudget() {
        fun stroke(origin: Vec, count: Int): Stroke {
            val corners = List(17) { i ->
                val jitter = if (i in 1..7) (if (i % 2 == 0) 2.5f else -2.5f) else 0f
                origin + if (i <= 8) Vec(i * 7.5f, jitter) else Vec(60f, (i - 8) * 7.5f)
            }
            val samples = List(count) { i ->
                val position = i * corners.lastIndex.toFloat() / (count - 1)
                val index = position.toInt()
                Sample(mix(corners[index], corners[minOf(index + 1, corners.lastIndex)], position % 1f),
                    width = 3f, time = i * 16L)
            }
            return Stroke(samples, InkStyle(taper = InkTaper.NONE))
        }

        val timing = mutableListOf<SmartScriptWorkTiming>()
        board.smartScriptTiming = { timing += it }
        board.smartScriptSettings = SmartScriptSettings(SmartScriptMode.STRONG)
        val oversized = stroke(Vec(25f, 75f), SmartScriptEngine.ONLINE_STROKE_POINTS + 1)
        val nearby = stroke(Vec(46f, 88f), 17)
        val distant = stroke(Vec(165f, 370f), 17)
        board.commitInk(oversized)
        check(board.exportStrokes().single().samples == oversized.samples)
        check(timing.isEmpty())
        board.commitInk(nearby)
        main.postDelayed({
            check(timing.size == 1 && !timing.single().applied)
            check(board.exportStrokes().last().samples == nearby.samples)
            board.commitInk(distant)
            main.postDelayed({
                check(timing.size == 2 && timing.last().applied)
                check(board.exportStrokes().last().samples != distant.samples)
                board.undo()
                val preserved = board.exportStrokes().map(Stroke::samples) == listOf(oversized.samples, nearby.samples)
                check(preserved)
                val result = JSONObject().put("oversizedSamples", oversized.samples.size)
                    .put("oversizedAndNeighborPreservedAfterUndo", preserved).put("distantRefined", true)
                    .put("densityDpi", resources.displayMetrics.densityDpi)
                File(filesDir, "smartscript-online-budget.json").writeText(result.toString(2))
                finish()
            }, 900)
        }, 900)
    }

    override fun onStop() {
        super.onStop()
        if (!isFinishing) finish()
    }

    override fun onDestroy() {
        main.removeCallbacksAndMessages(null)
        current = null
        window.removeOnFrameMetricsAvailableListener(frames)
        frameThread.quitSafely()
        super.onDestroy()
    }

    companion object {
        private const val EXISTING_STROKES = 3000
        private const val CONTACTS = 30

        private fun distribution(values: List<Long>): JSONObject {
            val sorted = values.sorted()
            fun percentile(fraction: Double) = sorted[(ceil(sorted.size * fraction).toInt() - 1).coerceAtLeast(0)] / 1_000_000.0
            return JSONObject().put("samples", sorted.size).apply {
                if (sorted.isNotEmpty()) {
                    put("median", percentile(.5))
                    put("p95", percentile(.95))
                }
            }
        }
    }
}
