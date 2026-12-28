package hehs.inkcanvas.qiqi.features

import android.app.Activity
import android.os.SystemClock
import android.util.Base64
import android.webkit.WebResourceResponse
import org.json.JSONObject
import org.json.JSONTokener
import java.io.ByteArrayInputStream
import java.io.File
import java.io.IOException
import java.io.InputStream
import java.io.RandomAccessFile
import java.util.UUID
import java.util.concurrent.TimeoutException

internal object PdfWebRoute {
    const val ORIGIN = "https://pdf.inkcanvas.invalid/"
    const val ENTRY = ORIGIN + "reader.html"
    private val staticScripts = setOf("reader.js", "limits.js", "secure-ink.js", "range-source.js",
        "pdfjs/pdf.min.mjs", "pdfjs/pdf.worker.min.mjs")
    private val decoders = Regex("""pdfjs/wasm/(?:jbig2|openjpeg)_nowasm_fallback\.js""")
    private val wasm = Regex("""pdfjs/wasm/(?:jbig2|openjpeg|qcms_bg)\.wasm""")
    private val data = Regex("""pdfjs/(?:cmaps/[A-Za-z0-9-]+\.bcmap|standard_fonts/[A-Za-z0-9-]+\.(?:pfb|ttf)|iccs/[A-Za-z0-9-]+\.icc)""")

    fun asset(url: String, method: String, main: Boolean): LocalRendererAsset? {
        if (method != "GET" || !url.startsWith(ORIGIN) || (main && url != ENTRY)) return null
        val name = url.removePrefix(ORIGIN)
        val type = when {
            name == "reader.html" -> "text/html"
            name in staticScripts || decoders.matches(name) -> "text/javascript"
            wasm.matches(name) -> "application/wasm"
            data.matches(name) -> "application/octet-stream"
            else -> return null
        }
        return LocalRendererAsset("pdf-fallback/$name", type)
    }

    fun range(url: String, method: String, main: Boolean, sourceId: String, fileSize: Long): Pair<Long, Int>? {
        val prefix = ORIGIN + "source/$sourceId/"
        if (main || method != "GET" || !url.startsWith(prefix)) return null
        val parts = url.substring(prefix.length).split('/')
        if (parts.size != 2 || parts.any { part -> !part.all { it in '0'..'9' } }) return null
        val offset = parts[0].toLongOrNull() ?: return null
        val length = parts[1].toIntOrNull() ?: return null
        if (length !in 1..(512 * 1024) || offset !in 0..(fileSize - length)) return null
        return offset to length
    }
}

/** The isolated viewer and PDF.js worker handle authenticated documents. Bytes cross the
 * bridge in bounded chunks and no decrypted document is written to the application cache. */
internal class PdfWebBridge(activity: Activity) : AutoCloseable {
    private val id = UUID.randomUUID().toString()
    private val rangeId = UUID.randomUUID().toString()
    @Volatile private var source: File? = null
    private val renderer = LocalDocumentWebView(
        activity, PdfWebRoute.ENTRY, "!!window.pdfReader && typeof window.pdfReader.start === 'function'",
        ::readRange, PdfWebRoute::asset
    )

    fun open(file: File, password: String): JSONObject {
        val length = file.length()
        require(length in 1..OfficeContract.MAX_PDF_DOCUMENT.toLong())
        source = file
        val params = JSONObject().put("id", rangeId).put("length", length).put("password", password)
        return request("openRange", params.toString()) as JSONObject
    }

    fun request(command: String, argument: String = "null"): Any =
        withResult(command, argument) { value, _ -> value }

    private fun readRange(url: String, method: String, main: Boolean): WebResourceResponse? {
        val file = source ?: return null
        val (offset, length) = PdfWebRoute.range(url, method, main, rangeId, file.length()) ?: return null
        return try {
            val bytes = ByteArray(length)
            RandomAccessFile(file, "r").use { input ->
                input.seek(offset)
                input.readFully(bytes)
            }
            WebResourceResponse("application/octet-stream", null, 200, "OK",
                mapOf("Cache-Control" to "no-store", "X-Content-Type-Options" to "nosniff"),
                ByteArrayInputStream(bytes))
        } catch (_: IOException) {
            null
        }
    }

