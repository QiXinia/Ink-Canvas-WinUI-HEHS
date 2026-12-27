package hehs.inkcanvas.qiqi.classroom

import android.text.InputFilter
import android.util.TypedValue
import android.view.Gravity
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.LinearLayout
import android.widget.TextView
import hehs.inkcanvas.qiqi.FeatureHost
import hehs.inkcanvas.qiqi.InkChoice

internal class ScorePanel(host: FeatureHost) : ClassroomPage(host) {
    private val board = Scoreboard()
    override val title get() = tr("app.classroom.scoreboard")
    fun open() = present()

    private fun team(index: Int): String =
        board.teams[index].name.ifBlank { tr("app.classroom.team", index + 1) }

    override fun render(panel: LinearLayout) {
        val counterViews = mutableListOf<TextView>()
        lateinit var update: () -> Unit
        val undo = icon("board.toolbar.undo", "Undo") {
            val previous = board.teams
            board.undo()
            if (previous.size == board.teams.size && previous.indices.all { previous[it].name == board.teams[it].name }) {
                update()
            } else layoutChanged()
        }
        val reset = icon("app.classroom.resetScores", "Refresh") {
            board.reset()
            update()
        }
        panel.addView(header(
            undo, reset, icon("app.classroom.teams", "Settings", ::edit),
            icon("app.construction.insertBoard", "Import") {
                insert(board.teams.indices.joinToString("\n") { index ->
                    team(index) + "   " + number(board.teams[index].points)
                })
            }
        ), MATCH_PARENT, WRAP_CONTENT)

        val size = board.teams.size
        val columns = when {
            size == 2 && layout.width < 540 && layout.height >= 550 -> 1
            size <= 2 -> 2
            layout.width >= 920 && size >= 7 -> 4
            layout.width >= 640 && size in 3..6 -> 3
            else -> 2
        }
        val rows = (size + columns - 1) / columns
        val cardHeight = maxOf(176, (layout.height - if (layout.tablet) 116 else 76) / rows)
        val grid = ui.row(vertical = true)
        repeat(rows) { row ->
            val group = ui.row()
            repeat(columns) { column ->
                val index = row * columns + column
                if (index < size) {
                    val counter = ui.label("", 44f, ui.accent, true)
                    counterViews += counter
                    val tile = tile(index, counter) { delta ->
                        board.update(index, delta)
                        update()
                    }
                    group.addView(tile, across(inset = 4, height = MATCH_PARENT))
                } else group.addView(View(activity), across(inset = 4))
            }
            grid.addView(group, MATCH_PARENT, dp(cardHeight))
        }
        panel.addView(scroll(grid), down())
        update = { refresh(counterViews, undo, reset) }
        update()
    }

    private fun refresh(views: List<TextView>, undo: View, reset: View) {
        undo.isEnabled = board.canUndo
        reset.isEnabled = board.teams.any { it.points != 0 }
        undo.alpha = if (undo.isEnabled) 1f else .38f
        reset.alpha = if (reset.isEnabled) 1f else .38f
        val best = board.teams.maxOf { it.points }
        val leader = board.teams.indices.singleOrNull { board.teams[it].points == best }
        for ((index, score) in views.withIndex()) {
            val points = board.teams[index].points
            score.text = number(points)
            score.contentDescription = team(index) + " " + score.text
            score.setTextColor(if (points < 0) ui.danger else ui.accent)
            (score.parent as View).background =
                if (leader == index) ui.round(ui.highlight, 16, ui.accent) else ui.round(ui.card, 16, ui.border)
        }
    }

    private fun tile(index: Int, score: TextView, change: (Int) -> Unit) = ui.row(vertical = true).apply {
        val name = team(index)
        setPadding(dp(4), dp(6), dp(4), dp(6))
        val label = ui.label(name, 18f, bold = true).apply {
            gravity = Gravity.CENTER
            maxLines = 2
            setAutoSizeTextTypeUniformWithConfiguration(12, 22, 1, TypedValue.COMPLEX_UNIT_SP)
        }
        addView(label, MATCH_PARENT, dp(46))
        score.gravity = Gravity.CENTER
        score.maxLines = 1
        score.setAutoSizeTextTypeUniformWithConfiguration(18, if (layout.tablet) 204 else 120,
            2, TypedValue.COMPLEX_UNIT_SP)
        score.accessibilityLiveRegion = View.ACCESSIBILITY_LIVE_REGION_POLITE
        addView(score, down())
        val buttons = ui.row()
        for (delta in intArrayOf(-1, 1)) {
            val text = tr(if (delta < 0) "app.classroom.subtractPoint" else "app.classroom.addPoint")
            val glyph = if (delta < 0) "CalculatorSubtract" else "CalculatorAddition"
            val control = ui.action(text, glyph, caption = widthEnough(), selected = delta > 0) { change(delta) }
            control.contentDescription = "$name $text"
            buttons.addView(control, across(inset = 2, height = dp(50)))
        }
        addView(buttons, MATCH_PARENT, WRAP_CONTENT)
    }

    private fun widthEnough() = layout.width >= 710 && board.teams.size <= 2

    private fun edit() {
        sheet(tr("app.classroom.teams")) {
            var count = board.teams.size
            val editors = (0 until 8).map { index ->
                val hint = tr("app.classroom.team", index + 1)
                input(board.teams.getOrNull(index)?.name.orEmpty(), hint).apply {
                    filters = arrayOf(InputFilter.LengthFilter(32))
                    contentDescription = hint
                    visibility = if (index < count) View.VISIBLE else View.GONE
                }
            }
            slider(tr("app.classroom.teams"), count, 2..8) { value ->
                count = value
                editors.forEachIndexed { index, view ->
                    view.visibility = if (index < value) View.VISIBLE else View.GONE
                }
                show()
            }
            choices(
                InkChoice(tr("dialogs.common.cancel")) { dismiss() },
                InkChoice(tr("dialogs.common.save"), "Save", selected = true) {
                    board.edit(editors.take(count).map { it.text.toString() })
                    dismiss()
                    layoutChanged()
                }
            )
        }
    }
}
