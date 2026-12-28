package hehs.inkcanvas.qiqi

import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Paint
import android.os.Handler
import android.os.Looper
import hehs.inkcanvas.qiqi.plugins.InkCastVideoFrame
import java.io.File

/** Exercises the production pairing and transport with generated images in a separate package. */
internal class ScreenProbeActivity : MainActivity() {
    private val timer = Handler(Looper.getMainLooper())
    private var emit: ((ByteArray) -> Unit)? = null
    private var paused = false
    private var frameIndex = 0
    private val frame = Runnable { publish() }

    override fun hasScreenCapture() = true
    override fun scanPairingPhoto(result: (Bitmap?) -> Unit) = result(null)
    override fun capturePhoto(result: (File?) -> Unit) = result(null)
    override fun hasLiveScan() = false
    override fun hasLivePresentation() = false

    override fun startScreenCapture(ready: () -> Unit, frame: (ByteArray) -> Unit, finished: (Boolean) -> Unit) {
        if (emit != null) return finished(false)
        emit = frame
        frameIndex = 0
        paused = false
        ready()
        publish()
    }

    override fun pauseScreenCapture(paused: Boolean) { this.paused = paused }

    override fun stopScreenCapture() {
        emit = null
        timer.removeCallbacks(frame)
    }

    private fun publish() {
        val sink = emit ?: return
        if (!paused) {
            val figure = Bitmap.createBitmap(640, 360, Bitmap.Config.ARGB_8888)
            try {
                val canvas = Canvas(figure)
                canvas.drawColor(0xff142433.toInt())
                val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = 0xff53dcb7.toInt() }
                canvas.drawRect(72f, 84f, 290f, 280f, paint)
                paint.color = 0xffefae5c.toInt()
                canvas.drawCircle(450f + frameIndex++ % 24 * 2, 185f, 63f, paint)
                checkNotNull(InkCastVideoFrame.encode(figure)).let(sink)
            } finally { figure.recycle() }
        }
        timer.postDelayed(frame, 350L)
    }
}
