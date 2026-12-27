package hehs.inkcanvas.qiqi.features

import android.graphics.BitmapFactory
import hehs.inkcanvas.qiqi.PageInkSnapshot
import hehs.inkcanvas.qiqi.RasterPdfWriter
import hehs.inkcanvas.qiqi.RasterSize
import hehs.inkcanvas.qiqi.board.BackgroundPages
import hehs.inkcanvas.qiqi.board.MAX_MEDIA
import hehs.inkcanvas.qiqi.inkStamp
import hehs.inkcanvas.qiqi.rasterSize
import java.io.OutputStream

internal fun officePageSize(bytes: ByteArray): RasterSize {
    val bounds = BitmapFactory.Options().apply { inJustDecodeBounds = true }
    BitmapFactory.decodeByteArray(bytes, 0, bytes.size, bounds)
    if (bounds.outWidth !in 1..8192 || bounds.outHeight !in 1..8192 ||
        bounds.outWidth.toLong() * bounds.outHeight > 16_000_000L) throw OfficeSizeException()
    return RasterSize(bounds.outWidth, bounds.outHeight)
}

/** Resolve the source page by its actual number, including descending or non-contiguous selections. */
internal fun OfficeSession.boardPages(
    indices: List<Int>, capacity: Int, ink: PageInkSnapshot, progress: (Int) -> Unit
): BackgroundPages {
    val images = images(indices, capacity, MAX_MEDIA, progress)
    return BackgroundPages.preparePages(images) { slot, scale ->
        val page = indices[slot]
        if (page in ink.pages) ink.strokes(page, officePageSize(images[slot]).width * scale)
        else emptyList()
    }
}

/** The immutable background uses the final animation frame. Ink remains a separate editable stamp. */
internal fun OfficeSession.writePdf(
    output: OutputStream, ink: PageInkSnapshot, progress: (Int) -> Unit
) {
    val writer = RasterPdfWriter(output, pageCount)
    for (index in 0 until pageCount) {
        if (Thread.currentThread().isInterrupted) throw InterruptedException()
        val jpeg = page(index, Int.MAX_VALUE).page.jpeg
        val size = officePageSize(jpeg)
        val paper = rasterSize(size.width.toFloat() / size.height, 792)
        val strokes = ink.strokes(index, paper.width * 4f / 3f)
        writer.addPage(size, jpeg, if (strokes.isEmpty()) null else inkStamp(strokes, paper))
        progress(index + 1)
    }
    writer.finish()
}
