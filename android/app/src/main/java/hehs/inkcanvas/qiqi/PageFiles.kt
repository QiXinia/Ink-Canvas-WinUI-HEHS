package hehs.inkcanvas.qiqi

import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.Color
import android.graphics.Matrix
import android.graphics.pdf.PdfRenderer
import androidx.exifinterface.media.ExifInterface
import android.net.Uri
import android.os.ParcelFileDescriptor
import hehs.inkcanvas.qiqi.board.BackgroundPages
import hehs.inkcanvas.qiqi.board.BoardPdfSource
import hehs.inkcanvas.qiqi.board.BoardSnapshot
import hehs.inkcanvas.qiqi.board.ENB_MIME
import hehs.inkcanvas.qiqi.board.MAX_MEDIA
import java.io.ByteArrayOutputStream
import java.io.File
import java.io.IOException
import java.io.OutputStream
import kotlin.math.max

internal class MediaLimitException : IOException()

/** Stage a single bounded file so stream-only providers work with seekable native decoders. */
internal fun stageFile(context: Context, source: Uri, maxSize: Int): File {
    val file = File.createTempFile("ink-upload-", ".tmp", context.cacheDir)
    try {
        checkNotNull(context.contentResolver.openInputStream(source)).use { input ->
            file.outputStream().buffered().use { out ->
                val chunk = ByteArray(64 * 1024)
                var remaining = maxSize
                while (true) {
                    val size = input.read(chunk)
                    if (size < 0) break
                    if (size > remaining) throw MediaLimitException()
                    out.write(chunk, 0, size)
                    remaining -= size
                }
                require(remaining < maxSize)
            }
        }
        return file
    } catch (error: Throwable) {
        file.delete()
        throw error
    }
}

internal fun readPhoto(file: File): ByteArray {
    val options = BitmapFactory.Options().apply { inJustDecodeBounds = true }
    BitmapFactory.decodeFile(file.path, options)
    val longest = max(options.outWidth, options.outHeight)
    require(longest > 0 && options.outHeight > 0 && options.outWidth > 0)
    if (longest > 100_000) throw MediaLimitException()
    val orientation = runCatching {
        file.inputStream().use {
            ExifInterface(it).getAttributeInt(ExifInterface.TAG_ORIENTATION, ExifInterface.ORIENTATION_NORMAL)
        }
    }.getOrDefault(ExifInterface.ORIENTATION_NORMAL)
    val rotate = Matrix().apply {
        when (orientation) {
            ExifInterface.ORIENTATION_FLIP_HORIZONTAL -> setScale(-1f, 1f)
            ExifInterface.ORIENTATION_ROTATE_180 -> setRotate(180f)
            ExifInterface.ORIENTATION_FLIP_VERTICAL -> setScale(1f, -1f)
            ExifInterface.ORIENTATION_TRANSPOSE -> { setRotate(90f); postScale(-1f, 1f) }
            ExifInterface.ORIENTATION_ROTATE_90 -> setRotate(90f)
            ExifInterface.ORIENTATION_TRANSVERSE -> { setRotate(-90f); postScale(-1f, 1f) }
            ExifInterface.ORIENTATION_ROTATE_270 -> setRotate(-90f)
        }
    }
    options.inJustDecodeBounds = false
    while (longest / options.inSampleSize.coerceAtLeast(1) > 2560) {
        options.inSampleSize = options.inSampleSize.coerceAtLeast(1) * 2
    }
    val raw = checkNotNull(BitmapFactory.decodeFile(file.path, options))
    try {
        if (rotate.isIdentity && options.inSampleSize <= 1 && file.length() <= 8 * 1024 * 1024 &&
            options.outMimeType in listOf("image/png", "image/jpeg")) return file.readBytes()
        val oriented = Bitmap.createBitmap(raw, 0, 0, raw.width, raw.height, rotate, true)
        try {
            val output = ByteArrayOutputStream()
            val format = if (oriented.hasAlpha()) Bitmap.CompressFormat.PNG else Bitmap.CompressFormat.JPEG
            check(oriented.compress(format, 94, output))
            return output.toByteArray()
        } finally { if (oriented !== raw) oriented.recycle() }
    } finally { raw.recycle() }
}

internal fun File.openPdfRenderer(): PdfRenderer {
    val descriptor = ParcelFileDescriptor.open(this, ParcelFileDescriptor.MODE_READ_ONLY)
    return try { PdfRenderer(descriptor) }
        catch (error: Throwable) { descriptor.close(); throw error }
}

