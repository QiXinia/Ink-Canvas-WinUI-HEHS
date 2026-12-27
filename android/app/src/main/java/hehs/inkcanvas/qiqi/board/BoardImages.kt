package hehs.inkcanvas.qiqi.board

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.Matrix
import androidx.exifinterface.media.ExifInterface
import android.util.LruCache
import java.io.ByteArrayInputStream
import kotlin.math.max

internal data class PictureInfo(val size: Vec, val mime: String, val orientation: Int)

internal object BoardImages {
    fun inspect(bytes: ByteArray): PictureInfo {
        require(bytes.size in 1..MAX_MEDIA) { "Invalid image size" }
        val bounds = BitmapFactory.Options().apply { inJustDecodeBounds = true }
        BitmapFactory.decodeByteArray(bytes, 0, bytes.size, bounds)
        val width = bounds.outWidth
        val height = bounds.outHeight
        require(width in 1..65_536 && height in 1..65_536 && width.toLong() * height <= 160_000_000L) {
            "Invalid or unsupported image dimensions"
        }
        val mime = bounds.outMimeType ?: "image/png"
        val orientation = try {
            ExifInterface(ByteArrayInputStream(bytes))
                .getAttributeInt(ExifInterface.TAG_ORIENTATION, ExifInterface.ORIENTATION_NORMAL)
        } catch (_: Exception) {
            ExifInterface.ORIENTATION_NORMAL
        }
        val size = if (orientation in 5..8) Vec(height.toFloat(), width.toFloat())
            else Vec(width.toFloat(), height.toFloat())
        return PictureInfo(size, mime, orientation)
    }

    fun decode(bytes: ByteArray): Bitmap? {
        val info = inspect(bytes)
        val options = BitmapFactory.Options()
        var sample = 1
        while (max(info.size.x, info.size.y) / sample > 4096 ||
            info.size.x * info.size.y / (sample * sample) > 4_194_304f) sample *= 2
        options.inSampleSize = sample
        val decoded = BitmapFactory.decodeByteArray(bytes, 0, bytes.size, options) ?: return null
        val matrix = Matrix()
        when (info.orientation) {
            ExifInterface.ORIENTATION_FLIP_HORIZONTAL -> matrix.setScale(-1f, 1f)
            ExifInterface.ORIENTATION_ROTATE_180 -> matrix.setRotate(180f)
            ExifInterface.ORIENTATION_FLIP_VERTICAL -> matrix.setScale(1f, -1f)
            ExifInterface.ORIENTATION_TRANSPOSE -> {
                matrix.setRotate(90f)
                matrix.postScale(-1f, 1f)
            }
            ExifInterface.ORIENTATION_ROTATE_90 -> matrix.setRotate(90f)
            ExifInterface.ORIENTATION_TRANSVERSE -> {
                matrix.setRotate(-90f)
                matrix.postScale(-1f, 1f)
            }
            ExifInterface.ORIENTATION_ROTATE_270 -> matrix.setRotate(-90f)
            else -> return decoded
        }
        val corrected = Bitmap.createBitmap(decoded, 0, 0, decoded.width, decoded.height, matrix, true)
        if (corrected !== decoded) decoded.recycle()
        return corrected
    }
}

/** Bound decoded textures independently from original document data. Never recycle a GPU display-list bitmap. */
internal class TextureCache {
    private val bitmaps = object : LruCache<ByteArray, Bitmap>(24 * 1024 * 1024) {
        override fun sizeOf(key: ByteArray, value: Bitmap) = value.allocationByteCount
    }
    private val unavailable = java.util.WeakHashMap<ByteArray, Boolean>()

    fun bitmap(bytes: ByteArray?): Bitmap? {
        if (bytes == null || unavailable.containsKey(bytes)) return null
        bitmaps.get(bytes)?.let { return it }
        val decoded = try {
            BoardImages.decode(bytes)
        } catch (_: Exception) {
            null
        }
        if (decoded == null) unavailable[bytes] = true else bitmaps.put(bytes, decoded)
        return decoded
    }

    fun clear() {
        bitmaps.evictAll()
        unavailable.clear()
    }
}

internal fun Affine.androidMatrix(): Matrix = Matrix().also {
    it.setValues(floatArrayOf(a, c, x, b, d, y, 0f, 0f, 1f))
}