    fun writeInk(records: String, output: File): Int {
        val bytes = records.toByteArray()
        bytes.inputStream().use { transfer(it, bytes.size.toLong(), MAX_INK_BYTES) }
        return withResult("saveInk", "null") { value, token ->
            val result = value as JSONObject
            val size = result.getInt("size")
            val original = checkNotNull(source)
            val sourceSize = result.getLong("sourceSize")
            require(sourceSize == original.length() && sourceSize > 0 && size in 0..OfficeContract.MAX_PDF_REVISION &&
                sourceSize + size <= OfficeContract.MAX_PDF_DOCUMENT)
            output.outputStream().buffered(64 * 1024).use { stream ->
                original.inputStream().use { input ->
                    val buffer = ByteArray(128 * 1024)
                    var remaining = sourceSize
                    while (remaining > 0) {
                        if (Thread.currentThread().isInterrupted) throw InterruptedException()
                        val read = input.read(buffer, 0, minOf(remaining, buffer.size.toLong()).toInt())
                        if (read <= 0) throw IOException("Incomplete source PDF")
                        stream.write(buffer, 0, read)
                        remaining -= read
                    }
                }
                var offset = 0
                while (offset < size) {
                    val length = minOf(OfficeContract.CHUNK, size - offset)
                    val base64 = evaluate("takeBytes($token,$offset,$length)") as? String
                        ?: throw IOException("Incomplete PDF copy")
                    val chunk = Base64.decode(base64, Base64.NO_WRAP)
                    if (chunk.size != length) throw IOException("Incomplete PDF copy")
                    stream.write(chunk)
                    offset += length
                }
            }
            result.getInt("annotations")
        }
    }

    private fun transfer(stream: InputStream, length: Long, maximum: Int) {
        require(length in 1..maximum.toLong())
        check(evaluate("begin($length)") == true)
        val bytes = ByteArray(minOf(length.toInt(), OfficeContract.CHUNK))
        var remaining = length.toInt()
        while (remaining > 0) {
            val size = stream.read(bytes, 0, minOf(remaining, bytes.size))
            if (size <= 0) throw IOException("Incomplete local PDF data")
            val chunk = Base64.encodeToString(bytes, 0, size, Base64.NO_WRAP)
            check(evaluate("append(${JSONObject.quote(chunk)})") == true)
            remaining -= size
        }
        if (stream.read() >= 0) throw IOException("PDF length changed")
    }

    private fun evaluate(command: String): Any = renderer.evaluate("window.pdfReader.$command")

    private fun <T> withResult(command: String, argument: String, consume: (Any, Long) -> T): T {
        val safeArgument = argument.replace("\u2028", "\\u2028").replace("\u2029", "\\u2029")
        val token = (evaluate("start(${JSONObject.quote(command)},${JSONObject.quote(id)},$safeArgument)") as? Number)?.toLong()
            ?: throw IOException("PDF operation was not submitted")
        try {
            val deadline = SystemClock.elapsedRealtime() + 180_000L
            while (SystemClock.elapsedRealtime() < deadline) {
                when (evaluate("status($token)")) {
                    "ok" -> {
                        val result = StringBuilder()
                        while (true) {
                            val chunk = evaluate("take($token,${result.length},${OfficeContract.CHUNK})") as? String
                                ?: throw IOException("Incomplete PDF result")
                            if (result.length + chunk.length > MAX_INK_BYTES) throw IOException("PDF result too large")
                            result.append(chunk)
                            if (chunk.length < OfficeContract.CHUNK) break
                        }
                        return consume(JSONTokener(result.toString()).nextValue() ?: JSONObject.NULL, token)
                    }
                    "pending" -> Thread.sleep(35)
                    else -> throw IOException("PDF rendering failed")
                }
            }
            throw TimeoutException("PDF renderer timed out")
        } finally {
            if (!renderer.isClosed() && !Thread.currentThread().isInterrupted) {
                runCatching { evaluate("clear($token)") }
            }
        }
    }

    override fun close() {
        source = null
        renderer.close()
    }

    companion object {
        const val MAX_INK_BYTES = 8 * 1024 * 1024
    }
}
