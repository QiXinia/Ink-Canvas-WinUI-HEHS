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
    private val strokes = ArrayList<List<CameraPoint>>()
    private var active: MutableList<CameraPoint>? = null
    val annotated get() = strokes.isNotEmpty() || active != null

    fun rotate() { rotation = (rotation + 90) % 360 }
    fun flip() { mirror = !mirror }
    fun start(point: CameraPoint): Boolean {
        if (strokes.size >= 200) return false
        active = mutableListOf(point)
        return true
    }

    fun append(point: CameraPoint) {
        active?.let { if (it.size < 6000 && it.last() != point) it += point }
    }

    fun end(): Boolean {
        val stroke = active ?: return false
        strokes += stroke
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
        render(canvas, viewImage(available), strokes + listOfNotNull(active))
    }

    private fun render(canvas: Canvas, target: RectF, paths: List<List<CameraPoint>>) {
        val saved = canvas.save()
        canvas.concat(transform(target))
        val paint = Paint(Paint.ANTI_ALIAS_FLAG or Paint.FILTER_BITMAP_FLAG)
        canvas.drawBitmap(bitmap, 0f, 0f, paint)
        paint.color = 0xffe42b33.toInt()
        paint.strokeWidth = (min(bitmap.width, bitmap.height) / 200f).coerceAtLeast(2f)
        paint.strokeCap = Paint.Cap.ROUND
        paint.strokeJoin = Paint.Join.ROUND
        val path = Path()
        for (points in paths) {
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
        fun decode(data: ByteBuffer): Bitmap? {
            if (data.remaining() !in 4..24 * 1024 * 1024) return null
            val bytes = ByteArray(data.remaining()).also(data::get)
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