internal inline fun <T> File.readPdf(block: (PdfRenderer) -> T): T = openPdfRenderer().use(block)

internal fun PdfRenderer.Page.renderPaper(edge: Int): Bitmap {
    val size = rasterSize(width.toFloat() / height, edge)
    val bitmap = Bitmap.createBitmap(size.width, size.height, Bitmap.Config.ARGB_8888)
    try {
        bitmap.eraseColor(Color.WHITE)
        render(bitmap, null, null, PdfRenderer.Page.RENDER_MODE_FOR_DISPLAY)
        return bitmap
    } catch (error: Throwable) {
        bitmap.recycle()
        throw error
    }
}

/** The returned bitmap owns the pixels. This consumes the input, including on a failed rotation. */
internal fun Bitmap.turned(turns: Int): Bitmap {
    if (turns == 0) return this
    return try {
        require(turns in 1..3)
        Bitmap.createBitmap(this, 0, 0, width, height, Matrix().apply { setRotate(90f * turns) }, true)
    } finally { recycle() }
}

internal fun preparePdfBoardPages(
    pages: List<PdfSlot>, ink: PageInkSnapshot, progress: (Int) -> Unit,
    pdf: ((PdfSlot) -> BoardPdfSource?)? = null, render: (Int, Int) -> Bitmap,
): BackgroundPages {
    val sizes = mutableListOf<RasterSize>()
    val attachments = mutableListOf<BoardPdfSource?>()
    var budget = MAX_MEDIA
    val edge = when {
        pages.size > 48 -> 1280
        pages.size > 16 -> 1600
        else -> 2048
    }
    val images = pages.mapIndexed { number, slot ->
        if (Thread.currentThread().isInterrupted) throw InterruptedException()
        val bitmap = render(slot.source, edge).turned(slot.turns)
        val preview = try {
            sizes += RasterSize(bitmap.width, bitmap.height)
            val bytes = ByteArrayOutputStream()
            check(bitmap.compress(Bitmap.CompressFormat.JPEG, 92, bytes))
            budget -= bytes.size()
            if (budget < 0) throw MediaLimitException()
            bytes.toByteArray()
        } finally { bitmap.recycle() }
        if (pdf != null) attachments += pdf(slot)
        progress(number + 1)
        preview
    }
    return BackgroundPages.preparePages(images, attachments) { index, scale ->
        val size = sizes[index]
        pages[index].strokes(ink, size.width * scale, size.height * scale)
    }
}

internal enum class OutputKind(val extension: String, val mime: String) {
    BOARD("icink", "application/octet-stream"), ENB("enb", ENB_MIME), IMAGE("png", "image/png"), PDF("pdf", "application/pdf")
}

/** Returns whether any PDF ink has been merged into the page images. */
internal fun BoardSnapshot.writeDocument(kind: OutputKind, output: OutputStream): Boolean {
    var mergedInk = false
    when (kind) {
        OutputKind.BOARD -> save(output)
        OutputKind.ENB -> saveEnb(output)
        OutputKind.IMAGE -> {
            val size = rasterSize(pageRatio(pageIndex), 2560)
            val bitmap = exportPageBitmap(pageIndex, size.width, size.height)
            try { check(bitmap.compress(Bitmap.CompressFormat.PNG, 100, output)) }
            finally { bitmap.recycle() }
        }
        OutputKind.PDF -> {
            val writer = RasterPdfWriter(output, pageCount)
            for (index in 0 until pageCount) {
                if (Thread.currentThread().isInterrupted) throw InterruptedException()
                val geometry = BoardPdfGeometry(pageOutputFrame(index))
                val size = geometry.image
                val rasterInk = rasterizedPdfInk(index, geometry.toRaster)
                mergedInk = mergedInk || rasterInk.isNotEmpty()
                val ink = transformedStrokes(index, geometry.toInk, excluding = rasterInk)
                val stamp = if (ink.isEmpty()) null else inkStamp(ink, geometry.paper)
                val bitmap = exportPdfBackground(index, size.width, size.height, rasterInk, geometry.toRaster)
                try {
                    val bytes = ByteArrayOutputStream()
                    check(bitmap.compress(Bitmap.CompressFormat.JPEG, 94, bytes))
                    writer.addPage(size, bytes.toByteArray(), stamp, geometry.paper)
                } finally { bitmap.recycle() }
            }
            writer.finish()
        }
    }
    return mergedInk
}
