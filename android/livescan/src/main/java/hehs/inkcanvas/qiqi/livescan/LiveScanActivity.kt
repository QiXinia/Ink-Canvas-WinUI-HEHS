package hehs.inkcanvas.qiqi.livescan

import android.Manifest
import android.app.Activity
import android.content.pm.PackageManager
import android.content.res.Configuration
import android.graphics.Bitmap
import android.hardware.camera2.CameraManager
import android.hardware.display.DisplayManager
import android.os.Bundle
import android.os.Build
import android.os.Handler
import android.os.Looper
import android.view.SurfaceHolder
import android.view.View
import android.view.WindowInsetsController
import android.view.WindowManager
import android.widget.Toast
import hehs.inkcanvas.qiqi.WorkspaceInsetsController
import hehs.inkcanvas.qiqi.plugins.livescan.LiveScanContract as Contract
import java.io.ByteArrayOutputStream
import java.util.concurrent.Executors

class LiveScanActivity : Activity(), SurfaceHolder.Callback, DisplayManager.DisplayListener {
    private lateinit var pending: Contract.Pending
    private lateinit var view: LiveView
    private var visualizer: VisualizerView? = null
    private var safeRegion: WorkspaceInsetsController? = null
    private val preview get() = visualizer?.preview ?: view.preview
    private val main = Handler(Looper.getMainLooper())
    private val imageWorker = lazy { Executors.newSingleThreadExecutor() }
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
    private var torch = false
    private var extraRotation = 0
    private var extraMirror = false
    private var error: String? = null
    private var photo: VisualizerPhoto? = null
    private var annotate = false
    private var saving = false
    private var framePending = false
    private var frameChanged = false
    private val timeout = Runnable { fail(Contract.NO_FRAME) }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setResult(RESULT_CANCELED)
        pending = runCatching { Contract.receive(this) }.getOrNull() ?: run { finish(); return }
        window.addFlags(WindowManager.LayoutParams.FLAG_SECURE or WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        selected = savedInstanceState?.getInt("selected") ?: 0
        extraRotation = savedInstanceState?.getInt("rotation") ?: 0
        extraMirror = savedInstanceState?.getBoolean("mirror") ?: false
        if (pending.visualizer) {
            val stage = VisualizerView(this, pending.labels, pending.preview != null, ::visualizerAction,
                { camera?.focus(it) }, ::magnify, ::photoChanged)
            visualizer = stage
            safeRegion = WorkspaceInsetsController(this, stage)
            configureVisualizerWindow()
            setContentView(stage)
        } else {
            view = LiveView(this, pending.labels, presentation = pending.preview != null, onAction = ::action)
            setContentView(view)
        }
        preview.holder.addCallback(this)
        if (!granted()) {
            if (savedInstanceState == null) requestCamera()
            else if (savedInstanceState.getBoolean("requesting")) requesting = true
            else fail(Contract.DENIED)
        }
        update()
    }

    override fun onSaveInstanceState(outState: Bundle) {
        super.onSaveInstanceState(outState)
        outState.putBoolean("requesting", requesting)
        outState.putInt("selected", selected)
        outState.putInt("rotation", extraRotation)
        outState.putBoolean("mirror", extraMirror)
    }

    @Suppress("DEPRECATION")
    private fun configureVisualizerWindow() {
        if (Build.VERSION.SDK_INT >= 30) {
            val light = WindowInsetsController.APPEARANCE_LIGHT_STATUS_BARS or WindowInsetsController.APPEARANCE_LIGHT_NAVIGATION_BARS
            window.insetsController?.setSystemBarsAppearance(0, light)
        } else window.decorView.systemUiVisibility = window.decorView.systemUiVisibility and
            (View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR or View.SYSTEM_UI_FLAG_LIGHT_NAVIGATION_BAR).inv()
    }

    private fun requestCamera() {
        if (requesting || isFinishing) return
        requesting = true
        runCatching { requestPermissions(arrayOf(Manifest.permission.CAMERA), CAMERA) }
            .onFailure { requesting = false; fail(Contract.DENIED) }
    }

