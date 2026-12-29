package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.board.Affine
import hehs.inkcanvas.qiqi.board.BoardFile
import hehs.inkcanvas.qiqi.board.BoardPage
import hehs.inkcanvas.qiqi.board.BoardSnapshot
import hehs.inkcanvas.qiqi.board.Deck
import hehs.inkcanvas.qiqi.board.InkTool
import hehs.inkcanvas.qiqi.board.SmartScriptMode
import hehs.inkcanvas.qiqi.board.SmartScriptSettings
import hehs.inkcanvas.qiqi.board.Vec

/** Shows production style controls over an isolated handwriting sample. */
internal fun ScreenProbeActivity.showSmartScriptStylePanel(panel: String) {
    val viewport = Vec(400f, 580f)
    val transform = Affine.scale(1.7f).then(Affine.translate(Vec(45f, 212f)))
    val elements = SmartScriptSample(0xff0d355b.toInt()).original.map { it.transformed(transform) }
    val page = BoardPage(elements, viewport = viewport)
    board.load(BoardSnapshot(BoardFile(main = Deck(listOf(page))), 0L, viewport))
    board.smartScriptSettings = SmartScriptSettings(mode = SmartScriptMode.STRONG)
    when (panel) {
        "settings" -> menus.smartScript()
        "selection" -> {
            board.tool = InkTool.LASSO
            board.editor.selectRegion(full = true) { it.id != elements.last().id }
            menus.smartScript(selected = true)
        }
    }
}
