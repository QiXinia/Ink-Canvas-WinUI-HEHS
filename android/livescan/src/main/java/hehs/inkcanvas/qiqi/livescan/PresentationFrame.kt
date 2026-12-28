package hehs.inkcanvas.qiqi.livescan

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.ImageFormat
import android.graphics.Matrix
import android.graphics.Rect
import android.graphics.YuvImage
import android.media.Image
import java.io.ByteArrayOutputStream

/** The optional preview stream is small. Keep a single JPEG below the IPC frame limit. */
internal object PresentationFrame {
    fun encode(image: Image, rotation: Int, mirror: Boolean): ByteArray? {
        val width = image.width
        val height = image.height
        if (width % 2 != 0 || height % 2 != 0 || width.toLong() * height !in 1..921600) return null
        val planes = image.planes
        val nv21 = ByteArray(width * height * 3 / 2)
        for (index in planes.indices) {
            val plane = planes[index]
            val input = plane.buffer.duplicate()
            val start = input.position()
            val step = if (index == 0) 1 else 2
            val offset = if (index == 0) 0 else width * height + (2 - index)
            for (y in 0 until height / step) {
                for (x in 0 until width / step) {
                    nv21[offset + y * width + x * step] =
                        input.get(start + y * plane.rowStride + x * plane.pixelStride)
                }
            }
        }
        val output = ByteArrayOutputStream()
        if (!YuvImage(nv21, ImageFormat.NV21, width, height, null)
                .compressToJpeg(Rect(0, 0, width, height), 68, output)) return null
        val jpeg = output.toByteArray()
        if (rotation % 360 == 0 && !mirror) return jpeg.takeIf { it.size <= 512 * 1024 }
        val source = BitmapFactory.decodeByteArray(jpeg, 0, jpeg.size) ?: return null
        val transform = Matrix().apply {
            postRotate(rotation.toFloat())
            if (mirror) postScale(-1f, 1f)
        }
        val result = Bitmap.createBitmap(source, 0, 0, width, height, transform, true)
        return try {
            output.reset()
            if (result.compress(Bitmap.CompressFormat.JPEG, 68, output) && output.size() <= 512 * 1024)
                output.toByteArray() else null
        } finally {
            if (result !== source) result.recycle()
            source.recycle()
        }
    }
}
