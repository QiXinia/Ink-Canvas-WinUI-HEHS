package hehs.inkcanvas.qiqi

import android.graphics.Bitmap
import android.os.SystemClock
import android.view.MotionEvent
import hehs.inkcanvas.qiqi.board.*
import java.io.ByteArrayOutputStream
import java.io.File
import org.json.JSONArray
import org.json.JSONObject

/** Draw and erase through the live Android canvas with no device sensor input. */
internal fun ScreenProbeActivity.proveLassoEraser(phase: Int) {
    require(phase in 0..2 && board.width > 0 && board.height > 0)
    val size = Vec(420f, 300f)
    val pixels = Bitmap.createBitmap(8, 8, Bitmap.Config.ARGB_8888)
    val paperBytes = try {
        pixels.eraseColor(0xfff3f2ea.toInt())
        ByteArrayOutputStream().also { pixels.compress(Bitmap.CompressFormat.PNG, 100, it) }.toByteArray()
    } finally {
        pixels.recycle()
    }
    val paper = BoardObject(ObjectKind.IMAGE, Box(0f, 0f, size.x, size.y), data = paperBytes,
        locked = true, order = 0, isPageBackground = true)
    fun mark(a: Vec, b: Vec, color: Int, order: Long, group: ShapeSource? = null, layer: Int = 0) = Stroke(
        listOf(a, b).map { Sample(it, width = 4f) }, InkStyle(color = color, taper = InkTaper.NONE, width = 4f),
        layer = layer, shape = group != null, source = group, order = order)
    val group = ShapeSource(newId(), "inkcanvas.shape", "")
    val crossing = mark(Vec(15f, 100f), Vec(255f, 100f), 0xff236ed5.toInt(), 1L)
    val left = mark(Vec(48f, 143f), Vec(136f, 143f), 0xffc95b15.toInt(), 2L, group)
    val right = mark(Vec(222f, 143f), Vec(304f, 143f), 0xffc95b15.toInt(), 3L, group)
    val otherLayer = mark(Vec(89f, 162f), Vec(155f, 162f), 0xff8341aa.toInt(), 4L, layer = 1)
    val outside = mark(Vec(198f, 207f), Vec(340f, 207f), 0xff177746.toInt(), 5L)
    val text = BoardObject(ObjectKind.TEXT, Box(46f, 178f, 132f, 212f), text = "QA", order = 6L)
    val elements = listOf(paper, crossing, left, right, otherLayer, outside, text)
    val page = BoardPage(elements, layers = 2, viewport = size, slide = BoardSlide(newId(), size))
    board.load(BoardSnapshot(BoardFile(main = Deck(listOf(page))), 0L, size))
    board.tool = InkTool.ERASER
    val names = elements.map(Element::id).zip(listOf("paper", "crossing", "groupLeft", "groupRight",
        "otherLayer", "outside", "text")).toMap()
    fun visible() = board.editor.page.elements.map { names.getValue(it.id) }
    fun writeProof(proof: JSONObject) {
        proof.put("phase", phase).put("armed", board.eraseLasso)
            .put("visible", JSONArray(visible()))
            .put("lockedBackgroundPreserved", board.editor.page.pageBackground?.id == paper.id)
        File(filesDir, "lasso-eraser-proof.json").writeText(proof.toString())
    }
    fun trace() {
        val proof = JSONObject()
        check(board.eraseLasso)
        val loop = Box(30f, 75f, 171f, 224f).corners()
        val start = SystemClock.uptimeMillis()
        var time = start
        fun touch(action: Int, point: Vec) {
            val pixel = board.worldToScreen(point)
            val event = MotionEvent.obtain(start, time, action, pixel.x, pixel.y, 0)
            time += 16
            try { check(board.onTouchEvent(event)) } finally { event.recycle() }
        }
        touch(MotionEvent.ACTION_DOWN, loop.first())
        loop.drop(1).forEach { touch(MotionEvent.ACTION_MOVE, it) }
        check(board.editor.page.elements == elements && !board.canUndo)
        proof.put("previewKeptAllObjects", true)
        if (phase == 2) {
            touch(MotionEvent.ACTION_UP, loop.first())
            check(board.editor.page.elements == listOf(paper, otherLayer, outside) && board.canUndo)
            board.undo()
            check(board.editor.page.elements == elements && !board.canUndo)
            board.redo()
            check(board.editor.page.elements == listOf(paper, otherLayer, outside))
            proof.put("oneUndoRestoredOrder", true)
        }
        writeProof(proof)
    }

    if (phase == 0) {
        writeProof(JSONObject())
        return
    }
    // A late inset pass can resize the content on Android 10 and cancel an in-flight gesture.
    // Wait through actual frames instead of racing the first layout in this cold-start probe.
    val deadline = SystemClock.uptimeMillis() + 2500
    var previousFrame: Triple<Int, Int, Affine>? = null
    var stableFrames = 0
    fun afterLayoutFrame() {
        if (isFinishing || isDestroyed || !board.isAttachedToWindow) return
        val frame = Triple(board.width, board.height, board.worldToScreen)
        stableFrames = if (board.hasWindowFocus() && !board.isLayoutRequested && frame == previousFrame) stableFrames + 1 else 0
        previousFrame = frame
        if (stableFrames >= 4) trace() else {
            check(SystemClock.uptimeMillis() < deadline) { "The lasso probe viewport did not settle" }
            board.postOnAnimation(::afterLayoutFrame)
        }
    }
    board.postOnAnimation(::afterLayoutFrame)
}
