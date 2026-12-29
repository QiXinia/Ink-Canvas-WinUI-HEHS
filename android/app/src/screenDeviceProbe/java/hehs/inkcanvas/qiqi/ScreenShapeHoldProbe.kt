package hehs.inkcanvas.qiqi

import android.graphics.Bitmap
import android.graphics.Canvas
import android.os.SystemClock
import android.view.InputDevice
import android.view.KeyEvent
import android.view.MotionEvent
import hehs.inkcanvas.qiqi.board.Affine
import hehs.inkcanvas.qiqi.board.BoardFile
import hehs.inkcanvas.qiqi.board.BoardPage
import hehs.inkcanvas.qiqi.board.BoardSlide
import hehs.inkcanvas.qiqi.board.BoardSnapshot
import hehs.inkcanvas.qiqi.board.Deck
import hehs.inkcanvas.qiqi.board.InkTaper
import hehs.inkcanvas.qiqi.board.InkTool
import hehs.inkcanvas.qiqi.board.InkWritingOptions
import hehs.inkcanvas.qiqi.board.SmartScriptSettings
import hehs.inkcanvas.qiqi.board.Stroke
import hehs.inkcanvas.qiqi.board.Vec
import hehs.inkcanvas.qiqi.board.newId
import java.io.File
import org.json.JSONArray
import org.json.JSONObject

/** Sends synthetic stylus packets through the same board input and paint code as the main app. */
internal class ScreenShapeHoldProbe(private val host: ScreenProbeActivity) {
    private val board get() = host.board
    private val proof = JSONObject()
    private var phase = ""
    private var pendingBack = false
    private var down = 0L
    private var eventTime = 0L
    private var endpointTime = 0L
    private val end = Vec(295f, 132f)
    private val micro = Vec(295.35f, 132f)
    private val adjusted = Vec(330f, 187f)
    private val dwell = 800

    fun start(selectedPhase: String) {
        require(selectedPhase in setOf("replay", "back", "archive"))
        phase = selectedPhase
        val size = Vec(400f, 265f)
        board.load(BoardSnapshot(BoardFile(main = Deck(listOf(BoardPage(viewport = size,
            slide = BoardSlide(newId(), size))))), 0L, size))
        board.tool = InkTool.PEN
        val settings = host.preferences.inkToShapeOptions()
        proof.put("settingsDefaultEnabled", settings.enabled)
        if (phase == "archive") {
            val archive = AutomaticArchivePolicy.read(host.preferences)
            proof.put("periodic", archive.periodic).put("onExit", archive.onExit).put("retention", archive.keep)
            check(!archive.periodic && !archive.onExit && archive.keep == null)
            host.menus.settingsMenu(null, SettingsState().apply { page = SettingsPage.ARCHIVE })
            saveProof("archive")
            return
        }
        board.inkToShape = settings.copy(enabled = true, holdMillis = dwell, autoAlign = false)
        board.smartScriptSettings = SmartScriptSettings()
        board.writingOptions = InkWritingOptions.DEFAULT
        board.fingerDraw = false
        board.inkColor = 0xffb51f79.toInt()
        board.penWidth = 5f
        board.penTaper = InkTaper.NONE
        val deadline = SystemClock.uptimeMillis() + 3000
        var previous: Triple<Int, Int, Affine>? = null
        var consecutive = 0
        fun afterLayoutFrame() {
            if (host.isFinishing || host.isDestroyed || !board.isAttachedToWindow) return
            val current = Triple(board.width, board.height, board.worldToScreen)
            consecutive = if (board.hasWindowFocus() && !board.isLayoutRequested && current == previous) consecutive + 1 else 0
            previous = current
            if (consecutive >= 4) trace() else {
                check(SystemClock.uptimeMillis() < deadline) { "Shape recognition probe viewport did not settle" }
                board.postOnAnimation(::afterLayoutFrame)
            }
        }
        board.postOnAnimation(::afterLayoutFrame)
    }

    private fun trace() {
        val start = Vec(68f, 131f)
        down = SystemClock.uptimeMillis() - 180L
        eventTime = down
        val revision = board.revision
        touch(MotionEvent.ACTION_DOWN, start)
        listOf(Vec(105f, 128f), Vec(145f, 134f), Vec(188f, 128f), Vec(225f, 134f), Vec(260f, 130f))
            .forEach { touch(MotionEvent.ACTION_MOVE, it) }
        board.postDelayed({
            touch(MotionEvent.ACTION_MOVE, end)
            endpointTime = SystemClock.uptimeMillis()
            val raw = coverage()
            check(raw.count > 100)
            board.postDelayed({
                check(SystemClock.uptimeMillis() - endpointTime < dwell) { "Early sample missed the dwell window" }
                check(coverage() == raw) { "Shape fit appeared before its configured delay" }
                check(board.revision == revision && board.editor.page.elements.isEmpty())
                touch(MotionEvent.ACTION_MOVE, micro)
                val jitter = coverage()
                proof.put("rawPixelCount", raw.count).put("uncommittedBeforeDwell", true)
                board.postDelayed({
                    val shown = coverage()
                    check(shown.count > 100 && shown.signature != jitter.signature) { "Live recognition did not update the raster" }
                    check(shown.height < raw.height) { "Held line retained the same wobble" }
                    check(board.revision == revision && board.editor.page.elements.isEmpty() && !board.canUndo)
                    proof.put("stayedUncommitted", true).put("holdMillis", dwell).put("rawHeight", raw.height)
                        .put("heldHeight", shown.height).put("heldPixels", shown.count)
                        .put("observedAfterEndpointMs", SystemClock.uptimeMillis() - endpointTime)
                    if (phase == "back") {
                        pendingBack = true
                        saveProof("held")
                    } else adjustCommitAndUndo()
                }, 330L)
            }, 620L)
        }, 230L)
    }

