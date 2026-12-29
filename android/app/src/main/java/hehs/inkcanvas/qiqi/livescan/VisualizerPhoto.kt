package hehs.inkcanvas.qiqi.livescan

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Matrix
import android.graphics.Paint
import android.graphics.Path
import android.graphics.RectF
import android.media.ExifInterface
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.io.InputStream
import java.io.OutputStream
import java.nio.ByteBuffer
import kotlin.math.min

internal data class CameraPoint(val x: Float, val y: Float)

/** Coordinates live in the upright original image and remain stable when mirrored or rotated. */
internal class VisualizerPhoto(val bitmap: Bitmap, initialRotation: Int, initialMirror: Boolean) {
    var rotation = initialRotation
        private set
    var mirror = initialMirror
        private set
    private data class Stroke(val color: Int, val width: Int, val points: List<CameraPoint>)
    private val initialOrientation = initialRotation to initialMirror
    private val strokes = ArrayList<Stroke>()
    private var active: MutableList<CameraPoint>? = null
    private var ink = 0xffe5484d.toInt()
    private var weight = 4
    val edited get() = annotated || rotation != initialOrientation.first || mirror != initialOrientation.second
    val annotated get() = strokes.isNotEmpty() || active != null

    fun rotate() { rotation = (rotation + 90) % 360 }
    fun flip() { mirror = !mirror }
    fun start(point: CameraPoint, color: Int = 0xffe5484d.toInt(), width: Int = 4): Boolean {
        if (strokes.size >= 200 || width !in 1..20 || active != null) return false
        ink = color
        weight = width
        active = mutableListOf(point)
        return true
    }

    fun append(point: CameraPoint) {
        active?.let { if (it.size < 6000 && it.last() != point) it += point }
    }

    fun end(): Boolean {
        val stroke = active ?: return false
        strokes += Stroke(ink, weight, stroke.toList())
        active = null
        return true
    }

    fun cancel() { active = null }
    fun undo() { strokes.removeLastOrNull() }

    fun viewImage(available: RectF): RectF {
        val sideways = rotation % 180 != 0
        val width = (if (sideways) bitmap.height else bitmap.width).toFloat()
        val height = (if (sideways) bitmap.width else bitmap.height).toFloat()
        val scale = min(available.width() / width, available.height() / height)
        val x = width * scale / 2
        val y = height * scale / 2
        return RectF(available.centerX() - x, available.centerY() - y, available.centerX() + x, available.centerY() + y)
    }

    fun point(available: RectF, x: Float, y: Float, clamp: Boolean = false): CameraPoint? {
        val image = viewImage(available)
        if (!clamp && !image.contains(x, y)) return null
        val values = floatArrayOf(x, y)
        val inverse = Matrix()
        if (!transform(image).invert(inverse)) return null
        inverse.mapPoints(values)
        return CameraPoint((values[0] / bitmap.width).coerceIn(0f, 1f),
            (values[1] / bitmap.height).coerceIn(0f, 1f))
    }

    private fun transform(image: RectF): Matrix {
        val scale = if (rotation % 180 == 0) image.width() / bitmap.width else image.width() / bitmap.height
        return Matrix().apply {
            setTranslate(-bitmap.width / 2f, -bitmap.height / 2f)
            postRotate(rotation.toFloat())
            postScale(if (mirror) -scale else scale, scale)
            postTranslate(image.centerX(), image.centerY())
        }
    }

    fun draw(canvas: Canvas, available: RectF) {
        val current = active?.let { Stroke(ink, weight, it) }
        render(canvas, viewImage(available), if (current == null) strokes else strokes + current)
    }

    private fun render(canvas: Canvas, target: RectF, paths: List<Stroke>) {
        val saved = canvas.save()
        canvas.concat(transform(target))
        val paint = Paint(Paint.ANTI_ALIAS_FLAG or Paint.FILTER_BITMAP_FLAG)
        canvas.drawBitmap(bitmap, 0f, 0f, paint)
        paint.strokeCap = Paint.Cap.ROUND
        paint.strokeJoin = Paint.Join.ROUND
        val path = Path()
        for ((color, width, points) in paths) {
            paint.color = color
            paint.strokeWidth = (min(bitmap.width, bitmap.height) * (width / 800f)).coerceAtLeast(1f)
            val start = points.first()
            if (points.size == 1) {
                paint.style = Paint.Style.FILL
                canvas.drawCircle(start.x * bitmap.width, start.y * bitmap.height, paint.strokeWidth / 2, paint)
            } else {
                paint.style = Paint.Style.STROKE
                path.reset()
                path.moveTo(start.x * bitmap.width, start.y * bitmap.height)
                for (index in 1 until points.size) {
                    val point = points[index]
                    path.lineTo(point.x * bitmap.width, point.y * bitmap.height)
                }
                canvas.drawPath(path, paint)
            }
        }
        canvas.restoreToCount(saved)
    }

