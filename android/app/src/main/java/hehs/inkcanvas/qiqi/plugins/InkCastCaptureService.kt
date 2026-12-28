package hehs.inkcanvas.qiqi.plugins

import android.app.Activity
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Intent
import android.content.pm.ServiceInfo
import android.content.res.Configuration
import android.graphics.Bitmap
import android.graphics.PixelFormat
import android.graphics.Point
import android.hardware.display.DisplayManager
import android.hardware.display.VirtualDisplay
import android.media.Image
import android.media.ImageReader
import android.media.projection.MediaProjection
import android.media.projection.MediaProjectionManager
import android.os.Binder
import android.os.Build
import android.os.Handler
import android.os.HandlerThread
import android.os.IBinder
import android.os.Looper
import android.os.SystemClock
import android.view.WindowManager
import hehs.inkcanvas.qiqi.R
import java.nio.ByteBuffer
import kotlin.math.roundToInt

/** Only an approved activity can start this private service. It owns the one-use projection token. */
internal class InkCastCaptureService : Service() {
    private data class Listener(val ready: () -> Unit, val frame: (ByteArray) -> Unit, val finished: (Boolean) -> Unit)

    private val main = Handler(Looper.getMainLooper())
    private val thread = HandlerThread("InkCast capture")
    private lateinit var worker: Handler
    private var permission: Intent? = null
    private var listener: Listener? = null
    private var capture: DisplayCapture? = null // Capture thread only.
    private var started = false
    @Volatile private var ended = false

    inner class Client : Binder() {
        fun listen(ready: () -> Unit, frame: (ByteArray) -> Unit, finished: (Boolean) -> Unit) {
            if (ended) return finished(false)
            listener = Listener(ready, frame, finished)
            startWhenReady()
        }

        fun setPaused(value: Boolean) {
            worker.post {
                try { capture?.setPaused(value) }
                catch (_: RuntimeException) { main.post { finish(false) } }
            }
        }
    }

    override fun onCreate() {
        super.onCreate()
        thread.start()
        worker = Handler(thread.looper)
    }

    override fun onBind(intent: Intent?): IBinder = Client()

    @Suppress("DEPRECATION")
    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (intent?.action == STOP) {
            finish(true)
            return START_NOT_STICKY
        }
        val request = intent ?: return START_NOT_STICKY.also { finish(false) }
        if (started || permission != null) return START_NOT_STICKY
        try {
            val notification = notification(request.getStringExtra(TITLE).orEmpty(), request.getStringExtra(STOP_TITLE).orEmpty())
            if (Build.VERSION.SDK_INT >= 29) startForeground(NOTIFICATION, notification, ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PROJECTION)
            else startForeground(NOTIFICATION, notification)
            permission = if (Build.VERSION.SDK_INT >= 33) request.getParcelableExtra(PERMISSION, Intent::class.java)
                else request.getParcelableExtra(PERMISSION)
            if (permission == null) finish(false) else startWhenReady()
        } catch (_: RuntimeException) { finish(false) }
        return START_NOT_STICKY
    }

    private fun notification(title: String, stop: String): Notification {
        getSystemService(NotificationManager::class.java)?.createNotificationChannel(
            NotificationChannel(CHANNEL, title, NotificationManager.IMPORTANCE_LOW)
        )
        val end = PendingIntent.getService(this, NOTIFICATION, Intent(this, InkCastCaptureService::class.java).setAction(STOP),
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT)
        return Notification.Builder(this, CHANNEL).setSmallIcon(R.mipmap.ic_launcher)
            .setContentTitle(title).setOngoing(true).setVisibility(Notification.VISIBILITY_PRIVATE)
            .addAction(Notification.Action.Builder(null, stop, end).build()).build()
    }

    private fun startWhenReady() {
        val allowed = permission ?: return
        val delivery = listener ?: return
        if (ended || started) return
        permission = null
        started = true
        val size = displaySize()
        val density = resources.displayMetrics.densityDpi
        worker.post {
            if (ended) return@post
            try {
                val manager = checkNotNull(getSystemService(MediaProjectionManager::class.java))
                val projection = checkNotNull(manager.getMediaProjection(Activity.RESULT_OK, allowed))
                val current = DisplayCapture(projection, worker, density, frame = { jpeg ->
                    main.post { if (!ended && listener === delivery) delivery.frame(jpeg) }
                }, ended = { ok -> main.post { finish(ok) } })
                capture = current
                current.start(size)
                main.post { if (!ended && listener === delivery) delivery.ready() }
            } catch (_: RuntimeException) { main.post { finish(false) } }
        }
    }

    override fun onConfigurationChanged(newConfig: Configuration) {
        super.onConfigurationChanged(newConfig)
        if (Build.VERSION.SDK_INT >= 34 || !started || ended) return
        val size = displaySize()
        worker.post { capture?.resize(size.x, size.y) }
    }

    @Suppress("DEPRECATION")
    private fun displaySize(): Point {
        val manager = getSystemService(WindowManager::class.java)
        if (Build.VERSION.SDK_INT >= 30 && manager != null) {
            val bounds = manager.maximumWindowMetrics.bounds
            return Point(bounds.width(), bounds.height())
        }
        val metrics = resources.displayMetrics
        return Point(metrics.widthPixels, metrics.heightPixels).also { manager?.defaultDisplay?.getRealSize(it) }
    }

    private fun finish(success: Boolean) {
        if (ended) return
        ended = true
        permission = null
        val delivery = listener
        listener = null
        stopForeground(STOP_FOREGROUND_REMOVE)
        stopSelf()
        delivery?.finished?.invoke(success)
    }

    override fun onDestroy() {
        finish(true)
        worker.post {
            capture?.close()
            capture = null
            thread.quitSafely()
        }
        super.onDestroy()
    }

    companion object {
        const val PERMISSION = "projection-consent"
        const val TITLE = "projection-title"
        const val STOP_TITLE = "projection-stop-title"
        private const val STOP = "hehs.inkcanvas.qiqi.STOP_SCREEN_PRESENTATION"
        private const val CHANNEL = "inkcast-projection"
        private const val NOTIFICATION = 9231
    }
}

