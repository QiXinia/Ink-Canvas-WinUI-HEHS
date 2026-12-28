package hehs.inkcanvas.qiqi.livescan

import android.Manifest
import android.content.Context
import android.content.pm.PackageManager
import android.graphics.Bitmap
import android.graphics.ImageFormat
import android.graphics.Rect
import android.hardware.camera2.CameraCaptureSession
import android.hardware.camera2.CameraCharacteristics as Keys
import android.hardware.camera2.CameraDevice
import android.hardware.camera2.CameraManager
import android.hardware.camera2.CaptureFailure
import android.hardware.camera2.CaptureRequest as Request
import android.hardware.camera2.CaptureResult
import android.hardware.camera2.TotalCaptureResult
import android.hardware.camera2.params.MeteringRectangle
import android.media.ImageReader
import android.net.Uri
import android.os.Handler
import android.os.HandlerThread
import android.os.Looper
import android.os.SystemClock
import android.util.Range
import android.util.Size
import android.view.Surface
import android.view.SurfaceHolder
import hehs.inkcanvas.qiqi.plugins.livescan.LiveScanContract as Contract
import java.io.OutputStream
import java.nio.ByteBuffer

internal data class Lens(
    val id: String,
    val formats: CameraFormats,
    val front: Boolean,
    val sensor: Int,
    val focus: Int,
    val exposure: Range<Int>,
    val maxZoom: Float,
    val activeArea: Rect?,
    val exposureStep: Float = 1f,
    val torch: Boolean = false,
    val focusRegions: Int = 0,
    val exposureRegions: Int = 0,
) {
    companion object {
        fun discover(manager: CameraManager): List<Lens> = manager.cameraIdList.mapNotNull { id ->
            runCatching { read(id, manager.getCameraCharacteristics(id)) }.getOrNull()
        }.sortedBy { it.front }.distinctBy { it.front }

        private fun read(id: String, c: Keys): Lens? {
            val streams = c[Keys.SCALER_STREAM_CONFIGURATION_MAP] ?: return null
            val facing = c[Keys.LENS_FACING]
            if (facing != Keys.LENS_FACING_FRONT && facing != Keys.LENS_FACING_BACK) return null
            fun sizes(raw: Array<Size>?) = raw.orEmpty().map { FrameSize(it.width, it.height) }
            val formats = CameraFormats.choose(
                sizes(streams.getOutputSizes(SurfaceHolder::class.java)),
                sizes(streams.getOutputSizes(ImageFormat.JPEG)),
                sizes(streams.getOutputSizes(ImageFormat.YUV_420_888))
            ) ?: return null
            val modes = c[Keys.CONTROL_AF_AVAILABLE_MODES] ?: intArrayOf()
            val focus = listOf(Request.CONTROL_AF_MODE_CONTINUOUS_PICTURE, Request.CONTROL_AF_MODE_AUTO,
                Request.CONTROL_AF_MODE_CONTINUOUS_VIDEO).firstOrNull { it in modes } ?: Request.CONTROL_AF_MODE_OFF
            val sensor = c[Keys.SENSOR_ORIENTATION] ?: return null
            if (sensor !in 0..270 || sensor % 90 != 0) return null
            val active = c[Keys.SENSOR_INFO_ACTIVE_ARRAY_SIZE]
            return Lens(id, formats, facing == Keys.LENS_FACING_FRONT, sensor, focus,
                c[Keys.CONTROL_AE_COMPENSATION_RANGE] ?: Range(0, 0),
                if (active == null) 1f else (c[Keys.SCALER_AVAILABLE_MAX_DIGITAL_ZOOM] ?: 1f).coerceIn(1f, 6f),
                active, c[Keys.CONTROL_AE_COMPENSATION_STEP]?.toFloat()?.takeIf { it.isFinite() && it > 0 } ?: 1f,
                c[Keys.FLASH_INFO_AVAILABLE] == true, c[Keys.CONTROL_MAX_REGIONS_AF] ?: 0,
                c[Keys.CONTROL_MAX_REGIONS_AE] ?: 0)
        }
    }
}