    fun copyForOutput(): VisualizerPhoto = VisualizerPhoto(bitmap, rotation, mirror).also { snapshot ->
        snapshot.strokes.addAll(strokes)
    }

    fun write(output: OutputStream, maxEdge: Int, quality: Int) {
        val sideways = rotation % 180 != 0
        val scale = min(1f, maxEdge.toFloat() / maxOf(bitmap.width, bitmap.height))
        val w = ((if (sideways) bitmap.height else bitmap.width) * scale).toInt().coerceAtLeast(1)
        val h = ((if (sideways) bitmap.width else bitmap.height) * scale).toInt().coerceAtLeast(1)
        val result = Bitmap.createBitmap(w, h, Bitmap.Config.ARGB_8888)
        try {
            val canvas = Canvas(result)
            canvas.drawColor(Color.WHITE)
            render(canvas, RectF(0f, 0f, w.toFloat(), h.toFloat()), strokes)
            check(result.compress(Bitmap.CompressFormat.JPEG, quality, output))
        } finally {
            result.recycle()
        }
    }

    companion object {
        private const val MAX_IMAGE = 24 * 1024 * 1024

        fun decode(input: InputStream): Bitmap? {
            val buffer = ByteArray(16 * 1024)
            val data = ByteArrayOutputStream()
            while (true) {
                if (Thread.currentThread().isInterrupted) return null
                val count = input.read(buffer)
                if (count < 0) break
                if (count == 0 || data.size() + count > MAX_IMAGE) return null
                data.write(buffer, 0, count)
            }
            return decodeImage(data.toByteArray())
        }

        fun decode(data: ByteBuffer): Bitmap? {
            if (data.remaining() !in 4..MAX_IMAGE) return null
            return decodeImage(ByteArray(data.remaining()).also(data::get))
        }

        private fun decodeImage(bytes: ByteArray): Bitmap? {
            if (bytes.size !in 4..MAX_IMAGE) return null
            val opts = BitmapFactory.Options().apply { inJustDecodeBounds = true }
            BitmapFactory.decodeByteArray(bytes, 0, bytes.size, opts)
            if (opts.outWidth <= 0 || opts.outHeight <= 0 || opts.outWidth.toLong() * opts.outHeight > 16_777_216)
                return null
            opts.inJustDecodeBounds = false
            opts.inSampleSize = 1
            while (opts.outWidth.toLong() / opts.inSampleSize * (opts.outHeight / opts.inSampleSize) > 8_000_000)
                opts.inSampleSize *= 2
            val bitmap = BitmapFactory.decodeByteArray(bytes, 0, bytes.size, opts) ?: return null
            val orientation = runCatching {
                ExifInterface(ByteArrayInputStream(bytes)).getAttributeInt(ExifInterface.TAG_ORIENTATION,
                    ExifInterface.ORIENTATION_NORMAL)
            }.getOrDefault(ExifInterface.ORIENTATION_NORMAL)
            val matrix = Matrix().apply {
                when (orientation) {
                    ExifInterface.ORIENTATION_FLIP_HORIZONTAL -> setScale(-1f, 1f)
                    ExifInterface.ORIENTATION_FLIP_VERTICAL -> setScale(1f, -1f)
                    ExifInterface.ORIENTATION_ROTATE_180 -> setRotate(180f)
                    ExifInterface.ORIENTATION_ROTATE_90 -> setRotate(90f)
                    ExifInterface.ORIENTATION_ROTATE_270 -> setRotate(270f)
                    ExifInterface.ORIENTATION_TRANSPOSE -> { setRotate(90f); postScale(-1f, 1f) }
                    ExifInterface.ORIENTATION_TRANSVERSE -> { setRotate(270f); postScale(-1f, 1f) }
                }
            }
            return if (matrix.isIdentity) bitmap else
                Bitmap.createBitmap(bitmap, 0, 0, bitmap.width, bitmap.height, matrix, true).also {
                    if (it !== bitmap) bitmap.recycle()
                }
        }
    }
}