/** All pixel buffers and virtual-display operations belong to the capture thread. */
private class DisplayCapture(
    private val projection: MediaProjection, private val worker: Handler, private val density: Int,
    private val frame: (ByteArray) -> Unit, private val ended: (Boolean) -> Unit,
) : AutoCloseable {
    private var display: VirtualDisplay? = null
    private var reader: ImageReader? = null
    private var picture: Bitmap? = null
    private var tightlyPacked: ByteBuffer? = null
    private var lastFrame = -1_000L
    private var paused = false
    private var closed = false
    private val callback = object : MediaProjection.Callback() {
        override fun onStop() { if (!closed) ended(true) }
        override fun onCapturedContentResize(width: Int, height: Int) { resize(width, height) }
    }

    fun start(size: Point) {
        projection.registerCallback(callback, worker)
        val pixels = captureSize(size.x, size.y)
        val output = output(pixels)
        reader = output
        display = checkNotNull(projection.createVirtualDisplay("InkCast", pixels.x, pixels.y, density,
            DisplayManager.VIRTUAL_DISPLAY_FLAG_AUTO_MIRROR, output.surface, null, worker))
    }

    fun resize(width: Int, height: Int) {
        val target = display ?: return
        if (closed || width < 1 || height < 1) return
        val size = captureSize(width, height)
        if (reader?.width == size.x && reader?.height == size.y) return
        try {
            target.surface = null
            reader?.close()
            val next = output(size)
            reader = next
            target.resize(size.x, size.y, density)
            if (!paused) target.surface = next.surface
        } catch (_: RuntimeException) { ended(false) }
    }

    fun setPaused(value: Boolean) {
        if (closed || paused == value) return
        paused = value
        display?.surface = if (value) null else reader?.surface
    }

    private fun captureSize(width: Int, height: Int): Point {
        val ratio = minOf(1f, 1280f / maxOf(width, height, 1))
        return Point((width * ratio).roundToInt().coerceAtLeast(1), (height * ratio).roundToInt().coerceAtLeast(1))
    }

    private fun output(size: Point) = ImageReader.newInstance(size.x, size.y, PixelFormat.RGBA_8888, 2).apply {
        setOnImageAvailableListener(::encode, worker)
    }

    private fun encode(source: ImageReader) {
        if (closed || source !== reader) return
        try {
            source.acquireLatestImage()?.use { image ->
                val now = SystemClock.elapsedRealtime()
                if (!paused && now - lastFrame >= 330) {
                    lastFrame = now
                    InkCastVideoFrame.encode(copyPixels(image))?.let(frame)
                }
            }
        } catch (_: RuntimeException) { ended(false) }
    }

    private fun copyPixels(image: Image): Bitmap {
        val width = image.width
        val height = image.height
        val plane = image.planes.single()
        val source = plane.buffer
        val rowBytes = width * 4
        require(plane.pixelStride == 4 && plane.rowStride >= rowBytes &&
            source.remaining() >= (height - 1) * plane.rowStride + rowBytes)
        val target = picture?.takeIf { it.width == width && it.height == height } ?: run {
            picture?.recycle()
            Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888).also { picture = it }
        }
        if (plane.rowStride == rowBytes) {
            target.copyPixelsFromBuffer(source)
        } else {
            val size = rowBytes * height
            val packed = tightlyPacked?.takeIf { it.capacity() >= size } ?:
                ByteBuffer.allocateDirect(size).also { tightlyPacked = it }
            packed.clear()
            val base = source.position()
            for (row in 0 until height) {
                val offset = base + row * plane.rowStride
                source.limit(offset + rowBytes)
                source.position(offset)
                packed.put(source)
            }
            packed.flip()
            target.copyPixelsFromBuffer(packed)
        }
        return target
    }

    override fun close() {
        if (closed) return
        closed = true
        projection.unregisterCallback(callback)
        display?.release()
        reader?.close()
        picture?.recycle()
        tightlyPacked = null
        projection.stop()
    }
}
