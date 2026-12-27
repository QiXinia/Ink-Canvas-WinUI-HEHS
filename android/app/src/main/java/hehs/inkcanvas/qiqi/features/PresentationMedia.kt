package hehs.inkcanvas.qiqi.features

import android.graphics.Color
import android.media.AudioManager
import android.text.TextUtils
import android.text.format.DateUtils
import android.view.Gravity
import android.view.KeyEvent
import android.view.SurfaceHolder
import android.view.SurfaceView
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.view.ViewTreeObserver
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.ProgressBar
import android.widget.SeekBar
import hehs.inkcanvas.qiqi.FeatureHost
import hehs.inkcanvas.qiqi.dp
import kotlin.math.min
import kotlin.math.roundToInt

/** One explicitly selected clip. Its media clock and surface are independent of slide navigation. */
internal class PresentationMedia(
    private val host: FeatureHost,
    private val item: SlideMedia,
    private val player: PresentationPlayer,
    private val onClose: () -> Unit
) : AutoCloseable, PresentationPlayer.Events {
    private val activity = host.activity
    private val ui = host.ui
    private val dialog = FeatureWindow(host, item.label, ::close)
    private val side = activity.dp(48)
    private val box = FrameLayout(activity)
    private val surface = if (item.audio) null else SurfaceView(activity)
    private val progress = ProgressBar(activity)
    private val audioState = ui.label(host.str("app.courseware.audioLoading"), 17f, ui.accent, true)
    private val play = ui.action(host.str("dialogs.common.play"), "Play", caption = false, selected = true) { toggle() }
    private val pause = ui.action(host.str("dialogs.common.pause"), "Pause", caption = false, selected = true) { toggle() }
    private val elapsed = ui.label("", 13f, ui.secondary)
    private val seek = SeekBar(activity)
    private var started = false
    private var prepared = false
    private var closed = false
    private var autoPlay = true
    private var ended = false
    private var dragging = false
    private var videoWidth = 0
    private var videoHeight = 0
    private var attached = false
    private val focus = ViewTreeObserver.OnWindowFocusChangeListener { hasFocus -> if (!hasFocus) interrupted() }
    private val tick = object : Runnable {
        override fun run() {
            if (!started || closed) return
            safely {
                if (!dragging) showPosition(player.position)
                seek.postDelayed(this, 300)
            }
        }
    }

    private fun safely(block: () -> Unit) {
        if (closed) return
        try { block() } catch (_: Exception) { failed() }
    }

    fun show(data: SlideMediaData) = safely {
        val root = dialog.panel
        val header = ui.row()
        header.addView(ui.action(host.str("dialogs.common.close"), "Cancel", caption = false) { close() }, side, side)
        header.addView(ui.label(host.str(if (item.audio) "app.courseware.audioMedia" else "app.courseware.videoMedia",
            item.label), 16f, bold = true).apply {
            maxLines = 1
            ellipsize = TextUtils.TruncateAt.MIDDLE
        }, LinearLayout.LayoutParams(0, side, 1f))
        root.addView(header, MATCH_PARENT, WRAP_CONTENT)
        if (surface != null) {
            box.setBackgroundColor(Color.BLACK)
            box.addView(surface, FrameLayout.LayoutParams(MATCH_PARENT, MATCH_PARENT, Gravity.CENTER))
            box.addOnLayoutChangeListener { _, _, _, _, _, _, _, _, _ -> sizeVideo() }
            surface.holder.addCallback(object : SurfaceHolder.Callback {
                override fun surfaceCreated(holder: SurfaceHolder) = safely {
                    player.display(holder)
                    attached = true
                    startWhenReady()
                }

                override fun surfaceDestroyed(holder: SurfaceHolder) = safely {
                    attached = false
                    interrupted()
                    player.display(null)
                }

                override fun surfaceChanged(holder: SurfaceHolder, format: Int, width: Int, height: Int) = Unit
            })
            box.addView(progress, FrameLayout.LayoutParams(side, side, Gravity.CENTER))
        } else {
            box.background = ui.round(ui.card, 16)
            val center = ui.row(true)
            center.addView(ui.icon("Play", 40f, ui.accent), side, side)
            audioState.gravity = Gravity.CENTER
            center.addView(audioState, MATCH_PARENT, WRAP_CONTENT)
            box.addView(center, FrameLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT, Gravity.CENTER))
        }
        root.addView(box, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f))
        val controls = ui.row()
        controls.addView(play, side, side)
        controls.addView(pause, side, side)
        pause.visibility = View.GONE
        play.isEnabled = false
        seek.isEnabled = false
        seek.contentDescription = host.str("app.courseware.embeddedMedia")
        seek.setOnSeekBarChangeListener(object : SeekBar.OnSeekBarChangeListener {
            override fun onStartTrackingTouch(bar: SeekBar) { dragging = true }
            override fun onStopTrackingTouch(bar: SeekBar) {
                dragging = false
                seekTo(bar.progress)
            }

            override fun onProgressChanged(bar: SeekBar, value: Int, fromUser: Boolean) {
                if (!fromUser) return
                updateTime(value)
                if (!dragging) seekTo(value)
            }
        })
        controls.addView(seek, LinearLayout.LayoutParams(0, side, 1f))
        elapsed.setPaddingRelative(0, 0, activity.dp(8), 0)
        controls.addView(elapsed, WRAP_CONTENT, side)
        root.addView(controls, MATCH_PARENT, WRAP_CONTENT)
        dialog.setOnDismissListener { close() }
        dialog.setOnKeyListener { _, key, event ->
            when (key) {
                KeyEvent.KEYCODE_ESCAPE -> { if (event.action == KeyEvent.ACTION_UP) close(); true }
                KeyEvent.KEYCODE_SPACE, KeyEvent.KEYCODE_MEDIA_PLAY_PAUSE -> {
                    if (event.action == KeyEvent.ACTION_UP) toggle()
                    true
                }
                else -> false
            }
        }
        dialog.window?.setVolumeControlStream(AudioManager.STREAM_MUSIC)
        dialog.show()
        root.viewTreeObserver.addOnWindowFocusChangeListener(focus)
        layoutChanged()
        player.prepare(data, this)
    }

    fun layoutChanged() {
        if (closed) return
        dialog.fit()
        if (item.audio) dialog.window?.setLayout(activity.dp(min(460, host.layout.width)),
            activity.dp(min(290, host.layout.height)))
    }

    private fun sizeVideo() {
        if (videoHeight <= 0 || videoWidth <= 0 || surface == null || box.width <= 0 || box.height <= 0) return
        val factor = min(box.width.toDouble() / videoWidth, box.height.toDouble() / videoHeight)
        val params = surface.layoutParams
        val width = (videoWidth * factor).roundToInt().coerceAtLeast(1)
        val height = (videoHeight * factor).roundToInt().coerceAtLeast(1)
        if (width == params.width && height == params.height) return
        params.width = width
        params.height = height
        surface.layoutParams = params
    }

    override fun ready(duration: Int, width: Int, height: Int) = safely {
        prepared = true
        videoWidth = width
        videoHeight = height
        sizeVideo()
        progress.visibility = View.GONE
        seek.max = duration
        seek.isEnabled = duration > 0
        play.isEnabled = true
        showPosition(0)
        refresh()
        startWhenReady()
    }

    private fun startWhenReady() {
        if (autoPlay && prepared && (surface == null || attached)) {
            autoPlay = false
            toggle()
        }
    }

    private fun toggle() = safely {
        if (!prepared) return@safely
        if (started) interrupted()
        else if (surface == null || attached) {
            if (ended) seekTo(0)
            if (closed) return@safely
            started = player.start()
            refresh()
        }
    }

    private fun seekTo(ms: Int) = safely {
        if (!prepared) return@safely
        player.seek(ms)
        ended = false
        showPosition(ms)
        refresh()
    }

    private fun showPosition(ms: Int) {
        seek.progress = ms.coerceIn(0, seek.max)
        updateTime(seek.progress)
    }

    private fun updateTime(ms: Int) {
        elapsed.text = listOf(ms, seek.max).joinToString(" / ") { DateUtils.formatElapsedTime(it / 1000L) }
    }

    private fun refresh() {
        play.visibility = if (started) View.GONE else View.VISIBLE
        pause.visibility = if (started) View.VISIBLE else View.GONE
        box.keepScreenOn = started
        audioState.text = host.str(when {
            ended -> "app.courseware.audioCompleted"
            started -> "app.courseware.audioPlaying"
            else -> "app.courseware.audioPaused"
        })
        seek.removeCallbacks(tick)
        if (started) seek.post(tick)
    }

    override fun completed() = safely {
        started = false
        ended = true
        showPosition(seek.max)
        refresh()
    }

    override fun interrupted() = safely {
        autoPlay = false
        if (started) {
            started = false
            player.pause()
            refresh()
        }
    }

    override fun failed() {
        if (closed) return
        close()
        host.message(host.str("dialogs.toast.embeddedMediaUnplayable"))
    }

    override fun close() {
        if (closed) return
        closed = true
        seek.removeCallbacks(tick)
        val observer = dialog.panel.viewTreeObserver
        if (observer.isAlive) observer.removeOnWindowFocusChangeListener(focus)
        runCatching { player.close() }
        dialog.dismiss()
        onClose()
    }
}
