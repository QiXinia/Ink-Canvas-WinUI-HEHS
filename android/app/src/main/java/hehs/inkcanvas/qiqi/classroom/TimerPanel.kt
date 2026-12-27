package hehs.inkcanvas.qiqi.classroom

import android.media.AudioAttributes
import android.media.MediaPlayer
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import android.view.Gravity
import android.view.KeyEvent
import android.view.View
import android.view.ViewGroup
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.FrameLayout
import android.widget.LinearLayout
import hehs.inkcanvas.qiqi.FeatureHost
import hehs.inkcanvas.qiqi.InkChoice

internal class TimerPanel(host: FeatureHost) : ClassroomPage(host) {
    private val countdown = ClassroomClock()
    private val stopwatch = ClassroomClock(stopwatch = true)
    private var clock = countdown
    private var full = false
    private var face: ClockFace? = null
    private var subtract: View? = null
    private var badge: TimerBadge? = null
    private val handler = Handler(Looper.getMainLooper())
    private var player: MediaPlayer? = null
    override val title get() = tr(if (clock.stopwatch) "dialogs.countdown.mode.stopwatch"
        else "dialogs.countdown.mode.countdown")

    fun open(forward: Boolean) {
        clock = if (forward) stopwatch else countdown
        removeBadge()
        full = false
        present()
        refresh()
    }

    private fun refresh() {
        handler.removeCallbacksAndMessages(null)
        if (!active) return
        val now = SystemClock.elapsedRealtime()
        val foreground = activity.window.decorView.windowVisibility == View.VISIBLE
        val ended = countdown.tick(now)
        if (ended) {
            if (foreground && countdown.sound) signal()
            if (clock.stopwatch && foreground) host.message(tr("dialogs.countdown.roundEnded"))
            if (!clock.stopwatch) layoutChanged()
        }
        if (foreground || ended) updateTime(now)
        val delay = when {
            !stopwatch.running && !countdown.running -> return
            !foreground -> 1000
            clock.running && clock.stopwatch -> 50
            clock.running && badge == null -> countdownInterval(countdown.total)
            else -> 250
        }
        handler.postDelayed({ refresh() }, delay.toLong())
    }

    private fun updateTime(now: Long) {
        val tick = clock.read(now)
        val elapsed = clock.elapsedMs(now)
        val text = if (clock.stopwatch) formatElapsed(elapsed) else formatSeconds(tick.display)
        val warning = !clock.stopwatch && tick.display <= 10 && clock.state != ClockState.READY
        val progress = if (clock.stopwatch) (elapsed % 60_000L) / 60_000f else tick.ring.toFloat()
        face?.update(text, progress, warning)
        badge?.update(text, warning)
        subtract?.let {
            it.isEnabled = clock.canSubtractMinute(now)
            it.alpha = if (it.isEnabled) 1f else .38f
        }
    }

    private fun formatSeconds(value: Int): String {
        val hours = value / 3600
        val prefix = if (hours > 0) two(hours) + ":" else ""
        return prefix + two(value / 60 % 60) + ":" + two(value % 60)
    }

    private fun two(value: Int): String = if (value in 0..9) number(0) + number(value) else number(value)
    private fun formatElapsed(ms: Long) = formatSeconds((ms / 1000L).toInt()) + "." + two((ms / 10 % 100).toInt())

    private fun stateLabel(): String = when (clock.state) {
        ClockState.READY -> tr(if (clock.stopwatch) "dialogs.countdown.state.stopwatchReady" else "dialogs.countdown.state.ready")
        ClockState.FINISHED -> tr("dialogs.countdown.state.finished")
        ClockState.PAUSED -> tr("dialogs.countdown.state.paused")
        ClockState.RUNNING -> when {
            clock.stopwatch -> tr("dialogs.countdown.state.forward")
            clock.repeat -> tr("dialogs.countdown.state.round", clock.round.coerceAtMost(Int.MAX_VALUE.toLong()).toInt())
            else -> tr("dialogs.countdown.state.counting")
        }
    }

    private fun toggle() = change {
        val now = SystemClock.elapsedRealtime()
        if (!clock.tick(now)) clock.toggle(now)
    }

    private fun change(action: () -> Unit) {
        stopSignal()
        action()
        layoutChanged()
        refresh()
    }

    override fun shortcut(key: Int, event: KeyEvent): Boolean {
        if (key != KeyEvent.KEYCODE_SPACE) return false
        if (event.action == KeyEvent.ACTION_DOWN && event.repeatCount == 0) toggle()
        return true
    }

