package hehs.inkcanvas.qiqi

import android.content.ContentProvider
import android.content.ContentValues
import android.content.Context
import android.database.Cursor
import android.database.MatrixCursor
import android.net.Uri
import android.os.Handler
import android.os.Looper
import android.os.ParcelFileDescriptor
import android.provider.OpenableColumns
import hehs.inkcanvas.qiqi.board.ENB_MIME
import hehs.inkcanvas.qiqi.board.InkStyle
import hehs.inkcanvas.qiqi.board.InkTaper
import hehs.inkcanvas.qiqi.board.Sample
import hehs.inkcanvas.qiqi.board.Stroke
import hehs.inkcanvas.qiqi.board.Vec
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.io.FileNotFoundException

/** Allows the isolated activity to exercise the real content-URI parser and save path. */
class ScreenEnbProbeProvider : ContentProvider() {
    override fun onCreate() = true
    override fun getType(uri: Uri) = if (file(uri).name == "qa-selection.png") "image/png" else ENB_MIME

    override fun query(uri: Uri, projection: Array<out String>?, selection: String?,
                       selectionArgs: Array<out String>?, sortOrder: String?): Cursor {
        val target = file(uri)
        val columns = projection ?: arrayOf(OpenableColumns.DISPLAY_NAME, OpenableColumns.SIZE)
        return MatrixCursor(columns, 1).apply {
            val row = newRow()
            columns.forEach {
                row.add(when (it) {
                    OpenableColumns.DISPLAY_NAME -> target.name
                    OpenableColumns.SIZE -> target.length()
                    else -> null
                })
            }
        }
    }

    override fun openFile(uri: Uri, mode: String): ParcelFileDescriptor {
        val target = file(uri)
        val access = when {
            mode == "r" -> ParcelFileDescriptor.MODE_READ_ONLY
            target.name in setOf("qa-output.enb", "qa-selection.png") && mode in setOf("w", "wt") ->
                ParcelFileDescriptor.MODE_WRITE_ONLY or ParcelFileDescriptor.MODE_CREATE or ParcelFileDescriptor.MODE_TRUNCATE
            else -> throw FileNotFoundException()
        }
        return ParcelFileDescriptor.open(target, access)
    }

    override fun insert(uri: Uri, values: ContentValues?): Uri? = throw UnsupportedOperationException()
    override fun update(uri: Uri, values: ContentValues?, selection: String?, args: Array<out String>?) =
        throw UnsupportedOperationException()
    override fun delete(uri: Uri, selection: String?, args: Array<out String>?) = throw UnsupportedOperationException()

    private fun file(uri: Uri): File {
        val name = uri.pathSegments.singleOrNull()
        if (name !in setOf("qa-source.enb", "qa-crowd.enb", "qa-output.enb", "qa-selection.png")) throw FileNotFoundException()
        return File(checkNotNull(context).filesDir, checkNotNull(name))
    }

    companion object {
        fun uri(context: Context, name: String): Uri = Uri.Builder().scheme("content")
            .authority(context.packageName + ".enb-qa").appendPath(name).build()
    }
}

internal class ScreenEnbProbe(private val host: ScreenProbeActivity) {
    private val timer = Handler(Looper.getMainLooper())
    private var revision = Long.MIN_VALUE
    private val report = object : Runnable {
        override fun run() {
            if (host.isDestroyed || host.isFinishing) return
            val board = host.board
            if (revision != board.revision) {
                revision = board.revision
                val file = board.snapshot().document
                val results = file.main.pages.map { page ->
                    val strokes = page.elements.filterIsInstance<Stroke>()
                    val slide = page.slide
                    JSONObject().put("viewport", JSONArray(listOf(page.viewport.x, page.viewport.y)))
                        .put("slideSize", slide?.let { JSONArray(listOf(it.size.x, it.size.y)) })
                        .put("strokes", strokes.size).put("points", strokes.sumOf { it.samples.size })
                        .put("images", page.elements.size - strokes.size).put("id", slide?.id)
                }
                val state = JSONObject().put("pages", JSONArray(results)).put("dirty", host.hasUnsavedBoard)
                    .put("revision", revision).put("canUndo", board.canUndo)
                File(host.filesDir, "enb-state.json").writeText(state.toString())
            }
            timer.postDelayed(this, 180L)
        }
    }

    fun start() {
        host.savedOrReplaced()
        val stroke = Stroke(listOf(Sample(Vec(52f, 94f), width = 4f), Sample(Vec(122f, 114f), width = 4f)),
            InkStyle(width = 4f, taper = InkTaper.NONE))
        check(host.board.editor.append(stroke))
        timer.post(report)
    }

    fun close() = timer.removeCallbacks(report)

    fun pick(): Uri {
        val name = when {
            File(host.filesDir, "enb-use-output").exists() -> "qa-output.enb"
            File(host.filesDir, "enb-use-crowd").exists() -> "qa-crowd.enb"
            else -> "qa-source.enb"
        }
        return ScreenEnbProbeProvider.uri(host, name)
    }

    fun output(): Uri = ScreenEnbProbeProvider.uri(host, "qa-output.enb")
}
