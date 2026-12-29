package hehs.inkcanvas.qiqi.livescan

import android.Manifest
import android.annotation.SuppressLint
import android.content.Context
import android.content.pm.PackageManager
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.ColorSpace
import android.graphics.ImageFormat
import android.graphics.SurfaceTexture
import android.hardware.camera2.CameraCaptureSession
import android.hardware.camera2.CameraCharacteristics as LensKey
import android.hardware.camera2.CameraDevice
import android.hardware.camera2.CameraManager
import android.hardware.camera2.CaptureFailure
import android.hardware.camera2.CaptureRequest
import android.hardware.camera2.CaptureResult
import android.hardware.camera2.TotalCaptureResult
import android.media.ImageReader
import android.os.Handler
import android.os.HandlerThread
import android.os.Looper
import android.os.SystemClock
import android.util.Size
import android.view.Surface
import hehs.inkcanvas.qiqi.plugins.livescan.LabCameraContract as Contract
import kotlin.math.abs

internal data class LabLens(val id: String, val jpeg: Size, val preview: Size, val angle: Int, val front: Boolean) {
    companion object {
        fun find(manager: CameraManager): LabLens? = runCatching {
            manager.cameraIdList.mapNotNull { id ->
                val lens = manager.getCameraCharacteristics(id)
                val streams = lens[LensKey.SCALER_STREAM_CONFIGURATION_MAP] ?: return@mapNotNull null
                val facing = lens[LensKey.LENS_FACING] ?: return@mapNotNull null
                if (facing != LensKey.LENS_FACING_FRONT && facing != LensKey.LENS_FACING_BACK) return@mapNotNull null
                fun pixels(size: Size) = size.width.toLong() * size.height
                val jpeg = streams.getOutputSizes(ImageFormat.JPEG).orEmpty().filter {
                    it.width >= 80 && it.height >= 80 && pixels(it) <= LabCameraMeasurement.MAX_PIXELS
                }.minWithOrNull(compareBy<Size> { abs(pixels(it) - 320L * 240) }.thenBy(::pixels)) ?: return@mapNotNull null
                val preview = streams.getOutputSizes(SurfaceTexture::class.java).orEmpty().filter {
                    it.width.toLong() * jpeg.height == jpeg.width.toLong() * it.height && pixels(it) <= LabCameraMeasurement.MAX_PIXELS
                }.minByOrNull { abs(pixels(it) - 640L * 480) } ?: return@mapNotNull null
                LabLens(id, jpeg, preview, lens[LensKey.SENSOR_ORIENTATION] ?: 0, facing == LensKey.LENS_FACING_FRONT)
            }.minByOrNull { if (it.front) 1 else 0 }
        }.getOrNull()
    }
}

