package hehs.inkcanvas.qiqi.livescan

import android.Manifest
import android.app.Activity
import android.content.Context
import android.content.pm.PackageManager
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Path
import android.graphics.SurfaceTexture
import android.hardware.camera2.CameraManager
import android.os.Bundle
import android.os.Handler
import android.os.IBinder
import android.os.Looper
import android.view.Gravity
import android.view.Surface
import android.view.TextureView
import android.view.View
import android.view.WindowManager
import android.widget.Button
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.TextView
import hehs.inkcanvas.qiqi.WorkspaceInsetsController
import hehs.inkcanvas.qiqi.plugins.livescan.LabCameraContract as Contract
import kotlin.math.roundToInt

/** Each explicit experiment opens a foreground-only, protected native measurement window. */
class LabCameraActivity : Activity(), TextureView.SurfaceTextureListener {
    private lateinit var pending: Contract.Pending
    private lateinit var preview: TextureView
    private lateinit var viewport: FrameLayout
    private lateinit var chart: LabCameraChart
    private lateinit var start: Button
    private var insets: WorkspaceInsetsController? = null
    private var lens: LabLens? = null
    private var stream: LabCameraStream? = null
    private var resumed = false
    private var approved = false
    private var requesting = false
    private val main = Handler(Looper.getMainLooper())
    private val confirmationDeadline = Runnable { finish() }
    private val hostLost = IBinder.DeathRecipient { main.post { finish() } }
    private var watchingHost = false

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setResult(RESULT_CANCELED)
        if (savedInstanceState != null) { finish(); return }
        pending = runCatching { Contract.receive(this) }.getOrNull() ?: run { finish(); return }
        watchingHost = runCatching { pending.lifetime.linkToDeath(hostLost, 0) }.isSuccess
        if (!watchingHost || !pending.lifetime.isBinderAlive) { finish(); return }
        window.addFlags(WindowManager.LayoutParams.FLAG_SECURE or WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        val root = FrameLayout(this).apply { setBackgroundColor(0xff111721.toInt()) }
        val content = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(16), dp(10), dp(16), dp(8))
        }
        root.addView(content, FrameLayout.LayoutParams(-1, -1))
        content.addView(TextView(this).apply {
            text = pending.labels.title
            textSize = 21f
            setTextColor(Color.WHITE)
        })
        content.addView(TextView(this).apply {
            text = pending.labels.hint
            textSize = 14f
            setTextColor(0xffc7d0df.toInt())
            setPadding(0, dp(6), 0, dp(8))
        })
        val body = LinearLayout(this)
        val wide = resources.configuration.screenWidthDp >= 600 &&
            resources.configuration.screenWidthDp > resources.configuration.screenHeightDp
        body.orientation = if (wide) LinearLayout.HORIZONTAL else LinearLayout.VERTICAL
        content.addView(body, LinearLayout.LayoutParams(-1, 0, 1f))
        viewport = FrameLayout(this).apply { setBackgroundColor(Color.BLACK) }
        body.addView(viewport, if (wide) LinearLayout.LayoutParams(0, -1, 1.2f) else LinearLayout.LayoutParams(-1, 0, 1f))
        preview = TextureView(this).apply { surfaceTextureListener = this@LabCameraActivity }
        viewport.addView(preview, FrameLayout.LayoutParams(1, 1, Gravity.CENTER))
        viewport.addView(object : View(this) {
            private val stroke = Paint(Paint.ANTI_ALIAS_FLAG).apply {
                color = Color.WHITE
                style = Paint.Style.STROKE
                strokeWidth = dp(2).toFloat()
                setShadowLayer(dp(2).toFloat(), 0f, 0f, Color.BLACK)
            }
            override fun onDraw(canvas: Canvas) {
                if (!approved || lens == null) return
                val halfX = (if (preview.rotation % 180f == 0f) preview.width else preview.height) * .1f
                val halfY = (if (preview.rotation % 180f == 0f) preview.height else preview.width) * .1f
                canvas.drawRect(width / 2f - halfX, height / 2f - halfY, width / 2f + halfX, height / 2f + halfY, stroke)
            }
        }, FrameLayout.LayoutParams(-1, -1))
        viewport.addOnLayoutChangeListener { _, left, top, right, bottom, oldLeft, oldTop, oldRight, oldBottom ->
            if (right - left != oldRight - oldLeft || bottom - top != oldBottom - oldTop) fitPreview()
        }
        chart = LabCameraChart(this, pending.request.source).apply { contentDescription = pending.labels.title }
        body.addView(chart, if (wide) LinearLayout.LayoutParams(0, -1, 1f)
            else LinearLayout.LayoutParams(-1, dp(if (resources.configuration.screenHeightDp > 590) 132 else 82)))
        val actions = LinearLayout(this).apply { gravity = Gravity.END or Gravity.CENTER_VERTICAL }
        content.addView(actions, LinearLayout.LayoutParams(-1, -2))
        val stop = Button(this).apply { text = pending.labels.stop; setOnClickListener { finish() } }
        start = Button(this).apply { text = pending.labels.start; setOnClickListener { confirm() } }
        actions.addView(stop, LinearLayout.LayoutParams(0, -2, 1f))
        actions.addView(start, LinearLayout.LayoutParams(0, -2, 1f))
        insets = WorkspaceInsetsController(this, root)
        setContentView(root)
        main.postDelayed(confirmationDeadline, 30_000L)
    }

    private fun confirm() {
        if (approved || !resumed || isFinishing) return
        approved = true
        start.visibility = View.GONE
        if (granted()) connect() else {
            requesting = true
            runCatching { requestPermissions(arrayOf(Manifest.permission.CAMERA), CAMERA) }.onFailure { finish() }
        }
    }

    private fun granted() = checkSelfPermission(Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED

    override fun onRequestPermissionsResult(code: Int, permissions: Array<out String>, results: IntArray) {
        super.onRequestPermissionsResult(code, permissions, results)
        if (code != CAMERA || isFinishing) return
        requesting = false
        if (results.firstOrNull() == PackageManager.PERMISSION_GRANTED && granted()) connect() else finish()
    }

    override fun onStart() { super.onStart(); insets?.start() }
    override fun onResume() { super.onResume(); resumed = true; connect() }
    override fun onWindowFocusChanged(hasFocus: Boolean) {
        super.onWindowFocusChanged(hasFocus)
        if (hasFocus) connect() else if (stream != null) finish()
    }

    private fun connect() {
        if (!resumed || !approved || requesting || isFinishing || !hasWindowFocus() || stream != null || !granted()) return
        val texture = preview.surfaceTexture ?: return
        val manager = getSystemService(CameraManager::class.java) ?: return finish()
        val currentLens = LabLens.find(manager) ?: return finish()
        main.removeCallbacks(confirmationDeadline)
        lens = currentLens
        fitPreview()
        texture.setDefaultBufferSize(currentLens.preview.width, currentLens.preview.height)
        stream = LabCameraStream(this, currentLens, pending.request, Surface(texture), { reading ->
            if (resumed && hasWindowFocus() && !isFinishing && granted()) {
                chart.sample(reading)
                pending.receiver.send(Contract.READING, Contract.message(pending.request.run, reading))
            } else finish()
        }, ::finish).also { it.start() }
    }

    @Suppress("DEPRECATION")
    private fun fitPreview() {
        val camera = lens ?: return
        if (viewport.width == 0 || viewport.height == 0) return
        val displayDegrees = when (windowManager.defaultDisplay.rotation) {
            Surface.ROTATION_90 -> 90
            Surface.ROTATION_180 -> 180
            Surface.ROTATION_270 -> 270
            else -> 0
        }
        val angle = (camera.angle + if (camera.front) displayDegrees else -displayDegrees + 360) % 360
        val quarter = angle % 180 != 0
        val width = camera.preview.width
        val height = camera.preview.height
        val scale = minOf(viewport.width.toFloat() / if (quarter) height else width,
            viewport.height.toFloat() / if (quarter) width else height)
        preview.rotation = angle.toFloat()
        preview.scaleX = if (camera.front) -1f else 1f
        preview.layoutParams = FrameLayout.LayoutParams((width * scale).roundToInt(), (height * scale).roundToInt(), Gravity.CENTER)
        viewport.invalidate()
    }

    override fun onPause() {
        resumed = false
        stop()
        if (!requesting && !isFinishing) finish()
        super.onPause()
    }
    override fun onStop() { insets?.stop(); if (!isFinishing) finish(); super.onStop() }
    override fun finish() { main.removeCallbacks(confirmationDeadline); stop(); super.finish() }
    override fun onDestroy() {
        main.removeCallbacks(confirmationDeadline)
        if (watchingHost) {
            runCatching { pending.lifetime.unlinkToDeath(hostLost, 0) }
            watchingHost = false
        }
        stop()
        super.onDestroy()
    }
    override fun onSurfaceTextureAvailable(texture: SurfaceTexture, width: Int, height: Int) = connect()
    override fun onSurfaceTextureSizeChanged(texture: SurfaceTexture, width: Int, height: Int) = Unit
    override fun onSurfaceTextureUpdated(texture: SurfaceTexture) = Unit
    override fun onSurfaceTextureDestroyed(texture: SurfaceTexture): Boolean { if (stream != null) finish(); return true }

    private fun stop() { stream?.close(); stream = null }
    private fun dp(value: Int) = (value * resources.displayMetrics.density).roundToInt()

    companion object { private const val CAMERA = 1 }
}

