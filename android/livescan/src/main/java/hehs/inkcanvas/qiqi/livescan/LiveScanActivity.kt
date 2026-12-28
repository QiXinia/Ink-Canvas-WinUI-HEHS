package hehs.inkcanvas.qiqi.livescan

import android.Manifest
import android.app.Activity
import android.content.pm.PackageManager
import android.content.res.Configuration
import android.hardware.camera2.CameraManager
import android.hardware.display.DisplayManager
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.view.SurfaceHolder
import android.view.WindowManager
import android.widget.Toast
import hehs.inkcanvas.qiqi.plugins.livescan.LiveScanContract as Contract

class LiveScanActivity : Activity(), SurfaceHolder.Callback, DisplayManager.DisplayListener {
    private lateinit var pending: Contract.Pending
    private lateinit var view: LiveView
    private val main = Handler(Looper.getMainLooper())
    private var lenses = emptyList<Lens>()
    private var selected = 0
    private val lens get() = lenses[selected]
    private var camera: LiveCamera? = null
    private var resumed = false
    private var requesting = false
    private var ready = false
    private var taking = false
    private var exposure = 0
    private var zoom = 1f
    private val timeout = Runnable { fail(Contract.NO_FRAME) }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setResult(RESULT_CANCELED)
        pending = runCatching { Contract.receive(this) }.getOrNull() ?: run { finish(); return }
        window.addFlags(WindowManager.LayoutParams.FLAG_SECURE or WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        view = LiveView(this, pending.labels, presentation = pending.preview != null, onAction = ::action)
        setContentView(view)
        view.preview.holder.addCallback(this)
        if (!granted()) {
            requesting = true
            // Only an explicit, signed scanner request can reach the system permission prompt.
            if (savedInstanceState == null) {
                runCatching { requestPermissions(arrayOf(Manifest.permission.CAMERA), CAMERA) }
                    .onFailure { fail(Contract.DENIED) }
            } else if (!savedInstanceState.getBoolean("requesting")) fail(Contract.DENIED)
        }
    }

    override fun onSaveInstanceState(outState: Bundle) {
        super.onSaveInstanceState(outState)
        outState.putBoolean("requesting", requesting)
    }

    private fun granted() = checkSelfPermission(Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED

    override fun onRequestPermissionsResult(requestCode: Int, permissions: Array<out String>, grantResults: IntArray) {
        super.onRequestPermissionsResult(requestCode, permissions, grantResults)
        if (requestCode != CAMERA || isFinishing) return
        requesting = false
        if (grantResults.firstOrNull() != PackageManager.PERMISSION_GRANTED || !granted()) fail(Contract.DENIED)
        else start()
    }

    override fun onResume() {
        super.onResume()
        if (isFinishing) return
        resumed = true
        getSystemService(DisplayManager::class.java)?.registerDisplayListener(this, main)
        start()
    }

    private fun start() {
        if (!resumed || requesting || isFinishing) return
        if (!granted()) return fail(Contract.DENIED)
        lenses = runCatching { Lens.discover(requireNotNull(getSystemService(CameraManager::class.java))) }
            .getOrDefault(emptyList())
        if (lenses.isEmpty()) return fail(Contract.UNAVAILABLE)
        selected = selected.coerceIn(lenses.indices)
        select()
    }

    private fun select() {
        stop()
        exposure = 0
        zoom = 1f
        orient()
        val size = lens.formats.preview
        view.preview.holder.setFixedSize(size.width, size.height)
        main.postDelayed(timeout, 12_000)
        connect()
    }

    private fun rotation(): Int = CameraFormats.rotation(lens.sensor, (view.display?.rotation ?: 0) * 90, lens.front)

    private fun orient() {
        if (lenses.isNotEmpty()) {
            view.orient(lens.formats.preview, rotation(), lens.front)
            camera?.presentationRotation = rotation()
        }
    }

    private fun connect() {
        if (!resumed || requesting || lenses.isEmpty() || camera != null || isFinishing) return
        val holder = view.preview.holder
        val size = lens.formats.preview
        if (!holder.surface.isValid || holder.surfaceFrame.width() != size.width ||
            holder.surfaceFrame.height() != size.height) return
        main.removeCallbacks(timeout)
        main.postDelayed(timeout, 12_000)
        camera = LiveCamera(applicationContext, lens, holder.surface, pending.output, ready = {
            main.removeCallbacks(timeout)
            ready = true
            update()
        }, outline = view::outline, done = { error ->
            if (error != null) fail(error) else {
                setResult(RESULT_OK)
                finish()
            }
        }, presented = pending.preview?.let { receiver ->
            { bytes: ByteArray ->
                if (resumed && !isFinishing) receiver.send(Contract.PREVIEW_FRAME,
                    Bundle().apply { putByteArray(Contract.FRAME_BYTES, bytes) })
            }
        }).also {
            it.presentationRotation = rotation()
            it.start()
        }
    }

    private fun action(kind: Action) {
        if (kind == Action.CLOSE) return finish()
        if (!ready || taking || isFinishing) return
        when (kind) {
            Action.SWITCH -> {
                selected = (selected + 1) % lenses.size
                return select()
            }
            Action.SHUTTER -> {
                taking = true
                update()
                main.postDelayed(timeout, 12_000)
                camera?.shoot(rotation())
                return
            }
            Action.FOCUS -> {
                view.focus()
                camera?.focus()
                return
            }
            Action.DARKEN -> exposure--
            Action.LIGHTEN -> exposure++
            Action.SMALLER -> zoom -= 0.5f
            Action.LARGER -> zoom += 0.5f
            Action.CLOSE -> return
        }
        exposure = lens.exposure.clamp(exposure)
        zoom = zoom.coerceIn(1f, lens.maxZoom)
        camera?.adjust(exposure, zoom)
        update()
    }

    private fun update() = view.state(lenses.getOrNull(selected), ready && !taking, lenses.size > 1, exposure, zoom)

    private fun stop() {
        main.removeCallbacks(timeout)
        camera?.close()
        camera = null
        ready = false
        taking = false
        if (::view.isInitialized) update()
    }

    private fun fail(key: String) {
        if (isFinishing) return
        Toast.makeText(this, pending.labels.getValue(key), Toast.LENGTH_LONG).show()
        finish()
    }

    override fun onPause() {
        resumed = false
        getSystemService(DisplayManager::class.java)?.unregisterDisplayListener(this)
        stop()
        super.onPause()
    }

    override fun onDestroy() {
        if (::view.isInitialized) view.preview.holder.removeCallback(this)
        stop()
        super.onDestroy()
    }

    override fun onStop() {
        super.onStop()
        if (::pending.isInitialized && pending.preview != null && !requesting && !isChangingConfigurations && !isFinishing) finish()
    }

    override fun onConfigurationChanged(newConfig: Configuration) {
        super.onConfigurationChanged(newConfig)
        orient()
    }

    override fun onDisplayChanged(displayId: Int) = orient()
    override fun onDisplayAdded(displayId: Int) = Unit
    override fun onDisplayRemoved(displayId: Int) = Unit
    override fun surfaceCreated(holder: SurfaceHolder) = connect()
    override fun surfaceChanged(holder: SurfaceHolder, format: Int, width: Int, height: Int) = connect()
    override fun surfaceDestroyed(holder: SurfaceHolder) = stop()

    private companion object { const val CAMERA = 1 }
}
