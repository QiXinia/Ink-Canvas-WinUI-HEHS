package hehs.inkcanvas.qiqi

import android.app.Activity
import hehs.inkcanvas.qiqi.board.BoardPdfSource
import hehs.inkcanvas.qiqi.board.BoardPdfStorage
import hehs.inkcanvas.qiqi.board.BoardSnapshot
import hehs.inkcanvas.qiqi.board.MAX_BRIDGED_BOARD_PDF_BYTES
import hehs.inkcanvas.qiqi.features.OfficeBridge
import hehs.inkcanvas.qiqi.features.OfficeContract
import hehs.inkcanvas.qiqi.features.PdfWebBridge
import java.io.File
import java.io.InputStream
import java.util.Base64
import java.util.concurrent.CompletableFuture
import java.util.concurrent.TimeUnit
import org.json.JSONObject

/** The decode worker requests a local WebView only when an ICINK actually has a matching PDF source. */
internal fun Activity.loadBoardWithPdf(input: InputStream): BoardSnapshot {
    val storage = runCatching { BoardPdfStorage.inAppFiles(filesDir) }.getOrNull() ?: return BoardSnapshot.load(input)
    var sanitizer: BoardPdfBridge? = null
    var attempted = false
    try {
        return BoardSnapshot.load(input, storage) { source ->
            if (source.length() > MAX_BRIDGED_BOARD_PDF_BYTES) return@load false
            if (!attempted) {
                attempted = true
                val ready = CompletableFuture<BoardPdfBridge?>()
                runOnUiThread {
                    if (!ready.isDone) {
                        val bridge = if (isDestroyed || isFinishing) null else runCatching { BoardPdfBridge(this) }.getOrNull()
                        if (!ready.complete(bridge)) bridge?.close()
                    }
                }
                try {
                    sanitizer = ready.get(30, TimeUnit.SECONDS)
                } catch (failure: Exception) {
                    if (!ready.cancel(false)) ready.getNow(null)?.close()
                    if (failure is InterruptedException || Thread.currentThread().isInterrupted) throw failure
                }
            }
            sanitizer?.verify(source) == true
        }
    } finally {
        sanitizer?.close()
    }
}

/** Use the packaged, offline PDF sanitizer from the document worker. Create the bridge on the UI thread. */
internal class BoardPdfBridge(activity: Activity, rangeInput: Boolean = false) : AutoCloseable {
    private val regular = if (rangeInput) null else OfficeBridge(activity)
    private val ranges = if (rangeInput) PdfWebBridge(activity, boardOnly = true) else null

    fun prepare(source: File, pages: IntArray, count: Int): Boolean = attempt {
        ranges?.let { return@attempt it.openBoard(source, pages, count) }
        val connection = checkNotNull(regular)
        if (source.length() !in 1L..OfficeContract.MAX_DOCUMENT.toLong()) return@attempt false
        connection.send(source)
        val result = connection.request("pdfInk", "prepareBoardPages", pages, maxChars = 1024) as? JSONObject
        result?.optBoolean("ok") == true && result.optInt("count") == count
    } == true

    fun extract(index: Int, turns: Int, bytesLeft: Long, storage: BoardPdfStorage): BoardPdfSource? = attempt {
        val limit = minOf(bytesLeft, MAX_BRIDGED_BOARD_PDF_BYTES.toLong()).toInt()
        if (limit <= 0) return@attempt null
        ranges?.let { reader ->
            return@attempt reader.boardPage(index, turns, limit) { input, size -> storePage(input, size, storage) }
        }
        val connection = checkNotNull(regular)
        val encodedLength = (limit + 2) / 3 * 4
        val result = connection.request("takeBoardPdfPage", index, limit, turns, maxChars = encodedLength + 1024)
            as? JSONObject ?: return@attempt null
        if (!result.optBoolean("ok")) return@attempt null
        val length = result.opt("length") as? Int ?: return@attempt null
        if (length !in 1..limit) return@attempt null
        val base64 = result.opt("base64") as? String ?: return@attempt null
        if (base64.length != (length + 2) / 3 * 4) return@attempt null
        Base64.getDecoder().wrap(AsciiInput(base64)).use { input -> storePage(input, length, storage) }
    }

    // Both packaged renderers run validateBoardPage before returning bytes. Imported archives are
    // independently checked by verify(), even when their attachment digest is correctly declared.
    private fun storePage(input: InputStream, length: Int, storage: BoardPdfStorage) =
        storage.stage(input, length)?.use { staged ->
            if (staged.reference.length != length) null
            else storage.validate(staged, staged.reference) { true }
        }

    fun verify(source: File): Boolean = attempt {
        val connection = checkNotNull(regular)
        if (source.length() !in 1L..MAX_BRIDGED_BOARD_PDF_BYTES.toLong()) return@attempt false
        connection.send(source)
        val result = connection.request("pdfInk", "validateBoardPage", intArrayOf(), maxChars = 1024) as? JSONObject
        result?.optBoolean("ok") == true
    } == true

    override fun close() {
        regular?.close()
        ranges?.close()
    }

    private fun <T> attempt(work: () -> T): T? = try {
        work()
    } catch (failure: Exception) {
        if (failure is InterruptedException || Thread.currentThread().isInterrupted) throw failure
        null
    }

    // Decode directly into private storage without holding another 32 MiB ASCII array in the app heap.
    private class AsciiInput(private val encoded: String) : InputStream() {
        private var index = 0
        override fun read(): Int {
            if (index == encoded.length) return -1
            val value = encoded[index++].code
            require(value <= 127)
            return value
        }
    }
}
