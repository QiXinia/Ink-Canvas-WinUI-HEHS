package hehs.inkcanvas.qiqi.classroom

import android.animation.ValueAnimator
import android.net.Uri
import android.os.Handler
import android.os.Looper
import android.text.InputFilter
import android.text.InputType
import android.util.TypedValue
import android.view.Gravity
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.view.inputmethod.EditorInfo
import android.widget.LinearLayout
import hehs.inkcanvas.qiqi.FeatureHost
import hehs.inkcanvas.qiqi.InkChoice
import java.util.concurrent.Executors
import java.util.concurrent.Future

internal class LotteryPanel(host: FeatureHost) : ClassroomPage(host) {
    override val title get() = tr("board.more.lottery")
    private val defaults = host.activity.getSharedPreferences("workspace", 0)
    private val engine = ClassroomLottery().apply {
        noRepeat = defaults.getBoolean("lottery.noRepeat", false)
    }
    private var namesText = ""
    private var rulesText = ""
    var drawCount = defaults.getInt("lottery.drawCount", 1).coerceIn(1, minOf(99, engine.poolSize))
        private set
    val maxCount get() = minOf(99, engine.poolSize)
    var noRepeat: Boolean
        get() = engine.noRepeat
        set(value) {
            engine.noRepeat = value
            defaults.edit().putBoolean("lottery.noRepeat", value).apply()
        }
    private var single = false
    private var result = emptyList<String>()
    private val animation = Handler(Looper.getMainLooper())
    private val worker = Executors.newSingleThreadExecutor()
    private var pendingImport: Future<*>? = null
    private var generation = 0
    private var preview: String? = null
    private var renderPreview: ((String) -> Unit)? = null

    fun open() = present()

    override fun render(panel: LinearLayout) {
        val rolling = preview != null
        val roster = icon("dialogs.lottery.rosterManage", "People", ::manage)
        val history = icon("dialogs.lottery.results", "History", ::history)
        val insert = icon("app.construction.insertBoard", "Import") {
            cancelAnimation()
            insert(result.joinToString("\n"))
        }
        val settings = icon("dialogs.lottery.settings", "Settings", ::settings)
        for (control in listOf(roster, history, insert, settings)) {
            control.isEnabled = !rolling && (control != history || engine.history.isNotEmpty()) &&
                (control != insert || result.isNotEmpty())
            control.alpha = if (control.isEnabled) 1f else .38f
        }
        panel.addView(header(roster, history, insert, settings), MATCH_PARENT, WRAP_CONTENT)

        val area = ui.row(vertical = !layout.side && !layout.tablet)
        val stage = ui.row(vertical = true).apply {
            background = ui.round(ui.card, 16, ui.border)
            setPadding(dp(10), dp(10), dp(10), dp(10))
        }
        val stageTitle = when {
            rolling -> tr("dialogs.lottery.rollingCount", minOf(drawCount, engine.remaining))
            result.isEmpty() -> tr("dialogs.lottery.ready")
            else -> tr("dialogs.lottery.resultCount", result.size)
        }
        stage.addView(caption(stageTitle), MATCH_PARENT, WRAP_CONTENT)
        renderPreview = null
        if (rolling || result.size <= 1) {
            val value = preview ?: result.singleOrNull()
            val display = ui.label(value ?: tr("dialogs.lottery.rosterChip", engine.poolSize),
                40f, ui.accent, true).apply {
                gravity = Gravity.CENTER
                maxLines = 4
                if (!rolling) accessibilityLiveRegion = View.ACCESSIBILITY_LIVE_REGION_POLITE
                setAutoSizeTextTypeUniformWithConfiguration(14, if (value == null) 40 else 84,
                    2, TypedValue.COMPLEX_UNIT_SP)
            }
            stage.addView(display, down())
            if (rolling) renderPreview = { display.text = it }
        } else {
            val columns = ui.row()
            val groups = if (layout.width < 500) listOf(result.joinToString("\n"))
                else ClassroomLottery.splitGroups(result)
            for (group in groups) {
                val cell = ui.label(group, if (groups.size > 1) 22f else 28f, ui.accent, true).apply {
                    gravity = Gravity.CENTER
                    setLineSpacing(dp(4).toFloat(), 1f)
                }
                columns.addView(cell, across(inset = 2))
            }
            stage.addView(scroll(columns), down())
        }
        val controls = ui.row(vertical = true)
        val strategy = if (engine.noRepeat) tr("dialogs.lottery.remaining", engine.remaining)
            else tr("dialogs.lottery.strategy.uniform")
        controls.addView(caption(tr("dialogs.lottery.summaryMini", engine.poolSize, strategy)))
        val count = ui.row()
        val decrease = icon("dialogs.lottery.decrease", "CalculatorSubtract") { setCount(drawCount - 1) }
        val increase = icon("dialogs.lottery.increase", "CalculatorAddition") { setCount(drawCount + 1) }
        decrease.isEnabled = !rolling && drawCount > 1
        increase.isEnabled = !rolling && drawCount < minOf(99, engine.poolSize)
        for (button in listOf(decrease, increase)) button.alpha = if (button.isEnabled) 1f else .38f
        count.addView(decrease, dp(48), dp(48))
        count.addView(ui.action(tr("dialogs.lottery.quickCount", drawCount), "", tinted = true,
            enabled = !rolling, action = ::settings), across(inset = 2))
        count.addView(increase, dp(48), dp(48))
        controls.addView(count, MATCH_PARENT, WRAP_CONTENT)

        val draw = when {
            engine.remaining == 0 -> ui.action(tr("dialogs.lottery.resetRound"), "Refresh",
                selected = true, action = ::reset)
            rolling -> ui.action(tr("app.lottery.rolling"), "Shuffle", enabled = false) {}
            else -> ui.action(tr(if (result.isEmpty()) "dialogs.lottery.roll" else "app.lottery.drawAgain"),
                "Shuffle", selected = true, action = ::roll)
        }
        controls.addView(draw, MATCH_PARENT, WRAP_CONTENT)
        if (engine.remaining == 0) controls.addView(caption(tr("dialogs.lottery.roundExhausted")))
        if (layout.side || layout.tablet) {
            area.addView(stage, across(inset = 4, height = MATCH_PARENT))
            area.addView(scroll(controls), dp(if (layout.tablet) 284 else 228), MATCH_PARENT)
        } else {
            area.addView(stage, down())
            area.addView(controls, MATCH_PARENT, WRAP_CONTENT)
        }
        panel.addView(area, down())
    }

