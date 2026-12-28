package hehs.inkcanvas.qiqi.plugins

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import java.io.ByteArrayOutputStream
import java.io.DataInputStream
import java.io.InputStream
import java.nio.ByteBuffer

internal object InkCastVideoFrame {
    private const val TYPE = 5
    private const val MAX_EDGE = 4096
    private const val MAX_PIXELS = 8_388_608L
    const val IDLE_MS = 45_000

    fun header(bytes: ByteArray): ByteArray {
        require(isJpeg(bytes))
        return ByteBuffer.allocate(7).put(TYPE.toByte()).putInt(bytes.size).putShort(0).array()
    }

    fun read(stream: InputStream): ByteArray {
        val input = DataInputStream(stream)
        require(input.readUnsignedByte() == TYPE)
        val length = input.readInt()
        require(length in 4..InkCastMedia.MAX_FRAME && input.readUnsignedShort() == 0)
        return ByteArray(length).also {
            input.readFully(it)
            require(isJpeg(it))
        }
    }

    fun decode(bytes: ByteArray): Bitmap {
        require(isJpeg(bytes))
        val bounds = BitmapFactory.Options().apply { inJustDecodeBounds = true }
        BitmapFactory.decodeByteArray(bytes, 0, bytes.size, bounds)
        require(bounds.outMimeType == "image/jpeg" && bounds.outWidth in 1..MAX_EDGE &&
            bounds.outHeight in 1..MAX_EDGE && bounds.outWidth.toLong() * bounds.outHeight <= MAX_PIXELS)
        val options = BitmapFactory.Options().apply {
            inSampleSize = if (maxOf(bounds.outWidth, bounds.outHeight) > 1920) 2 else 1
        }
        return requireNotNull(BitmapFactory.decodeByteArray(bytes, 0, bytes.size, options))
    }

    fun encode(bitmap: Bitmap): ByteArray? {
        val output = ByteArrayOutputStream()
        for (quality in listOf(78, 54, 36)) {
            output.reset()
            if (bitmap.compress(Bitmap.CompressFormat.JPEG, quality, output) && output.size() <= InkCastMedia.MAX_FRAME)
                return output.toByteArray()
        }
        return null
    }

    fun paused(bytes: ByteArray, label: String): ByteArray? {
        val original = decode(bytes)
        val annotated = try { original.copy(Bitmap.Config.ARGB_8888, true) } finally { original.recycle() }
            ?: return null
        return try {
            val canvas = Canvas(annotated)
            val height = (annotated.height * .12f).coerceAtLeast(1f)
            val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = 0xdd171717.toInt() }
            canvas.drawRect(0f, annotated.height - height, annotated.width.toFloat(), annotated.height.toFloat(), paint)
            paint.color = Color.WHITE
            paint.textAlign = Paint.Align.CENTER
            paint.textSize = height * .5f
            val labelWidth = paint.measureText(label)
            if (labelWidth > annotated.width * .9f) paint.textSize *= annotated.width * .9f / labelWidth
            val y = annotated.height - height * .5f - (paint.ascent() + paint.descent()) * .5f
            canvas.drawText(label, annotated.width * .5f, y, paint)
            encode(annotated)
        } finally { annotated.recycle() }
    }

    private fun isJpeg(bytes: ByteArray) = bytes.size in 4..InkCastMedia.MAX_FRAME &&
        bytes[0] == 0xff.toByte() && bytes[1] == 0xd8.toByte() && bytes[2] == 0xff.toByte()
}