/** A foreground plot gives immediate feedback even while the workbench window is behind the camera. */
private class LabCameraChart(context: Context, private val source: Contract.Source) : View(context) {
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG)
    private val path = Path()
    private val colors = intArrayOf(0xffff7880.toInt(), 0xff79e5aa.toInt(), 0xff7dbcff.toInt())
    private val history = ArrayDeque<Contract.Reading>()

    fun sample(reading: Contract.Reading) {
        history.addLast(reading)
        if (history.size > if (source == Contract.Source.LIGHT) 60 else 1) history.removeFirst()
        invalidate()
    }

    override fun onDraw(canvas: Canvas) {
        val pad = 12 * resources.displayMetrics.density
        val w = width - 2 * pad
        val h = height - 3 * pad
        if (w <= 0 || h <= 0) return
        paint.style = Paint.Style.FILL
        paint.color = 0xff202b3a.toInt()
        canvas.drawRoundRect(pad, pad, width - pad, height - 2 * pad, pad / 2, pad / 2, paint)
        for (channel in colors.indices) {
            paint.color = colors[channel]
            paint.textSize = pad
            canvas.drawText("RGB"[channel].toString(), pad * (1.2f + 1.4f * channel), height - pad / 2, paint)
        }
        val latest = history.lastOrNull() ?: return
        val spectrum = source == Contract.Source.SPECTRUM
        val points = if (spectrum) latest.values.size / 4 else history.size
        val first = if (spectrum) latest.values.first() else history.first().time
        val last = if (spectrum) latest.values[points - 1] else latest.time
        val extent = (last - first).coerceAtLeast(.001)
        paint.style = Paint.Style.STROKE
        paint.strokeWidth = pad / 6
        for (channel in colors.indices) {
            path.rewind()
            for (index in 0 until points) {
                val position = if (spectrum) latest.values[index] else history[index].time
                val value = if (spectrum) latest.values[(channel + 1) * points + index] else history[index].values[channel + 1]
                val x = pad + ((position - first) / extent * w).toFloat()
                val y = pad + ((1 - value) * h).toFloat()
                if (index == 0) path.moveTo(x, y) else path.lineTo(x, y)
            }
            paint.color = colors[channel]
            canvas.drawPath(path, paint)
        }
    }
}
