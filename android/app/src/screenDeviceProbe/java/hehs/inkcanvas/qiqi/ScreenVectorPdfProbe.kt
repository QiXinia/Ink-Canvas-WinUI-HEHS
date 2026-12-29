package hehs.inkcanvas.qiqi

import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.net.Uri
import android.os.SystemClock
import hehs.inkcanvas.qiqi.board.BoardFile
import hehs.inkcanvas.qiqi.board.BoardObject
import hehs.inkcanvas.qiqi.board.BoardPage
import hehs.inkcanvas.qiqi.board.BoardSnapshot
import hehs.inkcanvas.qiqi.board.Deck
import hehs.inkcanvas.qiqi.board.Vec
import java.io.ByteArrayOutputStream
import java.io.File
import kotlin.math.abs
import org.json.JSONArray
import org.json.JSONObject

/** Only the isolated package reads these generated Windows interoperability fixtures. */
internal fun ScreenProbeActivity.proveBoardPdfVector() {
    val local = File.createTempFile("vector-qa-", ".pdf", cacheDir)
    val book = DevicePdfBook(this, PdfInput(local, 1, mayHaveInk = false), Uri.EMPTY)
    task("app.board.openFailed", {
        File(filesDir, "qa-vector-mobile-source.pdf").copyTo(local, overwrite = true)
        val windows = File(filesDir, "qa-vector-windows.icink").inputStream().use(::loadBoardWithPdf)
        val picture = windows.document.page.elements.filterIsInstance<BoardObject>().single()
        val reference = checkNotNull(picture.pdfSource).reference
        check(reference.length == 2888 && reference.sha256 == "ebcdeb0edbaa535ddb5cbb547c7794332690ea5a96c059b048c3ce83bdc7585c")
        File(filesDir, "qa-vector-resaved.icink").outputStream().use(windows::save)
        windows
    }) { loaded ->
        val importer = checkNotNull(book.boardImport())
        task("modules.pdf.module.importFailed", {
            try {
                book.open()
                val prepared = importer.prepare(listOf(PdfSlot(0), PdfSlot(0, 1)), PageInkSnapshot(emptyMap()), 5_000_000) {}
                val pages = prepared.pages
                check(pages.size == 2)
                val sources = pages.map { checkNotNull(checkNotNull(it.pageBackground).pdfSource).reference }
                check(sources[0] != sources[1])
                check(abs(pages[0].viewport.x - pages[1].viewport.y) < 2f &&
                    abs(pages[0].viewport.y - pages[1].viewport.x) < 2f)
                File(filesDir, "qa-vector-imported.icink").outputStream().use {
                    BoardSnapshot(BoardFile(Deck(pages)), 0L, pages.first().viewport).save(it)
                }
                JSONObject().put("rotatedSources", JSONArray(sources.map { it.sha256 }))
                    .put("pageSizes", JSONArray(pages.map { JSONArray(listOf(it.viewport.x, it.viewport.y)) }))
            } finally {
                importer.close()
                book.close()
            }
        }) { proof -> showPdfTiles(loaded, proof) }
    }
}

private fun ScreenProbeActivity.showPdfTiles(loaded: BoardSnapshot, proof: JSONObject) {
    val picture = loaded.document.page.elements.filterIsInstance<BoardObject>().single()
    // A deliberately blank thumbnail makes any visible text or lines evidence of native PDF rendering.
    val blank = Bitmap.createBitmap(12, 12, Bitmap.Config.ARGB_8888)
    blank.eraseColor(Color.WHITE)
    val preview = ByteArrayOutputStream().also { blank.compress(Bitmap.CompressFormat.PNG, 100, it) }.toByteArray()
    blank.recycle()
    val page = BoardPage(listOf(picture.copy(data = preview)), viewport = Vec(picture.rect.width, picture.rect.height))
    board.load(BoardSnapshot(BoardFile(Deck(listOf(page))), 0L, page.viewport))
    board.fitAll()
    val deadline = SystemClock.uptimeMillis() + 10_000
    fun capture() {
        if (isFinishing || isDestroyed) return
        val frame = Bitmap.createBitmap(board.width, board.height, Bitmap.Config.ARGB_8888)
        val count = try {
            board.draw(Canvas(frame))
            var marked = 0
            for (y in 0 until frame.height step 4) {
                for (x in 0 until frame.width step 4) {
                    val pixel = frame.getPixel(x, y)
                    if (pixel ushr 24 == 255 && (pixel and 0x00ffffff) < 0x00b8b8b8) marked++
                }
            }
            marked
        } finally { frame.recycle() }
        if (count >= 20) {
            proof.put("vectorMarksOverBlankThumbnail", count)
            File(filesDir, "pdf-vector-proof.json").writeText(proof.toString())
        } else if (SystemClock.uptimeMillis() < deadline) board.postDelayed(::capture, 200)
        else error("No PDF marks appeared over the blank thumbnail")
    }
    board.post(::capture)
}