/** Camera calls, JPEG buffers and corresponding capture metadata stay on one worker. */
internal class LabCameraStream(
    private val context: Context,
    private val lens: LabLens,
    private val request: Contract.Request,
    private val preview: Surface,
    private val reading: (Contract.Reading) -> Unit,
    private val failure: () -> Unit,
) : AutoCloseable {
    private val thread = HandlerThread("LabCamera").apply { start() }
    private val worker = Handler(thread.looper)
    private val main = Handler(Looper.getMainLooper())
    private val interval = (1000L + request.rate - 1) / request.rate
    private val origin = SystemClock.elapsedRealtimeNanos()
    private val captureNext = Runnable(::capture)
    private val expire = Runnable { stopFailed() }
    @Volatile private var retired = false
    private var opening = false
    private var device: CameraDevice? = null
    private var session: CameraCaptureSession? = null
    private var reader: ImageReader? = null
    private var shotTime: Long? = null
    private var pendingValues: Pair<Long, DoubleArray>? = null
    private var pendingExposure: Pair<Long, Contract.Exposure>? = null
    private var jpegBytes = ByteArray(0)

    @SuppressLint("MissingPermission")
    fun start() = worker.post {
        guarded {
            check(context.checkSelfPermission(Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED)
            val manager = requireNotNull(context.getSystemService(CameraManager::class.java))
            manager.openCamera(lens.id, object : CameraDevice.StateCallback() {
                override fun onOpened(camera: CameraDevice) {
                    opening = false
                    if (retired) { camera.close(); thread.quitSafely(); return }
                    device = camera
                    guarded { configure(camera) }
                }
                override fun onDisconnected(camera: CameraDevice) = lost(camera)
                override fun onError(camera: CameraDevice, error: Int) = lost(camera)
                private fun lost(camera: CameraDevice) {
                    opening = false
                    camera.close()
                    if (retired) thread.quitSafely() else stopFailed()
                }
            }, worker)
            opening = true
            worker.postDelayed(expire, 3000L)
        }
    }

    @Suppress("DEPRECATION")
    private fun configure(camera: CameraDevice) {
        val output = ImageReader.newInstance(lens.jpeg.width, lens.jpeg.height, ImageFormat.JPEG, 2)
        reader = output
        output.setOnImageAvailableListener(::receive, worker)
        camera.createCaptureSession(listOf(preview, output.surface), object : CameraCaptureSession.StateCallback() {
            override fun onConfigured(current: CameraCaptureSession) {
                if (retired) { current.close(); return }
                session = current
                guarded {
                    val request = camera.createCaptureRequest(CameraDevice.TEMPLATE_PREVIEW).apply { addTarget(preview) }
                    current.setRepeatingRequest(request.build(), null, worker)
                    worker.removeCallbacks(expire)
                    worker.post(captureNext)
                }
            }
            override fun onConfigureFailed(current: CameraCaptureSession) { current.close(); stopFailed() }
        }, worker)
    }

    private fun capture() = guarded {
        val camera = requireNotNull(device)
        val output = requireNotNull(reader)
        val shot = camera.createCaptureRequest(CameraDevice.TEMPLATE_STILL_CAPTURE).apply {
            addTarget(output.surface)
            set(CaptureRequest.JPEG_ORIENTATION, 0)
        }
        shotTime = SystemClock.elapsedRealtimeNanos()
        requireNotNull(session).capture(shot.build(), object : CameraCaptureSession.CaptureCallback() {
            override fun onCaptureCompleted(session: CameraCaptureSession, request: CaptureRequest, result: TotalCaptureResult) {
                guarded {
                    val stamp = result[CaptureResult.SENSOR_TIMESTAMP] ?: 0L
                    pendingExposure = stamp to Contract.Exposure(
                        result[CaptureResult.SENSOR_SENSITIVITY]?.toDouble()?.takeIf { it > 0 },
                        result[CaptureResult.LENS_APERTURE]?.toDouble()?.takeIf { it.isFinite() && it > 0 },
                        result[CaptureResult.SENSOR_EXPOSURE_TIME]?.takeIf { it > 0 }?.div(1e9),
                    )
                    deliver()
                }
            }
            override fun onCaptureFailed(session: CameraCaptureSession, request: CaptureRequest, failure: CaptureFailure) = stopFailed()
        }, worker)
        worker.postDelayed(expire, 2500L)
    }

    private fun receive(source: ImageReader) = guarded {
        source.acquireNextImage()?.use { image ->
            val buffer = image.planes.single().buffer
            val length = buffer.remaining()
            check(length in 1..2 * 1024 * 1024)
            if (jpegBytes.size < length) jpegBytes = ByteArray(length)
            buffer.get(jpegBytes, 0, length)
            val options = BitmapFactory.Options().apply {
                inPreferredConfig = Bitmap.Config.ARGB_8888
                inPreferredColorSpace = ColorSpace.get(ColorSpace.Named.SRGB)
            }
            val bitmap = checkNotNull(BitmapFactory.decodeByteArray(jpegBytes, 0, length, options))
            try {
                check(bitmap.width == lens.jpeg.width && bitmap.height == lens.jpeg.height)
                val values = when (request.source) {
                    Contract.Source.LIGHT -> LabCameraMeasurement.photo(bitmap.width, bitmap.height, bitmap::getPixel)
                        ?.let { it.values + it.linearMean }
                    Contract.Source.SPECTRUM -> LabCameraMeasurement.spectrum(bitmap.width, bitmap.height, bitmap::getPixel)
                        ?.let { it.positions + it.red + it.green + it.blue }
                }
                pendingValues = image.timestamp to checkNotNull(values)
            } finally { bitmap.recycle() }
        }
        deliver()
    }

    private fun deliver() {
        val (stamp, values) = pendingValues ?: return
        val (exposureStamp, available) = pendingExposure ?: return
        val started = shotTime ?: return
        val metadata = if (stamp > 0 && stamp == exposureStamp) available else Contract.Exposure()
        pendingValues = null
        pendingExposure = null
        shotTime = null
        worker.removeCallbacks(expire)
        val time = (started - origin) / 1e9
        main.post { if (!retired) reading(Contract.Reading(time, values, metadata)) }
        worker.postDelayed(captureNext, (interval - (SystemClock.elapsedRealtimeNanos() - started) / 1_000_000L).coerceAtLeast(0L))
    }

    private inline fun guarded(action: () -> Unit) {
        if (!retired) try { action() } catch (_: Exception) { stopFailed() }
    }

    private fun stopFailed() {
        if (!retired) main.post { if (!retired) { close(); failure() } }
    }

    override fun close() {
        if (retired) return
        retired = true
        worker.post {
            worker.removeCallbacks(expire)
            worker.removeCallbacks(captureNext)
            session?.close(); session = null
            device?.close(); device = null
            reader?.close(); reader = null
            preview.release()
            pendingValues = null
            pendingExposure = null
            jpegBytes = ByteArray(0)
            if (!opening) thread.quitSafely()
        }
    }
}