    private fun granted() = checkSelfPermission(Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED

    override fun onStart() {
        super.onStart()
        safeRegion?.start()
    }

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
        if (!resumed || requesting || isFinishing || photo != null || error != null) return
        if (!granted()) return fail(Contract.DENIED)
        lenses = runCatching { Lens.discover(requireNotNull(getSystemService(CameraManager::class.java))) }
            .getOrDefault(emptyList())
        if (lenses.isEmpty()) return fail(Contract.UNAVAILABLE)
        selected = selected.coerceIn(lenses.indices)
        select(reset = false)
    }

    private fun select(reset: Boolean = true) {
        stop()
        if (reset) {
            exposure = 0
            zoom = 1f
        }
        orient()
        val size = lens.formats.preview
        preview.holder.setFixedSize(size.width, size.height)
        main.postDelayed(timeout, 12_000)
        connect()
    }

    private fun rotation(): Int = CameraFormats.rotation(lens.sensor, (preview.display?.rotation ?: 0) * 90, lens.front)

    private fun orient() {
        if (lenses.isNotEmpty()) {
            val rotation = rotation()
            if (::view.isInitialized) view.orient(lens.formats.preview, rotation, lens.front)
            visualizer?.orient(lens.formats.preview, rotation, lens.front, extraRotation, extraMirror)
            camera?.presentationRotation = (rotation + extraRotation) % 360
            camera?.presentationMirror = lens.front xor extraMirror
        }
    }

