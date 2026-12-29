package hehs.inkcanvas.qiqi

import android.os.SystemClock
import android.view.MotionEvent
import hehs.inkcanvas.qiqi.board.*
import org.json.JSONArray
import org.json.JSONObject
import java.io.File

/** Sends controlled touch gestures through the real canvas in the isolated test app. */
internal fun ScreenProbeActivity.proveBoardSelection(phase: Int) {
    require(phase in 0..2 && board.width > 0 && board.height > 0)
    fun stroke(a: Vec, b: Vec, color: Int, group: ShapeSource? = null) = Stroke(
        listOf(a, b).map { Sample(it, .5f, 4f, hasPressure = true) },
        InkStyle(color = color, width = 4f, taper = InkTaper.NONE), shape = group != null, source = group)
    val group = ShapeSource(newId(), "inkcanvas.shape", "")
    val inside = stroke(Vec(45f, 96f), Vec(118f, 96f), 0xffc53946.toInt())
    val crossing = stroke(Vec(76f, 131f), Vec(218f, 131f), 0xff0067c0.toInt())
    val part = stroke(Vec(50f, 162f), Vec(126f, 162f), 0xff177746.toInt(), group)
    val otherPart = stroke(Vec(179f, 162f), Vec(221f, 162f), 0xff177746.toInt(), group)
    val ring = listOf(Box(252f, 77f, 365f, 184f).corners(), Box(275f, 101f, 342f, 160f).corners())
    val fill = Stroke(ring.flatten().map { Sample(it, width = 1f) }, InkStyle(color = 0xffd19845.toInt()),
        shape = true, source = ShapeSource(newId(), "inkcanvas.shape", "", ring.map { it.size }))
    val page = BoardPage(listOf(inside, crossing, part, otherPart, fill), viewport = Vec(420f, 300f))
    board.load(BoardSnapshot(BoardFile(main = Deck(listOf(page))), 0L, page.viewport))
    board.tool = InkTool.LASSO
    board.requireFullRegionSelection = phase == 0

    val loop = Box(25f, 72f, 148f, 183f).corners()
    val down = SystemClock.uptimeMillis()
    var delay = 0L
    fun touch(action: Int, point: Vec) {
        val view = board.worldToScreen(point)
        val event = MotionEvent.obtain(down, down + delay, action, view.x, view.y, 0)
        delay += 12
        try { check(board.onTouchEvent(event)) } finally { event.recycle() }
    }
    touch(MotionEvent.ACTION_DOWN, loop[0])
    loop.drop(1).forEach { touch(MotionEvent.ACTION_MOVE, it) }
    touch(MotionEvent.ACTION_UP, loop[0])
    val names = mapOf(inside.id to "inside", crossing.id to "crossing", part.id to "groupLeft", otherPart.id to "groupRight")
    val chosen = board.editor.selection.map(names::getValue).sorted()
    check(chosen == if (phase == 0) listOf("inside") else listOf("crossing", "groupLeft", "groupRight", "inside"))
    var rotated = false
    if (phase == 2) {
        val before = checkNotNull(board.editor.selectionFrame)
        board.rotateSelection(26f)
        val after = checkNotNull(board.editor.selectionFrame)
        check(after.transform != before.transform)
        board.undo()
        check(board.editor.selectionFrame == before)
        board.redo()
        check(board.editor.selectionFrame == after)
        rotated = true
    }
    File(filesDir, "selection-device-proof.json").writeText(JSONObject().put("phase", phase)
        .put("selected", JSONArray(chosen)).put("rotationRestoredByRedo", rotated).toString())
}