    fun setCount(value: Int) {
        drawCount = value.coerceIn(1, maxCount)
        defaults.edit().putInt("lottery.drawCount", drawCount).apply()
        layoutChanged()
    }

    private fun reset() {
        cancelAnimation()
        engine.reset()
        result = emptyList()
        layoutChanged()
        host.message(tr("dialogs.lottery.newRound"))
    }

    private fun roll() {
        if (preview != null || engine.remaining == 0) return
        cancelAnimation()
        fun finish() {
            preview = null
            result = engine.draw(drawCount)
            layoutChanged()
            if (single) animation.postDelayed({ dismiss() }, 1500)
        }
        if (!ValueAnimator.areAnimatorsEnabled()) return finish()
        val sequence = engine.flicker()
        preview = engine.name(sequence.first())
        layoutChanged()
        sequence.drop(1).forEachIndexed { index, entry ->
            animation.postDelayed({
                preview = engine.name(entry)
                renderPreview?.invoke(preview.orEmpty())
            }, (index + 1) * 150L)
        }
        animation.postDelayed({ finish() }, sequence.size * 150L)
    }

    private fun cancelAnimation() {
        animation.removeCallbacksAndMessages(null)
        preview = null
        renderPreview = null
    }

    private fun settings() {
        cancelAnimation()
        sheet(tr("dialogs.lottery.settings")) {
            var count = drawCount
            var pool = engine.peopleCount
            var unique = engine.noRepeat
            var autoClose = single
            if (engine.names.isEmpty()) {
                slider(tr("dialogs.lottery.peopleCount"), pool, 1..200) { pool = it }
            }
            slider(tr("dialogs.lottery.countTitle"), count, 1..99) { count = it }
            section(tr("dialogs.lottery.samplingMode"))
            val uniqueLabel = text("")
            val singleLabel = text("")
            fun refresh() {
                uniqueLabel.text = tr(if (unique) "app.lottery.noRepeatOn" else "app.lottery.noRepeatOff")
                singleLabel.text = tr(if (autoClose) "app.lottery.singleOn" else "app.lottery.singleOff")
            }
            refresh()
            choices(
                InkChoice(tr("settings.lottery.noRepeat.title")) { unique = !unique; refresh() },
                InkChoice(tr("floatingBar.more.lotteryQuick")) { autoClose = !autoClose; refresh() }
            )
            choices(
                InkChoice(tr("dialogs.lottery.resetRound"), "Refresh") { dismiss(); reset() },
                InkChoice(tr("dialogs.common.save"), "Save", selected = true) {
                    if (engine.names.isEmpty() && pool != engine.peopleCount) result = emptyList()
                    engine.setRoster(engine.names, pool)
                    noRepeat = unique
                    single = autoClose
                    dismiss()
                    setCount(count)
                }
            )
        }
    }