    private fun connect() {
        if (!resumed || requesting || lenses.isEmpty() || camera != null || isFinishing || photo != null || error != null) return
        val holder = preview.holder
        val size = lens.formats.preview
        if (!holder.surface.isValid || holder.surfaceFrame.width() != size.width ||
            holder.surfaceFrame.height() != size.height) return
        main.removeCallbacks(timeout)
        main.postDelayed(timeout, 12_000)
        camera = LiveCamera(applicationContext, lens, holder.surface, pending.output, ready = {
            main.removeCallbacks(timeout)
            ready = true
            camera?.adjust(exposure, zoom)
            update()
        }, outline = { if (::view.isInitialized) view.outline(it) }, done = { error ->
            if (error != null) fail(error) else {
                setResult(RESULT_OK)
                finish()
            }
        }, presented = pending.preview?.let {
            { bytes: ByteArray ->
                if (photo == null) present(bytes)
            }
        }, captured = if (visualizer != null) ::freeze else null).also {
            it.presentationRotation = (rotation() + extraRotation) % 360
            it.presentationMirror = lens.front xor extraMirror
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
                return shoot()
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

    private fun visualizerAction(kind: VisualizerAction) {
        if (isFinishing || saving) return
        when (kind) {
            VisualizerAction.BACK -> finish()
            VisualizerAction.SHARE -> if (photo == null) finishFor(Contract.REQUEST_SHARE)
                else output(Contract.REQUEST_SHARE_STILL)
            VisualizerAction.GALLERY -> finishFor(Contract.REQUEST_GALLERY)
            VisualizerAction.RETRY -> {
                error = null
                if (granted()) start() else requestCamera()
                update()
            }
            VisualizerAction.SWITCH -> if (!taking && lenses.size > 1) {
                selected = (selected + 1) % lenses.size
                select()
            }
            VisualizerAction.TORCH -> if (ready && !taking && lens.torch) {
                torch = !torch
                camera?.setTorch(torch)
                update()
            }
            VisualizerAction.SMALLER, VisualizerAction.LARGER -> visualizer?.stepZoom(kind == VisualizerAction.LARGER)
            VisualizerAction.CAPTURE -> shoot()
            VisualizerAction.FREEZE -> shoot(refocus = false)
            VisualizerAction.ROTATE -> {
                val current = photo
                if (current == null) {
                    extraRotation = (extraRotation + 90) % 360
                    orient()
                } else current.rotate()
                photoChanged()
            }
            VisualizerAction.MIRROR -> {
                val current = photo
                if (current == null) {
                    extraMirror = !extraMirror
                    orient()
                } else current.flip()
                photoChanged()
            }
            VisualizerAction.RESUME -> {
                discardPhoto()
                error = null
                start()
            }
            VisualizerAction.ANNOTATE -> { annotate = !annotate; update() }
            VisualizerAction.UNDO -> { photo?.undo(); photoChanged() }
            VisualizerAction.INSERT -> output(RESULT_OK)
        }
    }

    private fun finishFor(result: Int) {
        if (pending.preview != null) return
        setResult(result)
        finish()
    }

    private fun shoot(refocus: Boolean = true) {
        if (!ready || taking || camera == null) return
        taking = true
        update()
        main.postDelayed(timeout, 12_000)
        camera?.shoot(rotation(), refocus)
    }

    private fun magnify(value: Float) {
        if (!ready || taking || !value.isFinite()) return
        zoom = value.coerceIn(1f, lens.maxZoom)
        camera?.adjust(exposure, zoom)
        update()
    }

    private fun freeze(bitmap: Bitmap) {
        if (!resumed || isFinishing) {
            bitmap.recycle()
            return
        }
        discardPhoto()
        photo = VisualizerPhoto(bitmap, extraRotation, lens.front xor extraMirror)
        stop()
        photoChanged()
    }

    private fun discardPhoto() {
        val old = photo ?: return
        photo = null
        annotate = false
        imageWorker.value.execute { old.bitmap.recycle() }
    }

    private fun photoChanged() {
        update()
        streamFrozen()
    }

    private fun streamFrozen() {
        val current = photo ?: return
        if (pending.preview == null || !resumed || isFinishing) return
        if (framePending) { frameChanged = true; return }
        frameChanged = false
        framePending = true
        val snapshot = current.copyForOutput()
        imageWorker.value.execute {
            val bytes = runCatching {
                ByteArrayOutputStream().also { snapshot.write(it, maxEdge = 900, quality = 66) }.toByteArray()
            }.getOrNull()
            main.post {
                framePending = false
                if (photo === current && bytes != null) present(bytes)
                if (frameChanged) streamFrozen()
            }
        }
    }

    private fun present(bytes: ByteArray) {
        if (!resumed || isFinishing || bytes.size !in 1..512 * 1024) return
        pending.preview?.send(Contract.PREVIEW_FRAME,
            Bundle().apply { putByteArray(Contract.FRAME_BYTES, bytes) })
    }

    private fun output(resultCode: Int) {
        val snapshot = photo?.copyForOutput() ?: return
        saving = true
        update()
        imageWorker.value.execute {
            val result = runCatching {
                requireNotNull(contentResolver.openOutputStream(pending.output, "wt")).use {
                    snapshot.write(it, maxEdge = 4096, quality = 95)
                }
            }
            main.post {
                saving = false
                if (!isFinishing && !isDestroyed) {
                    if (result.isSuccess) {
                        setResult(resultCode)
                        finish()
                    } else {
                        Toast.makeText(this, pending.labels.getValue(Contract.FAILED), Toast.LENGTH_LONG).show()
                        update()
                    }
                }
            }
        }
    }

    private fun update() {
        val current = lenses.getOrNull(selected)
        if (::view.isInitialized) view.state(current, ready && !taking, lenses.size > 1, exposure, zoom)
        visualizer?.state(current, ready, taking || saving || requesting, lenses.size > 1, torch, zoom, photo,
            annotate, error?.let(pending.labels::getValue))
    }

    private fun stop() {
        main.removeCallbacks(timeout)
        camera?.close()
        camera = null
        ready = false
        taking = false
        torch = false
        if (::pending.isInitialized) update()
    }

    private fun fail(key: String) {
        if (isFinishing) return
        if (visualizer != null) {
            error = key
            stop()
            return
        }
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
        if (::view.isInitialized || visualizer != null) preview.holder.removeCallback(this)
        stop()
        discardPhoto()
        if (imageWorker.isInitialized()) imageWorker.value.shutdown()
        super.onDestroy()
    }

    override fun onStop() {
        safeRegion?.stop()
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
