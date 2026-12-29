package hehs.inkcanvas.qiqi

import android.os.SystemClock
import android.view.InputDevice
import android.view.MotionEvent
import hehs.inkcanvas.qiqi.board.Affine
import hehs.inkcanvas.qiqi.board.BoardFile
import hehs.inkcanvas.qiqi.board.BoardInput
import hehs.inkcanvas.qiqi.board.BoardObject
import hehs.inkcanvas.qiqi.board.BoardPage
import hehs.inkcanvas.qiqi.board.BoardPalmMode
import hehs.inkcanvas.qiqi.board.BoardPalmOptions
import hehs.inkcanvas.qiqi.board.BoardRenderer
import hehs.inkcanvas.qiqi.board.BoardSlide
import hehs.inkcanvas.qiqi.board.BoardSnapshot
import hehs.inkcanvas.qiqi.board.Box
import hehs.inkcanvas.qiqi.board.Deck
import hehs.inkcanvas.qiqi.board.InkStyle
import hehs.inkcanvas.qiqi.board.InkTool
import hehs.inkcanvas.qiqi.board.ObjectKind
import hehs.inkcanvas.qiqi.board.PalmCalibration
import hehs.inkcanvas.qiqi.board.Sample
import hehs.inkcanvas.qiqi.board.SmartScriptSettings
import hehs.inkcanvas.qiqi.board.Stroke
import hehs.inkcanvas.qiqi.board.TouchContact
import hehs.inkcanvas.qiqi.board.TouchScreenProfile
import hehs.inkcanvas.qiqi.board.Vec
import hehs.inkcanvas.qiqi.board.newId
import hehs.inkcanvas.qiqi.board.pen
import hehs.inkcanvas.qiqi.board.touchContact
import java.io.File
import org.json.JSONObject

/** Uses generated packets only. The calibrated branch receives an explicitly synthetic contact source. */
internal fun ScreenProbeActivity.provePalmInput() {
    val size = Vec(400f, 265f)
    fun stroke(y: Float, color: Int, layer: Int = 0) = Stroke(listOf(Vec(45f, y), Vec(355f, y))
        .map { Sample(it, width = 5f) }, InkStyle(color = color, width = 5f), layer = layer)
    val ink = stroke(136f, 0xffb51f79.toInt())
    val otherLayer = stroke(168f, 0xff236ed5.toInt(), layer = 1)
    val locked = BoardObject(ObjectKind.TEXT, Box(96f, 98f, 290f, 128f), locked = true, text = "Ink Canvas QA")
    val page = BoardPage(elements = listOf(ink, otherLayer, locked), layers = 2, viewport = size,
        slide = BoardSlide(newId(), size))
    val snapshot = BoardSnapshot(BoardFile(main = Deck(listOf(page))), 0L, size)
    val original = page.elements
    board.load(snapshot)
    board.tool = InkTool.PEN
    board.smartScriptSettings = SmartScriptSettings()
    board.fingerDraw = true
    board.eraseWholeStroke = true
    val defaults = preferences.boardPalmOptions()
    check(defaults.penPriority && defaults.mode == BoardPalmMode.REJECT && defaults.calibration == null)
    val screen = TouchScreenProfile("generated-probe", 0, 720, 1280, resources.displayMetrics.densityDpi)
    val calibration = PalmCalibration(screen, 24f)
    val proof = JSONObject().put("penPriorityDefault", defaults.penPriority).put("palmEraseDefault", false)

    fun run() {
        val base = SystemClock.uptimeMillis() - 2000
        val fallbackInput: (MotionEvent) -> Boolean = board::onTouchEvent
        val calibrated = BoardInput(board, board.editor, BoardRenderer()) { event, _, index, _ ->
            if (event.pen(index)) null else TouchContact(screen, event.getTouchMajor(index), event.getTouchMinor(index))
        }
        fun touch(action: Int, age: Long, point: Vec, diameter: Float, deliver: (MotionEvent) -> Boolean) {
            val pixel = board.worldToScreen(point)
            val pointer = MotionEvent.PointerProperties().apply { id = 7; toolType = MotionEvent.TOOL_TYPE_FINGER }
            val sample = MotionEvent.PointerCoords().apply {
                x = pixel.x
                y = pixel.y
                this.size = .98f
                pressure = 1f
                touchMajor = diameter
                touchMinor = diameter * .72f
            }
            val event = MotionEvent.obtain(base, base + age, action, 1, arrayOf(pointer), arrayOf(sample),
                0, 0, 1f, 1f, -1, 0, InputDevice.SOURCE_TOUCHSCREEN, 0)
            try { check(deliver(event)) } finally { event.recycle() }
        }
        fun trace(diameter: Float, age: Long, deliver: (MotionEvent) -> Boolean, end: Int) {
            touch(MotionEvent.ACTION_DOWN, age, Vec(175f, 136f), diameter, deliver)
            touch(MotionEvent.ACTION_MOVE, age + 30L, Vec(179f, 136f), diameter, deliver)
            touch(MotionEvent.ACTION_MOVE, age + 110L, Vec(201f, 136f), diameter, deliver)
            check(board.editor.page.elements == original)
            touch(end, age + 150L, Vec(201f, 136f), 0f, deliver)
        }

        trace(45f, 0L, fallbackInput, MotionEvent.ACTION_UP)
        check(board.editor.page.elements.dropLast(1) == original)
        board.undo()
        board.palmOptions = BoardPalmOptions(mode = BoardPalmMode.CALIBRATED_ERASE, calibration = calibration)
        trace(45f, 220L, fallbackInput, MotionEvent.ACTION_UP)
        check(board.editor.page.elements.dropLast(1) == original)
        board.undo()
        proof.put("ordinaryTouchPreservedInk", true).put("unknownDeviceDidNotErase", true)

        trace(45f, 440L, calibrated::touch, MotionEvent.ACTION_CANCEL)
        check(board.editor.page.elements == original && !board.canUndo)
        proof.put("cancelRolledBackPreview", true)
        trace(45f, 660L, calibrated::touch, MotionEvent.ACTION_UP)
        val cut = board.editor.page.elements
        val remnants = cut.filterIsInstance<Stroke>().filter { it.layer == 0 }
        check(remnants.size == 2 && ink !in cut && otherLayer in cut && locked in cut)
        board.undo()
        check(board.editor.page.elements == original && !board.canUndo)
        board.redo()
        check(board.editor.page.elements == cut)
        proof.put("areaEraseRemnants", remnants.size).put("oneUndoAndRedo", true)
            .put("lockedAndOtherLayerPreserved", true).put("syntheticContactSource", true)
        File(filesDir, "palm-input-proof.json").writeText(proof.toString())
    }

    val deadline = SystemClock.uptimeMillis() + 3000L
    var previous: Triple<Int, Int, Affine>? = null
    var stable = 0
    fun frame() {
        if (isFinishing || isDestroyed || !board.isAttachedToWindow) return
        val current = Triple(board.width, board.height, board.worldToScreen)
        stable = if (current == previous && board.hasWindowFocus() && !board.isLayoutRequested) stable + 1 else 0
        previous = current
        if (stable >= 4) run() else {
            check(SystemClock.uptimeMillis() < deadline) { "Palm probe viewport did not settle" }
            board.postOnAnimation(::frame)
        }
    }
    board.postOnAnimation(::frame)
}
