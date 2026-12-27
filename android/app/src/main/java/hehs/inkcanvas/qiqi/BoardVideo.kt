package hehs.inkcanvas.qiqi

import android.app.Dialog
import android.graphics.Bitmap
import android.graphics.Color
import android.media.MediaMetadataRetriever
import android.os.Build
import android.net.Uri
import android.view.Gravity
import android.view.Window
import android.widget.FrameLayout
import android.widget.MediaController
import android.widget.VideoView
import java.io.ByteArrayOutputStream
import java.io.File

/** Player lifetime is tied to a single local preview. No external URI or remote playlist is opened. */
internal class BoardVideo(private val host: MainActivity) {
    private data class Clip(val video: ByteArray, val poster: ByteArray?, val mime: String)
    private var active: Dialog? = null

    fun choose() {
        host.pick(listOf("video/*")) { uri -> if (uri != null) open(uri) }
    }

    fun open(uri: Uri) {
        host.task("board.video.insertFailed", {
            val file = stageFile(host, uri, 48 * 1024 * 1024)
            try { read(file) } finally { file.delete() }
        }) { clip ->
            if (!host.board.addVideo(clip.video, clip.poster, clip.mime)) throw MediaLimitException()
        }
    }

    private fun read(file: File): Clip {
        val retriever = MediaMetadataRetriever()
        try {
            retriever.setDataSource(file.path)
            val mime = retriever.extractMetadata(MediaMetadataRetriever.METADATA_KEY_MIMETYPE)
            require(mime != null && mime.startsWith("video/"))
            val width = retriever.extractMetadata(MediaMetadataRetriever.METADATA_KEY_VIDEO_WIDTH)?.toIntOrNull() ?: 0
            val height = retriever.extractMetadata(MediaMetadataRetriever.METADATA_KEY_VIDEO_HEIGHT)?.toIntOrNull() ?: 0
            require(width in 1..8192 && height in 1..8192)
            val poster = if (Build.VERSION.SDK_INT >= 27) {
                val size = rasterSize(width.toFloat() / height, 768)
                retriever.getScaledFrameAtTime(0, MediaMetadataRetriever.OPTION_CLOSEST_SYNC,
                    size.width, size.height)
            } else if (width.toLong() * height <= 4_000_000) retriever.frameAtTime else null
            val image = poster?.let {
                try {
                    val out = ByteArrayOutputStream()
                    check(it.compress(Bitmap.CompressFormat.JPEG, 92, out))
                    out.toByteArray()
                } finally { it.recycle() }
            }
            return Clip(file.readBytes(), image, mime)
        } finally { retriever.release() }
    }

    fun show(bytes: ByteArray, mime: String) {
        if (active != null || !mime.startsWith("video/")) return
        host.task("app.media.playbackFailed", {
            val file = File.createTempFile("ink-preview-", ".video", host.cacheDir)
            try { file.writeBytes(bytes); file }
            catch (error: Throwable) { file.delete(); throw error }
        }, dispose = { it.delete() }) { file ->
            if (host.isFinishing || !host.hasWindowFocus()) {
                file.delete()
                return@task
            }
            val dialog = Dialog(host)
            active = dialog
            dialog.requestWindowFeature(Window.FEATURE_NO_TITLE)
            val container = FrameLayout(host).apply { setBackgroundColor(Color.BLACK) }
            val video = VideoView(host)
            container.addView(video, FrameLayout.LayoutParams(-1, -1, Gravity.CENTER))
            val close = host.ui.action(host.str("dialogs.common.close"), "Cancel", caption = false,
                tinted = true) { dialog.dismiss() }
            container.addView(close, FrameLayout.LayoutParams(host.dp(48), host.dp(48),
                Gravity.END or Gravity.TOP))
            dialog.setContentView(container)
            dialog.setOnDismissListener {
                video.stopPlayback()
                file.delete()
                active = null
            }
            dialog.window?.setLayout(-1, -1)
            dialog.show()
            video.setOnErrorListener { _, _, _ ->
                host.message(host.str("app.media.playbackFailed"))
                dialog.dismiss()
                true
            }
            video.setMediaController(MediaController(host).apply { setAnchorView(video) })
            video.setVideoPath(file.path)
            video.start()
        }
    }

    fun close() { active?.dismiss() }
}
