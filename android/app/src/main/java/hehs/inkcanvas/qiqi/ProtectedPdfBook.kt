package hehs.inkcanvas.qiqi

import android.app.Activity
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.net.Uri
import android.util.Base64
import hehs.inkcanvas.qiqi.board.BackgroundPages
import hehs.inkcanvas.qiqi.board.InkStyle
import hehs.inkcanvas.qiqi.board.InkTaper
import hehs.inkcanvas.qiqi.board.MAX_ELEMENTS
import hehs.inkcanvas.qiqi.board.MAX_POINTS
import hehs.inkcanvas.qiqi.board.Sample
import hehs.inkcanvas.qiqi.board.Stroke
import hehs.inkcanvas.qiqi.board.Vec
import hehs.inkcanvas.qiqi.features.OfficeContract
import hehs.inkcanvas.qiqi.features.PdfWebBridge
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.io.IOException
import kotlin.math.roundToInt

internal enum class ProtectedPdfOpen { OPENED, PASSWORD, INVALID }

/** The shared renderer edits PDF ink without rewriting the original document data. */
internal class ProtectedPdfBook(
    activity: Activity, private val file: File, override val originalUri: Uri
) : PdfBook {
    private val renderer = PdfWebBridge(activity)
    private var sizes: List<RasterSize> = emptyList()
    override val count get() = sizes.size
    override val hasLegacy = false
    override val supportsText = false
    override val supportsPageImport = false
    override var canAnnotate = false
        private set
    var isEncrypted = false
        private set
    override var initialInk: Map<Int, List<Stroke>> = emptyMap()
        private set

    fun unlock(password: String): ProtectedPdfOpen {
        val result = renderer.open(file, password)
        return when (result.getString("status")) {
            "password" -> ProtectedPdfOpen.PASSWORD
            "opened" -> {
                val pages = result.getJSONArray("sizes")
                require(pages.length() in 1..OfficeContract.MAX_PDF_PAGES)
                sizes = List(pages.length()) { index ->
                    val row = pages.getJSONArray(index)
                    fun dimension(item: Int) = row.getDouble(item).also {
                        require(it.isFinite() && it in 1.0..1_000_000.0)
                    }.roundToInt()
                    RasterSize(dimension(0), dimension(1))
                }
                isEncrypted = result.optBoolean("encrypted")
                canAnnotate = result.optBoolean("canAnnotate")
                ProtectedPdfOpen.OPENED
            }
            else -> ProtectedPdfOpen.INVALID
        }
    }

    override fun open() {
        check(sizes.isNotEmpty())
        if (canAnnotate) {
            initialInk = decodeProtectedInk(renderer.request("readInk") as JSONArray, count)
        }
    }

    override fun pageSize(index: Int): RasterSize = sizes[index]

    override fun render(index: Int, edge: Int): Bitmap {
        require(index in sizes.indices)
        val jpeg = renderer.request("page", index.toString()) as? String
            ?: throw IOException("Missing PDF page")
        val bytes = Base64.decode(jpeg, Base64.NO_WRAP)
        val options = BitmapFactory.Options().apply { inMutable = true }
        val bitmap = BitmapFactory.decodeByteArray(bytes, 0, bytes.size, options)
            ?: throw IOException("Invalid PDF page")
        val longest = maxOf(bitmap.width, bitmap.height)
        if (longest <= edge) return bitmap
        return try {
            val ratio = edge.toFloat() / longest
            val resized = Bitmap.createScaledBitmap(bitmap, (bitmap.width * ratio).roundToInt().coerceAtLeast(1),
                (bitmap.height * ratio).roundToInt().coerceAtLeast(1), true)
            if (resized.isMutable) resized else try {
                checkNotNull(resized.copy(Bitmap.Config.ARGB_8888, true))
            } finally {
                resized.recycle()
            }
        } finally {
            bitmap.recycle()
        }
    }

    override val copyFactory: ((PageInkSnapshot, PdfArrangement?) -> PdfCopy)?
        get() = if (!canAnnotate) null else { snapshot, arrangement ->
            require(arrangement == null)
            PdfCopy { output, progress ->
                progress(0, snapshot.pages.size)
                val records = encodeProtectedInk(snapshot, count)
                renderer.writeInk(records.toString(), output)
                progress(snapshot.pages.size, snapshot.pages.size)
            }
        }

    override fun importPages(pages: List<PdfSlot>, ink: PageInkSnapshot, progress: (Int) -> Unit): BackgroundPages =
        error("Protected pages stay in their PDF")

    override fun search(term: String, progress: (Int) -> Unit): List<PdfMatch> = emptyList()
    override fun pageText(index: Int) = ""
    override fun cancel() = renderer.close()
    override fun close() {
        renderer.close()
        initialInk = emptyMap()
        file.delete()
    }
}

internal fun decodeProtectedInk(rows: JSONArray, count: Int): Map<Int, List<Stroke>> {
    require(rows.length() <= MAX_ELEMENTS)
    val pages = mutableMapOf<Int, MutableList<Stroke>>()
    var points = MAX_POINTS
    for (index in 0 until rows.length()) {
        val row = rows.getJSONObject(index)
        val page = row.getInt("page")
        val color = row.getLong("color")
        val width = row.getDouble("width").toFloat()
        val coords = row.getJSONArray("points")
        require(page in 0 until count && color in 0L..0xffffffffL && width in 0.01f..2000f)
        require(coords.length() >= 2 && coords.length() % 2 == 0 && coords.length() / 2 <= points)
        points -= coords.length() / 2
        val samples = List(coords.length() / 2) { i ->
            val pos = Vec(coords.getDouble(i * 2).toFloat(), coords.getDouble(i * 2 + 1).toFloat())
            require(pos.valid())
            Sample(pos, width = width)
        }
        val style = InkStyle(color = color.toInt(), width = width, taper = InkTaper.NONE)
        pages.getOrPut(page) { mutableListOf() }.add(Stroke(samples, style))
    }
    return pages
}

internal fun encodeProtectedInk(snapshot: PageInkSnapshot, count: Int): JSONArray {
    val records = JSONArray()
    var points = MAX_POINTS
    for (page in snapshot.pages.sorted()) {
        require(page in 0 until count)
        for (stroke in snapshot.strokes(page, INK_PAGE_WIDTH)) {
            require(stroke.samples.isNotEmpty() && records.length() < MAX_ELEMENTS && stroke.samples.size <= points)
            points -= stroke.samples.size
            records.put(JSONObject()
                .put("page", page).put("color", stroke.style.displayColor.toUInt().toLong())
                .put("width", stroke.style.width.toDouble())
                .put("points", JSONArray().apply {
                    for (sample in stroke.samples) {
                        put(sample.pos.x.toDouble())
                        put(sample.pos.y.toDouble())
                    }
                }))
        }
    }
    return records
}