    private fun adjustCommitAndUndo() {
        touch(MotionEvent.ACTION_MOVE, adjusted)
        val moved = coverage()
        check(moved.height > proof.getInt("heldHeight") + 10)
        check(board.editor.page.elements.isEmpty())
        touch(MotionEvent.ACTION_UP, adjusted)
        val line = board.editor.page.elements.single() as Stroke
        check(line.shape && line.source != null && line.style.color == board.inkColor)
        val fittedEnd = line.samples.minBy { it.pos.distance(adjusted) }.pos
        check(fittedEnd.distance(adjusted) < 2.5f) { "Fitted endpoint was $fittedEnd" }
        val fitted = coverage()
        shortcut(KeyEvent.KEYCODE_Z, KeyEvent.META_CTRL_ON)
        val original = board.editor.page.elements.single() as Stroke
        val rawEnd = original.samples.last().pos
        check(!original.shape && rawEnd.distance(micro) < 3f && rawEnd.distance(fittedEnd) > 30f)
        shortcut(KeyEvent.KEYCODE_Z, KeyEvent.META_CTRL_ON)
        check(board.editor.page.elements.isEmpty() && !board.canUndo)
        repeat(2) { shortcut(KeyEvent.KEYCODE_Y, KeyEvent.META_CTRL_ON) }
        check(board.editor.page.elements.single() == line && coverage() == fitted && !board.canRedo)
        proof.put("fittedEndpoint", JSONArray(listOf(fittedEnd.x, fittedEnd.y)))
            .put("undoRawEndpoint", JSONArray(listOf(rawEnd.x, rawEnd.y)))
            .put("undoTwiceCleared", true).put("redoMatches", true).put("adjustedHeight", moved.height)
        saveProof("redo")
    }

    fun afterSystemBack() {
        if (!pendingBack) return
        pendingBack = false
        check(!host.isFinishing && board.editor.page.elements.isEmpty())
        touch(MotionEvent.ACTION_UP, micro)
        check(board.editor.page.elements.isEmpty() && !board.canUndo && !board.canRedo && coverage().count == 0)
        proof.put("systemBackCancelled", true)
        saveProof("cancelled")
    }

    private fun shortcut(key: Int, modifiers: Int) {
        val time = SystemClock.uptimeMillis()
        check(host.onKeyDown(key, KeyEvent(time, time, KeyEvent.ACTION_DOWN, key, 0, modifiers)))
    }

    private fun touch(action: Int, pos: Vec) {
        val pixel = board.worldToScreen(pos)
        val properties = MotionEvent.PointerProperties().apply { id = 0; toolType = MotionEvent.TOOL_TYPE_STYLUS }
        val coords = MotionEvent.PointerCoords().apply { x = pixel.x; y = pixel.y; pressure = .65f; size = .5f }
        eventTime = maxOf(eventTime + 1, SystemClock.uptimeMillis())
        val event = MotionEvent.obtain(down, eventTime, action, 1, arrayOf(properties), arrayOf(coords),
            0, 0, 1f, 1f, 0, 0, InputDevice.SOURCE_STYLUS, 0)
        try { check(board.onTouchEvent(event)) } finally { event.recycle() }
    }

    private data class InkPixels(val count: Int, val signature: Int, val height: Int)

    private fun coverage(): InkPixels {
        val bitmap = Bitmap.createBitmap(board.width, board.height, Bitmap.Config.ARGB_8888)
        try {
            board.draw(Canvas(bitmap))
            var first = board.height
            var last = 0
            var count = 0
            var signature = 0
            val row = IntArray(board.width)
            for (y in 0 until board.height) {
                bitmap.getPixels(row, 0, row.size, 0, y, row.size, 1)
                for ((x, pixel) in row.withIndex()) {
                    val red = (pixel shr 16) and 255
                    val green = (pixel shr 8) and 255
                    val blue = pixel and 255
                    if (red > 110 && red > green + 55 && blue > green + 22) {
                        count++
                        signature = 31 * signature + y * row.size + x
                        first = minOf(first, y)
                        last = y
                    }
                }
            }
            return InkPixels(count, signature, if (count == 0) 0 else last - first + 1)
        } finally { bitmap.recycle() }
    }

    private fun saveProof(stage: String) {
        proof.put("phase", phase).put("stage", stage)
        File(host.filesDir, "shape-hold-proof.json").writeText(proof.toString())
    }
}
