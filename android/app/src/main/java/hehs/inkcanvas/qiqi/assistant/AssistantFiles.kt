package hehs.inkcanvas.qiqi.assistant

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Rect
import android.net.Uri
import android.os.Build
import hehs.inkcanvas.qiqi.FeatureHost
import hehs.inkcanvas.qiqi.MediaLimitException
import hehs.inkcanvas.qiqi.board.BoardSnapshot
import hehs.inkcanvas.qiqi.features.OfficeRoute
import hehs.inkcanvas.qiqi.features.RendererConnection
import hehs.inkcanvas.qiqi.features.fileName
import hehs.inkcanvas.qiqi.readPdf
import hehs.inkcanvas.qiqi.readPhoto
import hehs.inkcanvas.qiqi.renderPaper
import hehs.inkcanvas.qiqi.stageFile
import java.io.ByteArrayOutputStream
import java.io.File
import java.util.Base64
import java.util.Locale
import kotlin.math.max
import kotlin.math.roundToInt

/** Local preparation only. Sending is a separate, explicit operation from the conversation screen. */
internal object AssistantFiles {
    private const val MAX_MATERIAL = 20 * 1024 * 1024
    private const val EDGE = 1600
    private const val SHEET = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
    private val textTypes = setOf("txt", "md", "tsv", "csv", "json", "xml", "html", "htm", "log", "cs", "py",
        "js", "ts", "yaml", "yml", "tex")
    private val images = setOf("jpg", "jpeg", "png", "webp", "heic", "heif", "bmp", "gif")
    val mimeTypes = OfficeRoute.mimeTypes + listOf(SHEET, "image/*", "application/pdf", "text/*",
        "application/json", "application/xml")

    fun text(bytes: ByteArray): String {
        require(bytes.size <= 128 * 1024)
        val text = bytes.decodeToString(throwOnInvalidSequence = true).removePrefix("\uFEFF")
        require(text.isNotBlank() && text.length <= 100_000 && '\u0000' !in text)
        return text
    }

    fun open(host: FeatureHost, uri: Uri, renderer: () -> RendererConnection): Attachment {
        val name = host.fileName(uri).ifBlank { "Document" }
        val suffix = name.substringAfterLast('.', "").lowercase(Locale.ROOT)
        val mime = host.activity.contentResolver.getType(uri)?.substringBefore(';')?.lowercase(Locale.ROOT)
        val office = if (suffix == "xlsx" || mime == SHEET) "xlsx" else OfficeRoute.format(name, mime)
        val file = stageFile(host.activity, uri, MAX_MATERIAL)
        try {
            return when {
                office != null -> renderer().use { channel ->
                    channel.send(file)
                    val body = channel.request("attachmentText", office, maxChars = 640_000) as String
                    Attachment(name, body)
                }
                suffix == "pdf" || mime == "application/pdf" -> pdf(host, name, file)
                suffix in images || mime?.startsWith("image/") == true -> photo(name, file)
                suffix in textTypes || mime?.startsWith("text/") == true -> {
                    if (file.length() > 128 * 1024) throw MediaLimitException()
                    Attachment(name, text(file.readBytes()))
                }
                else -> throw IllegalArgumentException()
            }
        } finally { file.delete() }
    }

    private fun pdf(host: FeatureHost, name: String, file: File): Attachment = file.readPdf { pdf ->
        require(pdf.pageCount in 1..500)
        val content = StringBuilder()
        if (Build.VERSION.SDK_INT >= 35) {
            for (i in 0 until pdf.pageCount) {
                if (Thread.currentThread().isInterrupted) throw InterruptedException()
                pdf.openPage(i).use { page ->
                    var title = false
                    for (part in page.textContents) {
                        if (part.text.isBlank()) continue
                        if (!title) {
                            content.appendLine(host.str("modules.pdf.view.pageLabel", i + 1))
                            title = true
                        }
                        if (content.length + part.text.length + 1 > 100_000) throw MediaLimitException()
                        content.appendLine(part.text)
                    }
                }
            }
        }
        if (content.isNotBlank()) return@readPdf Attachment(name, content.toString().trimEnd())
        // Scans and older PDF renderers expose only pixels. Say exactly which page goes into the message.
        val label = host.str("modules.pdf.view.pageLabel", 1) + " / " + pdf.pageCount
        val bitmap = pdf.openPage(0).use { it.renderPaper(EDGE) }
        jpeg((label + " · " + name).take(256), bitmap)
    }

