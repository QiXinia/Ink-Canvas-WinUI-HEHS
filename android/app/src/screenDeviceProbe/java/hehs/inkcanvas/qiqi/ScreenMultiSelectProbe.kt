package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.board.BoardFile
import hehs.inkcanvas.qiqi.board.BoardPage
import hehs.inkcanvas.qiqi.board.BoardSnapshot
import hehs.inkcanvas.qiqi.board.Deck
import hehs.inkcanvas.qiqi.board.InkStyle
import hehs.inkcanvas.qiqi.board.InkTaper
import hehs.inkcanvas.qiqi.board.InkTool
import hehs.inkcanvas.qiqi.board.Sample
import hehs.inkcanvas.qiqi.board.ShapeSource
import hehs.inkcanvas.qiqi.board.Stroke
import hehs.inkcanvas.qiqi.board.Vec
import hehs.inkcanvas.qiqi.board.newId
import java.io.File
import org.json.JSONArray
import org.json.JSONObject

/** Synthetic artwork with real UI controls and device input handled by the Android 10 test script. */
internal fun ScreenProbeActivity.prepareMultiSelectProbe(lasso: Boolean) {
    if (board.width <= 0 || board.height <= 0) {
        board.postOnAnimation { if (!isFinishing && !isDestroyed) prepareMultiSelectProbe(lasso) }
        return
    }
    val viewport = Vec(420f, 380f)
    val group = ShapeSource(newId(), "inkcanvas.shape", "")
    fun line(name: String, x: Float, y: Float, right: Float, bottom: Float, color: Int, order: Long,
             source: ShapeSource? = null, layer: Int = 0) = Stroke(
        listOf(Sample(Vec(x, y), width = 4f), Sample(Vec(right, bottom), width = 4f)),
        InkStyle(color = color, width = 4f, taper = InkTaper.NONE), id = name,
        source = source, shape = source != null, layer = layer, order = order)
    val lower = line("lower", 52f, 74f, 189f, 211f, 0xffc03248.toInt(), 1)
    val upper = line("upper", 110f, 158f, 164f, 104f, 0xff067b5a.toInt(), 2)
    val first = line("first", 244f, 83f, 347f, 83f, 0xff392c82.toInt(), 3, group)
    val second = line("second", 244f, 167f, 347f, 167f, 0xff392c82.toInt(), 4, group)
    val other = line("other", 46f, 305f, 346f, 305f, 0xffa36700.toInt(), 5, layer = 1)
    val page = BoardPage(listOf(lower, upper, first, second, other), layers = 2, viewport = viewport)
    board.load(BoardSnapshot(BoardFile(main = Deck(listOf(page))), 0L, viewport))
    board.requireFullRegionSelection = false
    board.tool = if (lasso) InkTool.LASSO else InkTool.SELECT
    val proof = File(filesDir, "multi-select-proof.json")
    val controls = mapOf("lower" to Vec(76f, 98f), "upper" to Vec(137f, 131f), "first" to Vec(292f, 83f),
        "second" to Vec(292f, 167f), "other" to Vec(173f, 305f), "blank" to Vec(187f, 268f))
    var last = ""
    fun publish() {
        val origin = IntArray(2).also(board::getLocationOnScreen)
        val pixels = JSONObject()
        for ((name, position) in controls) {
            val point = board.worldToScreen(position)
            pixels.put(name, JSONArray().put((point.x + origin[0]).toInt()).put((point.y + origin[1]).toInt()))
        }
        val result = JSONObject().put("tool", board.tool.name).put("multi", board.multiSelect)
            .put("selected", JSONArray(board.editor.selection.sorted())).put("points", pixels)
            .put("order", JSONArray(board.editor.page.ordered.map { it.id })).put("undo", board.canUndo).toString()
        if (last != result) {
            proof.writeText(result)
            last = result
        }
    }
    val changed = board.onChanged
    board.onChanged = { changed?.invoke(); publish() }
    board.postOnAnimation { publish() }
}
