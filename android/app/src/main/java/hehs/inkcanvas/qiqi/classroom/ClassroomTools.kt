package hehs.inkcanvas.qiqi.classroom

import hehs.inkcanvas.qiqi.FeatureHost
import hehs.inkcanvas.qiqi.InkChoice
import hehs.inkcanvas.qiqi.InkSheet

/** Owns one activity's session. No roster, scores or results are sent to another service. */
internal class ClassroomTools(private val host: FeatureHost) : AutoCloseable {
    private val timer = TimerPanel(host)
    private val lottery = LotteryPanel(host)
    private val scores = ScorePanel(host)
    private val calculator = CalculatorPanel(host)
    private val spotlight = SpotlightPanel(host)
    private var menu: InkSheet? = null
    private var closed = false

    fun open() {
        if (closed || host.activity.isFinishing || host.activity.isDestroyed) return
        menu?.dismiss()
        val next = InkSheet(host.ui, host.str("settings.classroom.section.tools"), host.layout)
        menu = next
        fun tool(key: String, glyph: String, action: () -> Unit) = InkChoice(host.str(key), glyph) {
            next.dismiss()
            if (menu === next) menu = null
            if (!closed) action()
        }
        next.choices(
            tool("dialogs.countdown.mode.countdown", "Stopwatch") { timer.open(false) },
            tool("board.more.lottery", "People", lottery::open),
            tool("dialogs.countdown.mode.stopwatch", "Ringer") { timer.open(true) },
            tool("app.classroom.scoreboard", "ViewAll", scores::open),
            tool("app.window.spotlight", "Brightness", spotlight::open),
            tool("app.classroom.calculator", "Calculator", calculator::open)
        )
        next.onClose = { if (menu === next) menu = null }
        next.show()
    }

    fun layoutChanged() {
        if (closed) return
        if (menu != null) open()
        timer.layoutChanged()
        lottery.layoutChanged()
        scores.layoutChanged()
        calculator.layoutChanged()
        spotlight.layoutChanged()
    }

    override fun close() {
        if (closed) return
        closed = true
        menu?.dismiss()
        menu = null
        timer.close()
        lottery.close()
        scores.close()
        calculator.close()
        spotlight.close()
    }
}