    private fun history() {
        cancelAnimation()
        sheet(tr("dialogs.lottery.results")) {
            val separator = tr("dialogs.lottery.historySeparator")
            choices(engine.history.asReversed().map { entries ->
                val title = entries.take(5).joinToString(separator) +
                    if (entries.size > 5) tr("dialogs.lottery.historyMore", entries.size) else ""
                InkChoice(title) {
                    result = entries
                    dismiss()
                    layoutChanged()
                }
            }, columns = 1)
        }
    }

    private fun manage() {
        cancelAnimation()
        cancelImport()
        sheet(tr("dialogs.lottery.rosterManage")) {
            text(tr("dialogs.roster.hint"))
            val editor = input(namesText, tr("app.lottery.namesPlaceholder"), singleLine = false).apply {
                filters = arrayOf(InputFilter.LengthFilter(ClassroomRoster.MAX_EDITOR))
                contentDescription = tr("dialogs.roster.accessible")
                imeOptions = imeOptions or EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING
                inputType = inputType or InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS
                isSaveEnabled = false
                importantForAutofill = View.IMPORTANT_FOR_AUTOFILL_NO
            }
            val rules = input(rulesText, tr("app.lottery.replacePlaceholder"), singleLine = false).apply {
                filters = arrayOf(InputFilter.LengthFilter(ClassroomRoster.MAX_RULES))
                contentDescription = tr("app.lottery.replacements")
                imeOptions = imeOptions or EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING
                inputType = inputType or InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS
                isSaveEnabled = false
                importantForAutofill = View.IMPORTANT_FOR_AUTOFILL_NO
                if (rulesText.isEmpty()) visibility = View.GONE
            }
            val status = text(tr("dialogs.roster.count", engine.names.size))
            val token = ++generation
            onClose = {
                if (token == generation) cancelImport()
            }
            choices(
                InkChoice(tr("dialogs.lottery.importAccessible"), "OpenFile") {
                    if (pendingImport == null) host.pick(listOf("text/plain", "text/csv", "text/tab-separated-values",
                        "application/vnd.ms-excel", "application/octet-stream")) { source ->
                        if (source != null && generation == token && visible && active) {
                            status.text = tr("mobile.loading")
                            editor.isEnabled = false
                            readRoster(source, token) { names, message ->
                                editor.isEnabled = true
                                if (names != null) editor.setText(names)
                                status.text = message
                            }
                        }
                    }
                },
                InkChoice(tr("app.lottery.replacements"), "Edit") {
                    rules.visibility = if (rules.visibility == View.VISIBLE) View.GONE else View.VISIBLE
                    show()
                }
            )
            choices(
                InkChoice(tr("dialogs.common.cancel")) { dismiss() },
                InkChoice(tr("dialogs.roster.save"), "Save", selected = true) {
                    if (pendingImport != null) return@InkChoice
                    val nextText = editor.text.toString()
                    val nextRules = rules.text.toString()
                    val names = runCatching {
                        ClassroomRoster.applyRules(ClassroomRoster.parse(nextText), nextRules)
                    }.getOrNull()
                    if (names == null || names.isEmpty() && nextText.isNotBlank()) {
                        status.text = tr("app.lottery.noNamesParsed")
                        status.setTextColor(ui.danger)
                    } else {
                        if (names != engine.names) result = emptyList()
                        namesText = nextText
                        rulesText = nextRules
                        engine.setRoster(names)
                        dismiss()
                        setCount(drawCount)
                    }
                }
            )
        }
    }

    private fun readRoster(source: Uri, token: Int, callback: (String?, String) -> Unit) {
        pendingImport = worker.submit {
            val result = runCatching {
                checkNotNull(activity.contentResolver.openInputStream(source)).use { input ->
                    val names = ClassroomRoster.read(input)
                    val text = ClassroomRoster.editable(names)
                    require(text.length <= ClassroomRoster.MAX_EDITOR)
                    names.size to text
                }
            }.getOrNull()
            activity.runOnUiThread {
                if (token == generation && active && visible) {
                    pendingImport = null
                    when {
                        result == null -> callback(null, tr("dialogs.lottery.rosterLoadFailed"))
                        result.first == 0 -> callback(null, tr("app.lottery.noNamesParsed"))
                        else -> callback(result.second, tr("app.lottery.imported", result.first))
                    }
                }
            }
        }
    }

    private fun cancelImport() {
        generation++
        pendingImport?.cancel(true)
        pendingImport = null
    }

    override fun dismiss() {
        cancelImport()
        cancelAnimation()
        super.dismiss()
    }

    override fun close() {
        super.close()
        worker.shutdownNow()
        namesText = ""
        rulesText = ""
        engine.setRoster(emptyList())
        result = emptyList()
    }
}