    override fun render(panel: LinearLayout) {
        panel.keepScreenOn = clock.running
        val pin = icon("app.countdown.compact", "Pin", ::compact)
        val display = icon(if (full) "dialogs.countdown.exitFullScreen" else "dialogs.countdown.fullScreen",
            if (full) "ReturnToWindow" else "FullScreen") {
            full = !full
            layoutChanged()
            refresh()
        }
        if (!full) panel.addView(header(pin, display), MATCH_PARENT, WRAP_CONTENT)
        val sideBySide = !full && (layout.side || layout.tablet)
        val area = ui.row(vertical = !sideBySide)
        val stage = ui.row(vertical = true)
        val adjustable = !clock.stopwatch && !clock.running && !full
        val screen = ClockFace(activity, ui, full)
        if (adjustable) {
            screen.isFocusable = true
            screen.contentDescription = tr("dialogs.countdown.tapTimeToAdjust")
            screen.setOnClickListener { duration() }
        }
        face = screen
        subtract = null
        stage.addView(screen, down())
        stage.addView(caption(stateLabel()).apply {
            if (clock.state == ClockState.FINISHED) setTextColor(ui.danger)
            accessibilityLiveRegion = View.ACCESSIBILITY_LIVE_REGION_POLITE
        }, MATCH_PARENT, WRAP_CONTENT)
        val controls = ui.row(vertical = true)
        if (!full) {
            val modes = ui.row()
            for (timer in listOf(countdown, stopwatch)) {
                val label = tr(if (timer.stopwatch) "dialogs.countdown.mode.stopwatch"
                    else "dialogs.countdown.mode.countdown")
                modes.addView(ui.action(label, "", selected = timer == clock, tinted = true) {
                    clock = timer
                    layoutChanged()
                    refresh()
                }, across(inset = 2))
            }
            controls.addView(modes, MATCH_PARENT, WRAP_CONTENT)
            if (clock.stopwatch) lapControls(controls) else durationControls(controls)
        }
        val action = when (clock.state) {
            ClockState.PAUSED -> "dialogs.countdown.action.resume"
            ClockState.RUNNING -> "dialogs.countdown.action.pause"
            ClockState.FINISHED -> "dialogs.countdown.action.again"
            ClockState.READY -> "dialogs.countdown.action.start"
        }
        val actions = ui.row()
        actions.addView(ui.action(tr(action), if (clock.running) "Pause" else "Play", selected = true,
            action = ::toggle), across(inset = 2))
        if (full) actions.addView(display, dp(48), dp(48))
        else actions.addView(ui.action(tr("dialogs.countdown.reset"), "Refresh", tinted = true) {
            change { clock.reset() }
        }, across(inset = 2))
        controls.addView(actions, MATCH_PARENT, WRAP_CONTENT)
        if (sideBySide) {
            area.addView(stage, across(height = MATCH_PARENT))
            val width = if (layout.tablet) 320 else (layout.width / 2).coerceIn(232, 320)
            area.addView(scroll(controls), dp(width), MATCH_PARENT)
        } else {
            area.addView(stage, down())
            area.addView(controls, MATCH_PARENT, WRAP_CONTENT)
        }
        panel.addView(area, down())
        updateTime(SystemClock.elapsedRealtime())
    }

    private fun durationControls(controls: LinearLayout) {
        val adjust = ui.row()
        val take = ui.action(tr("app.countdown.minusOneMinute"), "", tinted = true) {
            change { clock.subtractMinute(SystemClock.elapsedRealtime()) }
        }
        subtract = take
        adjust.addView(take, across(inset = 2))
        adjust.addView(ui.action(tr("dialogs.countdown.customDuration"), "Edit", tinted = true,
            enabled = !clock.running, caption = false, action = ::duration), dp(48), dp(48))
        val add = ui.action(tr("app.countdown.plusOneMinute"), "", tinted = true,
            enabled = clock.total < ClassroomClock.MAX_SECONDS) { change { clock.addMinute() } }
        add.contentDescription = tr("dialogs.countdown.addMinuteAccessible")
        adjust.addView(add, across(inset = 2))
        controls.addView(adjust, MATCH_PARENT, WRAP_CONTENT)
        val toggles = ui.row()
        toggles.addView(ui.action(tr("dialogs.countdown.repeatShort"), "Rotate", selected = clock.repeat) {
            change { clock.repeat = !clock.repeat }
        }, across(inset = 2))
        toggles.addView(ui.action(tr("dialogs.countdown.soundShort"), "Ringer", selected = clock.sound) {
            change { clock.sound = !clock.sound }
        }, across(inset = 2))
        controls.addView(toggles, MATCH_PARENT, WRAP_CONTENT)
    }

