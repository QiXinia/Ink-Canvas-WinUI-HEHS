package hehs.inkcanvas.qiqi.board

import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Matrix
import android.graphics.Paint
import android.graphics.pdf.PdfRenderer
import android.os.Handler
import android.os.Looper
import android.os.ParcelFileDescriptor
import android.util.LruCache
import java.util.concurrent.Executors
import kotlin.math.ceil
import kotlin.math.floor
import kotlin.math.hypot

/** Higher-resolution PDF tiles are drawn over the same image geometry as its embedded preview. */
internal class BoardPdfTiles(private val invalidate: () -> Unit) {
    private data class Key(val reference: BoardPdfReference, val width: Int, val height: Int, val x: Int, val y: Int) {
        val tileWidth get() = minOf(EDGE, width - x)
        val tileHeight get() = minOf(EDGE, height - y)

        fun destination(rect: Box) = Box(
            rect.left + rect.width * x / width, rect.top + rect.height * y / height,
            rect.left + rect.width * (x + tileWidth) / width, rect.top + rect.height * (y + tileHeight) / height,
        ).rectF()
    }

    private val main = Handler(Looper.getMainLooper())
    private val textures = object : LruCache<Key, Bitmap>(FRAME_TILES * EDGE * EDGE * 4) {
        override fun sizeOf(key: Key, value: Bitmap) = value.allocationByteCount
    }
    private val requested = LinkedHashMap<Key, BoardPdfSource>()
    private val unavailable = LruCache<BoardPdfReference, Boolean>(48)
    private var running = false
    private var generation = 0L

    fun begin() = requested.clear()

    fun end() {
        if (running) return
        val first = requested.entries.firstOrNull { (key, _) ->
            unavailable.get(key.reference) == null && textures.get(key) == null
        } ?: return
        val source = first.value
        val next = requested.keys.asSequence().filter { key -> key.reference == source.reference && textures.get(key) == null }
            .take(4).toList()
        val expected = generation
        running = true
        executor.execute {
            val output = runCatching { render(source, next) }.getOrNull()
            main.post {
                running = false
                if (generation == expected) {
                    if (output == null) unavailable.put(source.reference, true)
                    else for ((key, bitmap) in output) {
                        if (key in requested) textures.put(key, bitmap) else bitmap.recycle()
                    }
                    invalidate()
                } else output?.values?.forEach(Bitmap::recycle)
                end()
            }
        }
    }

    fun clear() {
        generation++
        requested.clear()
        textures.evictAll()
        unavailable.evictAll()
    }

    /** Returns false while the existing image preview suffices or no new tile is ready. */
    fun draw(canvas: Canvas, source: BoardPdfSource, preview: Bitmap, rect: Box, view: Affine,
             visibleLocal: Box, paint: Paint): Boolean {
        if (unavailable.get(source.reference) != null || requested.size >= FRAME_TILES) return false
        val pixelsWide = rect.width * hypot(view.a, view.b)
        val pixelsHigh = rect.height * hypot(view.c, view.d)
        if (!pixelsWide.isFinite() || !pixelsHigh.isFinite() || pixelsWide <= 0f || pixelsHigh <= 0f ||
            (pixelsWide <= preview.width && pixelsHigh <= preview.height)) return false
        val width = bucket(pixelsWide)
        val height = bucket(pixelsHigh)
        val left = ((visibleLocal.left - rect.left) / rect.width).coerceIn(0f, 1f)
        val top = ((visibleLocal.top - rect.top) / rect.height).coerceIn(0f, 1f)
        val right = ((visibleLocal.right - rect.left) / rect.width).coerceIn(0f, 1f)
        val bottom = ((visibleLocal.bottom - rect.top) / rect.height).coerceIn(0f, 1f)
        if (left >= right || top >= bottom) return false
        val ready = ArrayList<Pair<Key, Bitmap>>()
        for (y in tileStart(top, height) until ceil(bottom * height).toInt() step EDGE) {
            for (x in tileStart(left, width) until ceil(right * width).toInt() step EDGE) {
                if (requested.size >= FRAME_TILES) break
                val key = Key(source.reference, width, height, x, y)
                requested.putIfAbsent(key, source)
                textures.get(key)?.let { ready.add(key to it) }
            }
        }
        if (ready.isEmpty()) return false
        val saved = canvas.save()
        for ((key, _) in ready) canvas.clipOutRect(key.destination(rect))
        canvas.drawBitmap(preview, null, rect.rectF(), paint)
        canvas.restoreToCount(saved)
        for ((key, bitmap) in ready) canvas.drawBitmap(bitmap, null, key.destination(rect), paint)
        return true
    }

    private fun render(source: BoardPdfSource, keys: List<Key>): Map<Key, Bitmap> {
        val result = LinkedHashMap<Key, Bitmap>()
        val descriptor = ParcelFileDescriptor.open(source.file, ParcelFileDescriptor.MODE_READ_ONLY)
        val reader = try { PdfRenderer(descriptor) } catch (failure: Exception) {
            descriptor.close()
            throw failure
        }
        try {
            reader.use { pdf ->
                check(pdf.pageCount == 1)
                pdf.openPage(0).use { page ->
                    check(page.width > 0 && page.height > 0)
                    for (key in keys) {
                        val bitmap = Bitmap.createBitmap(key.tileWidth, key.tileHeight, Bitmap.Config.ARGB_8888)
                        result[key] = bitmap
                        bitmap.eraseColor(Color.WHITE)
                        val transform = Matrix().apply {
                            setScale(key.width.toFloat() / page.width, key.height.toFloat() / page.height)
                            postTranslate(-key.x.toFloat(), -key.y.toFloat())
                        }
                        page.render(bitmap, null, transform, PdfRenderer.Page.RENDER_MODE_FOR_DISPLAY)
                    }
                }
            }
            return result
        } catch (failure: Throwable) {
            result.values.forEach(Bitmap::recycle)
            throw failure
        }
    }

    private fun bucket(size: Float): Int {
        var value = 1
        while (value < size && value < 65_536) value *= 2
        return value
    }

    private fun tileStart(fraction: Float, pixels: Int) = floor(fraction * pixels / EDGE).toInt() * EDGE

    companion object {
        private const val EDGE = 512
        private const val FRAME_TILES = 16
        private val executor = Executors.newSingleThreadExecutor()
    }
}
