package hehs.inkcanvas.qiqi

import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.net.Uri
import android.os.SystemClock
import hehs.inkcanvas.qiqi.board.BoardFile
import hehs.inkcanvas.qiqi.board.BoardSnapshot
import hehs.inkcanvas.qiqi.board.Deck
import hehs.inkcanvas.qiqi.board.InkStyle
import hehs.inkcanvas.qiqi.board.Sample
import hehs.inkcanvas.qiqi.board.Stroke
import hehs.inkcanvas.qiqi.board.Vec
import java.io.ByteArrayOutputStream
import java.io.File
import kotlin.math.abs
import org.json.JSONArray
import org.json.JSONObject

/** Exercises original-file extraction, board insertion, ICINK reopening and native tiles. */
internal fun ScreenProbeActivity.proveCapacityPdfVector(argument: String) {
    val fixture = ScreenPdfCapacityFixture.entries.first { it.argument == argument }
    val proofPath = File(filesDir, "qa-capacity-$argument.json")
    val archive = File(filesDir, "qa-capacity-$argument.icink")
    fun <T> step(stage: String, work: () -> T): T {
        proofPath.writeText(JSONObject().put("stage", stage).toString())
        try {
            return work()
        } catch (failure: Throwable) {
            proofPath.writeText(JSONObject().put("stage", stage).put("failure", failure.javaClass.simpleName)
                .put("details", failure.message?.take(160)).toString())
            throw failure
        }
    }
    task("app.board.openFailed", {
        step("write-source") {
            val source = File.createTempFile("qa-capacity-", ".pdf", cacheDir)
            try {
                fixture.write(source)
                val input = PdfInput.inspect(source)
                check(input.pageCount == fixture.pageCount && !input.requiresSecurityCheck && !input.mayHaveInk)
                fixture.expectedBytes?.let { check(source.length() == it) }
                input
            } catch (failure: Throwable) {
                source.delete()
                throw failure
            }
        }
    }, dispose = { it.file.delete() }) { input ->
        val book = step("create-reader") { DevicePdfBook(this, input, Uri.EMPTY) }
        val sourceBytes = input.file.length()
        task("app.board.openFailed", {
            step("open-reader") {
                try { book.open() } catch (failure: Throwable) { book.close(); throw failure }
                book
            }
        }, dispose = DevicePdfBook::close) { opened ->
            val operation = step("create-board-import") {
                opened.boardImport() ?: run { opened.close(); error("No capacity PDF import operation") }
            }
            val last = fixture.pageCount - 1
            val ink = Stroke(listOf(Sample(Vec(120f, 400f), .21f, 3f, 10, hasPressure = true),
                Sample(Vec(220f, 478f), .78f, 8f, 50, hasPressure = true)), InkStyle(Color.BLUE),
                id = "d30c3156-0a91-47d7-b079-c24bb90dc355")
            val selected = listOf(PdfSlot(last), PdfSlot(last, 1))
            task("modules.pdf.module.importFailed", {
                step("import-last-page-both-orientations") {
                    try {
                        val prepared = operation.prepare(selected, PageInkSnapshot(mapOf(last to listOf(ink))), 2_000_000) {}
                        check(prepared.pages.size == selected.size && prepared.pdfImageFallbackCount == 0)
                        val plain = prepared.pages[0].viewport
                        val rotated = prepared.pages[1].viewport
                        check(plain.y > plain.x && rotated.x > rotated.y)
                        check(abs(plain.x - rotated.y) < 2f && abs(plain.y - rotated.x) < 2f)
                        prepared
                    } finally {
                        operation.close()
                        opened.close()
                    }
                }
            }) { prepared ->
                val snapshot = step("insert-board-pages") {
                    board.load(BoardSnapshot(BoardFile(), 0L, Vec(1280f, 720f)))
                    check(board.addBackgroundPages(prepared))
                    board.snapshot()
                }
                task("app.board.openFailed", {
                    step("reopen-icink") {
                        archive.outputStream().buffered().use(snapshot::save)
                        val reloaded = archive.inputStream().buffered().use(::loadBoardWithPdf)
                        val pages = reloaded.document.main.pages
                        check(pages.size == 2)
                        val references = pages.mapIndexed { index, page ->
                            val original = prepared.pages[index]
                            val image = checkNotNull(page.pageBackground)
                            val pdf = checkNotNull(image.pdfSource)
                            check(image.locked && pdf.reference == original.pageBackground?.pdfSource?.reference)
                            check(pdf.reference.length < 64 * 1024)
                            pdf.file.readPdf { renderer ->
                                check(renderer.pageCount == 1)
                                renderer.openPage(0).use { native ->
                                    check(if (index == 0) native.height > native.width else native.width > native.height)
                                }
                            }
                            val sample = page.elements.filterIsInstance<Stroke>().single()
                            check(sample.id == ink.id && sample.samples.map(Sample::pressure) == ink.samples.map(Sample::pressure))
                            check(sample.samples.map(Sample::time) == ink.samples.map(Sample::time))
                            pdf.reference
                        }
                        check(references[0] != references[1])
                        reloaded to JSONObject().put("stage", "render-native-tile").put("sourceBytes", sourceBytes)
                            .put("sourcePages", fixture.pageCount).put("selectedSourcePage", last + 1)
                            .put("sourceLabel", fixture.label(last)).put("archiveBytes", archive.length())
                            .put("pdfBytes", JSONArray(references.map { it.length }))
                            .put("pdfSha256", JSONArray(references.map { it.sha256 })).put("editableInkPreserved", true)
                    }
                }) { (reloaded, proof) ->
                    step("render-native-tile") { showCapacityPdfTile(reloaded, proofPath, proof) }
                }
            }
        }
    }
}

private fun ScreenProbeActivity.showCapacityPdfTile(reloaded: BoardSnapshot, proofPath: File, proof: JSONObject) {
    val last = reloaded.document.main.pages.last()
    val picture = checkNotNull(last.pageBackground)
    val clear = Bitmap.createBitmap(12, 12, Bitmap.Config.ARGB_8888)
    val preview = try {
        clear.eraseColor(Color.WHITE)
        ByteArrayOutputStream().also { check(clear.compress(Bitmap.CompressFormat.PNG, 100, it)) }.toByteArray()
    } finally { clear.recycle() }
    val page = last.copy(elements = listOf(picture.copy(data = preview)))
    board.load(BoardSnapshot(BoardFile(Deck(listOf(page))), 0L, page.viewport))
    board.fitAll()
    proofPath.writeText(proof.toString())
    val deadline = SystemClock.uptimeMillis() + 15_000
    fun poll() {
        if (isFinishing || isDestroyed) return
        val frame = Bitmap.createBitmap(board.width, board.height, Bitmap.Config.ARGB_8888)
        val count = try {
            board.draw(Canvas(frame))
            var green = 0
            for (y in 0 until frame.height step 2) for (x in 0 until frame.width step 2) {
                val pixel = frame.getPixel(x, y)
                val color = Color.green(pixel)
                if (color > Color.red(pixel) + 30 && color > Color.blue(pixel) + 26) green++
            }
            green
        } finally { frame.recycle() }
        if (count > 6) proofPath.writeText(proof.put("stage", "complete").put("nativeGreenLinePixels", count).toString())
        else if (SystemClock.uptimeMillis() < deadline) board.postDelayed(::poll, 240)
        else proofPath.writeText(proof.put("failure", "Native tiles did not show the last page's green line").toString())
    }
    board.post(::poll)
}