    private fun duration() {
        if (clock.running || clock.stopwatch) return
        sheet(tr("dialogs.countdown.customDuration")) {
            var hours = clock.duration / 3600
            var minutes = clock.duration / 60 % 60
            var seconds = clock.duration % 60
            val summary = text(formatSeconds(clock.duration))
            summary.gravity = Gravity.CENTER
            summary.textSize = 24f
            fun value() = (hours * 60 + minutes) * 60 + seconds
            fun update() { summary.text = formatSeconds(value()) }
            fun apply(total: Int) {
                if (total <= 0) return host.message(tr("dialogs.countdown.minDuration"))
                dismiss()
                change { clock.configure(total) }
            }
            choices(listOf(30, 60, 180, 300).map { total ->
                val name = if (total < 60) tr("dialogs.countdown.preset30Seconds")
                    else tr("dialogs.countdown.presetMinutes", total / 60)
                InkChoice(name) { apply(total) }
            })
            slider(tr("dialogs.countdown.hours"), hours, 0..99) { hours = it; update() }
            slider(tr("dialogs.countdown.minutes"), minutes, 0..59) { minutes = it; update() }
            slider(tr("dialogs.countdown.seconds"), seconds, 0..59) { seconds = it; update() }
            choices(
                InkChoice(tr("dialogs.common.cancel")) { dismiss() },
                InkChoice(tr("dialogs.countdown.confirm"), "CheckMark", selected = true) { apply(value()) }
            )
        }
    }

    private fun lapControls(controls: LinearLayout) {
        val row = ui.row()
        row.addView(ui.action(tr("dialogs.countdown.lap"), "Stopwatch", tinted = true,
            enabled = clock.canLap) {
            change { clock.lap(SystemClock.elapsedRealtime()) }
        }, across(inset = 2))
        row.addView(ui.action(tr("dialogs.countdown.lapsRecorded", clock.laps.size), "History",
            tinted = true, enabled = clock.laps.isNotEmpty()) {
            sheet(tr("dialogs.countdown.lapListAccessible")) {
                section(tr("dialogs.countdown.lapSplit") + "   " + tr("dialogs.countdown.lapElapsed"))
                text(clock.laps.indices.reversed().joinToString("\n") { index ->
                    val lap = clock.laps[index]
                    number(index + 1) + "   " + formatElapsed(lap.splitMs) + "   " + formatElapsed(lap.elapsedMs)
                }).apply { setLineSpacing(dp(10).toFloat(), 1f) }
            }
        }, across(inset = 2))
        controls.addView(row, MATCH_PARENT, WRAP_CONTENT)
        val last = clock.laps.lastOrNull()?.let { formatElapsed(it.splitMs) } ?: "—"
        controls.addView(caption(tr("dialogs.countdown.lapSplit") + "   " + last), MATCH_PARENT, dp(50))
    }

    private fun compact() {
        val content = host.board.parent as? FrameLayout ?: return
        dismiss()
        attachBadge(content)
        refresh()
    }

    private fun attachBadge(content: FrameLayout, previous: TimerBadge? = null) {
        val startX = previous?.x
        val startY = previous?.y
        removeBadge()
        val view = TimerBadge(activity, ui) { open(clock.stopwatch) }
        badge = view
        content.addView(view, content.indexOfChild(host.board) + 1, FrameLayout.LayoutParams(
            dp(148), dp(52), Gravity.TOP or Gravity.START))
        view.post { view.place(startX ?: (content.width - view.width) / 2f, startY ?: dp(80).toFloat()) }
        updateTime(SystemClock.elapsedRealtime())
    }

    private fun removeBadge() {
        badge?.let { (it.parent as? ViewGroup)?.removeView(it) }
        badge = null
    }

    override fun layoutChanged() {
        super.layoutChanged()
        badge?.let { view ->
            val content = view.parent as? FrameLayout ?: return
            if (view.ui !== ui) attachBadge(content, view)
            else view.post { view.place(view.x, view.y) }
        }
    }

    override fun back() {
        if (full) {
            full = false
            layoutChanged()
        } else if (countdown.running || stopwatch.running) {
            if (!clock.running) clock = if (countdown.running) countdown else stopwatch
            compact()
        } else {
            stopSignal()
            dismiss()
        }
    }

    private fun signal() {
        stopSignal()
        try {
            val sound = MediaPlayer()
            player = sound
            sound.setAudioAttributes(AudioAttributes.Builder()
                .setUsage(AudioAttributes.USAGE_ASSISTANCE_SONIFICATION)
                .setContentType(AudioAttributes.CONTENT_TYPE_SONIFICATION).build())
            activity.assets.openFd("TimerDownNotice.wav").use { sound.setDataSource(it) }
            sound.setOnCompletionListener { if (player === it) stopSignal() }
            sound.setOnErrorListener { media, _, _ -> if (player === media) stopSignal(); true }
            sound.setOnPreparedListener { if (player === it && active) it.start() }
            sound.prepareAsync()
        } catch (_: Exception) {
            stopSignal()
        }
    }

    private fun stopSignal() {
        player?.release()
        player = null
    }

    override fun dismiss() {
        face = null
        subtract = null
        super.dismiss()
    }

    override fun close() {
        handler.removeCallbacksAndMessages(null)
        stopSignal()
        removeBadge()
        super.close()
    }
}
