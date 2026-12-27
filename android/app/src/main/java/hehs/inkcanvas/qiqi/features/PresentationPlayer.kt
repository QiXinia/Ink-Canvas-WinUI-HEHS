package hehs.inkcanvas.qiqi.features

import android.content.Context
import android.media.AudioAttributes
import android.media.AudioFocusRequest
import android.media.AudioManager
import android.media.MediaDataSource
import android.media.MediaPlayer
import android.view.SurfaceHolder

/** Only Android's random-access byte input is used. There is no URL or file URI fallback. */
internal class PresentationSource(data: SlideMediaData) : MediaDataSource() {
    @Volatile private var source: SlideMediaData? = data
    override fun getSize() = source?.length?.toLong() ?: 0L
    override fun readAt(position: Long, buffer: ByteArray, offset: Int, size: Int) =
        source?.copy(position, buffer, offset, size) ?: -1
    override fun close() { source = null }
}

internal interface PresentationPlayer : AutoCloseable {
    interface Events {
        fun ready(duration: Int, width: Int, height: Int)
        fun completed()
        fun interrupted()
        fun failed()
    }

    fun prepare(data: SlideMediaData, events: Events)
    fun display(holder: SurfaceHolder?)
    fun start(): Boolean
    fun pause()
    fun seek(ms: Int)
    val position: Int
}

internal class NativePresentationPlayer(context: Context) : PresentationPlayer {
    private val manager = checkNotNull(context.getSystemService(AudioManager::class.java))
    private val player = MediaPlayer()
    private var source: PresentationSource? = null
    private var listener: PresentationPlayer.Events? = null
    private val attributes = AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_MEDIA)
        .setContentType(AudioAttributes.CONTENT_TYPE_MOVIE).build()
    private val focus = AudioFocusRequest.Builder(AudioManager.AUDIOFOCUS_GAIN)
        .setAudioAttributes(attributes)
        .setWillPauseWhenDucked(true)
        .setOnAudioFocusChangeListener { change -> if (change < 0) listener?.interrupted() }
        .build()
    private var focused = false

    override fun prepare(data: SlideMediaData, events: PresentationPlayer.Events) {
        listener = events
        val stream = PresentationSource(data)
        source = stream
        player.setAudioAttributes(attributes)
        player.setOnErrorListener { _, _, _ -> listener?.failed(); true }
        player.setOnCompletionListener {
            leaveFocus()
            listener?.completed()
        }
        player.setOnPreparedListener {
            listener?.ready(it.duration.coerceAtLeast(0), it.videoWidth, it.videoHeight)
        }
        player.setDataSource(stream)
        player.prepareAsync()
    }

    override fun display(holder: SurfaceHolder?) = player.setDisplay(holder)

    override fun start(): Boolean {
        if (!focused) focused = manager.requestAudioFocus(focus) == AudioManager.AUDIOFOCUS_REQUEST_GRANTED
        if (focused) player.start()
        return focused
    }

    override fun pause() {
        player.pause()
        leaveFocus()
    }

    private fun leaveFocus() {
        if (focused) {
            focused = false
            manager.abandonAudioFocusRequest(focus)
        }
    }

    override fun seek(ms: Int) = player.seekTo(ms.toLong(), MediaPlayer.SEEK_CLOSEST)
    override val position: Int get() = player.currentPosition

    override fun close() {
        listener = null
        try {
            leaveFocus()
        } finally {
            try { player.release() } finally { source?.close(); source = null }
        }
    }
}