/** One worker owns all Camera2 objects for one Surface lifetime. Only small corner arrays cross threads. */
internal class LiveCamera(
    private val context: Context,
    private val lens: Lens,
    private val preview: Surface,
    private val output: Uri,
    private val ready: () -> Unit,
    private val outline: (DoubleArray) -> Unit,
    private val done: (String?) -> Unit,
    private val presented: ((ByteArray) -> Unit)? = null,
    private val captured: ((Bitmap) -> Unit)? = null,
) : AutoCloseable {
    private val thread = HandlerThread("LiveScan").apply { start() }
    private val worker = Handler(thread.looper)
    private val ui = Handler(Looper.getMainLooper())
    private val tracker = PaperTracker()
    @Volatile private var retired = false
    private var opening = false
    private var device: CameraDevice? = null
    private var session: CameraCaptureSession? = null
    private var jpeg: ImageReader? = null
    private var analysis: ImageReader? = null
    private var lastFrame = 0L
    @Volatile var presentationRotation = 0
    @Volatile var presentationMirror = lens.front
    private var started = false
    private var zoom = 1f
    private var ev = 0
    private var taking = false
    private var stillAngle: Int? = null
    private var focusTicket = 0
    private var complete = false
    private var torchEnabled = false
    private var focusPoint: CameraPoint? = null

    private fun notifyUi(callback: () -> Unit) = ui.post { if (!retired) callback() }

    private inline fun guarded(action: () -> Unit) {
        if (retired || complete) return
        try { action() }
        catch (_: SecurityException) { finish(Contract.DENIED) }
        catch (_: Exception) { finish(Contract.FAILED) }
    }

    fun start() {
        worker.post {
            guarded {
                if (context.checkSelfPermission(Manifest.permission.CAMERA) != PackageManager.PERMISSION_GRANTED) {
                    finish(Contract.DENIED)
                    return@guarded
                }
                val manager = requireNotNull(context.getSystemService(CameraManager::class.java))
                manager.openCamera(lens.id, object : CameraDevice.StateCallback() {
                    override fun onOpened(camera: CameraDevice) {
                        opening = false
                        if (retired) {
                            camera.close()
                            thread.quitSafely()
                            return
                        }
                        device = camera
                        guarded {
                            val size = lens.formats.jpeg
                            jpeg = ImageReader.newInstance(size.width, size.height, ImageFormat.JPEG, 2).apply {
                                setOnImageAvailableListener(::receivePhoto, worker)
                            }
                            configure(lens.formats.analysis.takeIf { captured == null || presented != null })
                        }
                    }

                    override fun onDisconnected(camera: CameraDevice) = disconnected(camera)
                    override fun onError(camera: CameraDevice, error: Int) = disconnected(camera)
                    private fun disconnected(camera: CameraDevice) {
                        opening = false
                        camera.close()
                        if (retired) thread.quitSafely() else finish(Contract.UNAVAILABLE)
                    }
                }, worker)
                opening = true
            }
        }
    }

    // Some legacy camera HALs accept only the preview/JPEG pair. Keep the shutter available there.
    @Suppress("DEPRECATION")
    private fun configure(size: FrameSize?) {
        if (size == null && presented != null) return finish(Contract.UNAVAILABLE)
        val camera = requireNotNull(device)
        val surfaces = mutableListOf(preview, requireNotNull(jpeg).surface)
        val callback = object : CameraCaptureSession.StateCallback() {
            override fun onConfigured(current: CameraCaptureSession) {
                if (retired || complete) {
                    current.close()
                    return
                }
                session = current
                guarded { repeatPreview() }
            }
            override fun onConfigureFailed(current: CameraCaptureSession) {
                current.close()
                guarded { retryPreview(size) }
            }
        }
        try {
            if (size != null) {
                analysis = ImageReader.newInstance(size.width, size.height, ImageFormat.YUV_420_888, 3).apply {
                    setOnImageAvailableListener(::receiveFrame, worker)
                    surfaces.add(surface)
                }
            }
            camera.createCaptureSession(surfaces, callback, worker)
        } catch (_: IllegalArgumentException) {
            retryPreview(size)
        }
    }

    private fun retryPreview(size: FrameSize?) {
        if (size == null) return finish(Contract.UNAVAILABLE)
        analysis?.close()
        analysis = null
        configure(null)
    }

    private fun receiveFrame(reader: ImageReader) {
        if (reader !== analysis || retired) return
        guarded {
            reader.acquireLatestImage()?.use { image ->
                val now = SystemClock.elapsedRealtime()
                if (taking || now - lastFrame < 125) return@use
                lastFrame = now
                if (captured == null) {
                    val y = image.planes.first()
                    val points = tracker.track(y.buffer, image.width, image.height, y.rowStride, y.pixelStride)
                    notifyUi { outline(points) }
                }
                if (presented != null) {
                    val jpeg = runCatching { PresentationFrame.encode(image, presentationRotation, presentationMirror) }.getOrNull()
                    if (jpeg != null) notifyUi { presented.invoke(jpeg) }
                }
            }
        }
    }

    private fun receivePhoto(reader: ImageReader) {
        if (reader !== jpeg || !taking || retired) return
        guarded {
            reader.acquireLatestImage()?.use { image ->
                val data = image.planes.first().buffer
                if (captured == null) {
                    requireNotNull(context.contentResolver.openOutputStream(output, "wt")).use { writeJpeg(data, it) }
                    finish(null)
                } else {
                    val bitmap = VisualizerPhoto.decode(data) ?: return@use finish(Contract.FAILED)
                    complete = true
                    ui.post { if (retired) bitmap.recycle() else captured.invoke(bitmap) }
                }
            }
        }
    }

    private fun request(still: Boolean = false): Request.Builder {
        val template = if (still) CameraDevice.TEMPLATE_STILL_CAPTURE else CameraDevice.TEMPLATE_PREVIEW
        return requireNotNull(device).createCaptureRequest(template).apply {
            if (still) addTarget(requireNotNull(jpeg).surface) else {
                addTarget(preview)
                analysis?.let { addTarget(it.surface) }
            }
            if (lens.focus != Request.CONTROL_AF_MODE_OFF) set(Request.CONTROL_AF_MODE, lens.focus)
            if (ev != 0) set(Request.CONTROL_AE_EXPOSURE_COMPENSATION, ev)
            if (lens.torch) set(Request.FLASH_MODE, if (torchEnabled) Request.FLASH_MODE_TORCH else Request.FLASH_MODE_OFF)
            lens.activeArea?.let { area ->
                val dx = (area.width() * (1 - 1 / zoom) / 2).toInt()
                val dy = (area.height() * (1 - 1 / zoom) / 2).toInt()
                val crop = Rect(area).apply { inset(dx, dy) }
                if (zoom > 1f) set(Request.SCALER_CROP_REGION, crop)
                focusPoint?.let { point ->
                    val region = arrayOf(meteringRegion(crop, point))
                    if (lens.focusRegions > 0) set(Request.CONTROL_AF_REGIONS, region)
                    if (lens.exposureRegions > 0) set(Request.CONTROL_AE_REGIONS, region)
                }
            }
        }
    }

    private val metering = object : CameraCaptureSession.CaptureCallback() {
        override fun onCaptureCompleted(current: CameraCaptureSession, request: Request, result: TotalCaptureResult) {
            if (current !== session) return
            guarded {
                if (!started) {
                    started = true
                    notifyUi(ready)
                }
                val af = result[CaptureResult.CONTROL_AF_STATE]
                if (stillAngle != null && (af == CaptureResult.CONTROL_AF_STATE_FOCUSED_LOCKED ||
                        af == CaptureResult.CONTROL_AF_STATE_NOT_FOCUSED_LOCKED)) sendPhoto()
            }
        }
    }

    private fun repeatPreview() {
        requireNotNull(session).setRepeatingRequest(request().build(), metering, worker)
    }

    fun adjust(exposure: Int, magnification: Float) {
        worker.post {
            guarded {
                if (!started || taking) return@guarded
                zoom = magnification.coerceIn(1f, lens.maxZoom)
                ev = lens.exposure.clamp(exposure)
                repeatPreview()
            }
        }
    }

    fun setTorch(value: Boolean) {
        worker.post {
            guarded {
                if (!started || taking || !lens.torch) return@guarded
                torchEnabled = value
                repeatPreview()
            }
        }
    }

    fun focus(point: CameraPoint? = null) {
        worker.post {
            guarded {
                if (!started || taking) return@guarded
                focusPoint = point
                repeatPreview()
                if (lens.focus != Request.CONTROL_AF_MODE_OFF) triggerFocus()
            }
        }
    }

    private fun triggerFocus() {
        val ticket = ++focusTicket
        fun trigger(value: Int) {
            val command = request().apply { set(Request.CONTROL_AF_TRIGGER, value) }
            requireNotNull(session).capture(command.build(), null, worker)
        }
        trigger(Request.CONTROL_AF_TRIGGER_CANCEL)
        trigger(Request.CONTROL_AF_TRIGGER_START)
        worker.postDelayed({
            guarded {
                if (ticket == focusTicket && !taking) trigger(Request.CONTROL_AF_TRIGGER_CANCEL)
            }
        }, 2500)
    }

    fun shoot(rotation: Int, refocus: Boolean) {
        worker.post {
            guarded {
                if (!started || taking) return@guarded
                taking = true
                stillAngle = rotation
                if (!refocus || lens.focus == Request.CONTROL_AF_MODE_OFF) sendPhoto() else {
                    triggerFocus()
                    // Fixed-focus and buggy devices can omit AF state updates.
                    worker.postDelayed({ guarded { sendPhoto() } }, 1100)
                }
            }
        }
    }

    private fun sendPhoto() {
        val angle = stillAngle ?: return
        stillAngle = null
        val photo = request(still = true).apply {
            set(Request.JPEG_ORIENTATION, angle)
            set(Request.JPEG_QUALITY, 95.toByte())
        }
        requireNotNull(session).capture(photo.build(), object : CameraCaptureSession.CaptureCallback() {
            override fun onCaptureFailed(session: CameraCaptureSession, request: Request, failure: CaptureFailure) {
                finish(Contract.FAILED)
            }
        }, worker)
    }

    private fun finish(error: String?) {
        if (complete || retired) return
        complete = true
        notifyUi { done(error) }
    }

    override fun close() {
        if (retired) return
        retired = true
        worker.post {
            runCatching { session?.close() }
            runCatching { device?.close() }
            runCatching { analysis?.close() }
            runCatching { jpeg?.close() }
            session = null
            device = null
            analysis = null
            jpeg = null
            // Wait for an in-flight open so a late onOpened can close the device.
            if (opening) worker.postDelayed({ thread.quitSafely() }, 15_000) else thread.quitSafely()
        }
    }

    companion object {
        internal fun meteringRegion(crop: Rect, point: CameraPoint): MeteringRectangle {
            val side = (minOf(crop.width(), crop.height()) / 7).coerceAtLeast(1)
            val x = (crop.left + crop.width() * point.x - side / 2f).toInt().coerceIn(crop.left, crop.right - side)
            val y = (crop.top + crop.height() * point.y - side / 2f).toInt().coerceIn(crop.top, crop.bottom - side)
            return MeteringRectangle(x, y, side, side, MeteringRectangle.METERING_WEIGHT_MAX)
        }

        internal fun writeJpeg(bytes: ByteBuffer, destination: OutputStream) {
            require(bytes.remaining() in 4..48 * 1024 * 1024)
            require(bytes.get(bytes.position()) == 0xff.toByte() && bytes.get(bytes.position() + 1) == 0xd8.toByte())
            val buffer = ByteArray(16 * 1024)
            while (bytes.hasRemaining()) {
                val length = minOf(bytes.remaining(), buffer.size)
                bytes.get(buffer, 0, length)
                destination.write(buffer, 0, length)
            }
        }
    }
}