    fun photo(name: String, input: File): Attachment {
        require(input.length() in 1L..MAX_MATERIAL.toLong())
        val normalized = readPhoto(input)
        return jpeg(name, checkNotNull(BitmapFactory.decodeByteArray(normalized, 0, normalized.size)))
    }

    fun board(snapshot: BoardSnapshot, title: String): Attachment {
        val ratio = snapshot.pageRatio(snapshot.pageIndex).coerceIn(0.05f, 20f)
        val width = if (ratio >= 1) EDGE else (EDGE * ratio).roundToInt()
        val height = if (ratio >= 1) (EDGE / ratio).roundToInt() else EDGE
        return jpeg(title, snapshot.exportPageBitmap(snapshot.pageIndex, width, height))
    }

    fun preview(file: Attachment): Bitmap {
        val bytes = Base64.getDecoder().decode(file.image)
        require(bytes.size in 1..2 * 1024 * 1024)
        val info = BitmapFactory.Options().apply { inJustDecodeBounds = true }
        BitmapFactory.decodeByteArray(bytes, 0, bytes.size, info)
        require(info.outWidth in 1..EDGE && info.outHeight in 1..EDGE)
        return checkNotNull(BitmapFactory.decodeByteArray(bytes, 0, bytes.size))
    }

    private fun thumbnail(bytes: ByteArray, edge: Int): ByteArray {
        val options = BitmapFactory.Options().apply {
            inSampleSize = 1
            while (edge > 192 * inSampleSize) inSampleSize *= 2
        }
        val image = checkNotNull(BitmapFactory.decodeByteArray(bytes, 0, bytes.size, options))
        return try {
            ByteArrayOutputStream().also { check(image.compress(Bitmap.CompressFormat.JPEG, 86, it)) }.toByteArray()
        } finally { image.recycle() }
    }

    /** Always re-encode to avoid transmitting camera metadata and to flatten transparency on white paper. */
    private fun jpeg(name: String, source: Bitmap): Attachment {
        try {
            val scale = minOf(1f, EDGE.toFloat() / max(source.width, source.height))
            val width = (source.width * scale).roundToInt().coerceAtLeast(1)
            val height = (source.height * scale).roundToInt().coerceAtLeast(1)
            val bitmap = Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888)
            try {
                val canvas = Canvas(bitmap)
                canvas.drawColor(Color.WHITE)
                canvas.drawBitmap(source, null, Rect(0, 0, width, height), Paint(Paint.FILTER_BITMAP_FLAG))
                val output = ByteArrayOutputStream()
                check(bitmap.compress(Bitmap.CompressFormat.JPEG, 82, output))
                if (output.size() !in 1..2 * 1024 * 1024) throw MediaLimitException()
                val bytes = output.toByteArray()
                return Attachment(name, image = Base64.getEncoder().encodeToString(bytes),
                    thumbnail = thumbnail(bytes, max(width, height)))
            } finally { bitmap.recycle() }
        } finally { source.recycle() }
    }

    fun slides(renderer: RendererConnection, text: String): ByteArray {
        require(text.isNotBlank() && text.length <= 24_000)
        val file = renderer.request("createSlides", text, maxChars = 12 * 1024 * 1024) as String
        return Base64.getDecoder().decode(file).also {
            require(it.size > 4 && it[0] == 80.toByte() && it[1] == 75.toByte())
        }
    }
}
