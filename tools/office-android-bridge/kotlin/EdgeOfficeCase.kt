package hehs.inkcanvas.qiqi

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Rect
import hehs.inkcanvas.qiqi.OfficeDeviceMetrics.EDGE
import hehs.inkcanvas.qiqi.board.InkStyle
import hehs.inkcanvas.qiqi.board.InkTaper
import hehs.inkcanvas.qiqi.board.Sample
import hehs.inkcanvas.qiqi.board.Stroke
import hehs.inkcanvas.qiqi.board.Vec
import hehs.inkcanvas.qiqi.features.OfficeBridge
import hehs.inkcanvas.qiqi.features.OfficeRoute
import hehs.inkcanvas.qiqi.features.OfficeSession
import hehs.inkcanvas.qiqi.features.writePdf
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.io.IOException
import java.util.zip.ZipFile
import kotlin.math.abs

/** Use the same image/text scoring code as OfficeDeviceCase. PDF rendering is verified by PyMuPDF. */
internal class EdgeOfficeCase(
    private val inputs: ZipFile, private val output: File, private val bridge: OfficeBridge
) {
    private val session = OfficeSession(bridge)

    private fun bytes(name: String) = inputs.getInputStream(inputs.getEntry(name)).use { it.readBytes() }

    private fun measure(data: ByteArray): OfficeDeviceMetrics.Frame {
        val bitmap = checkNotNull(BitmapFactory.decodeByteArray(data, 0, data.size))
        val reduced = Bitmap.createBitmap(EDGE, EDGE, Bitmap.Config.ARGB_8888)
        try {
            val canvas = Canvas(reduced)
            canvas.drawColor(Color.WHITE)
            canvas.drawBitmap(bitmap, null, Rect(0, 0, EDGE, EDGE), Paint(Paint.FILTER_BITMAP_FLAG))
            val pixels = IntArray(EDGE * EDGE)
            reduced.getPixels(pixels, 0, EDGE, 0, 0, EDGE, EDGE)
            return OfficeDeviceMetrics.frame(bitmap.width, bitmap.height, pixels)
        } finally {
            reduced.recycle()
            bitmap.recycle()
        }
    }

    fun verify(source: JSONObject, row: JSONObject) {
        val name = source.getString("name")
        require(name.matches(Regex("(?:word-[a-z]+[.]docx?|slides-[a-z]+[.](?:ppt|pps)x?)")))
        val format = checkNotNull(OfficeRoute.format(name, null))
        val token = source.getString("token")
        val pages = source.getJSONArray("pages")
        row.put("stage", "open")
        bridge.send(bytes(name))
        val first = session.open(format)
        check(first.index == 0 && first.count == pages.length())
        val hits = mutableListOf<Int>()
        val scores = JSONArray()
        row.put("pages", scores)
        for (index in 0 until first.count) {
            row.put("stage", "page $index")
            val expected = pages.getJSONObject(index)
            check(expected.getString("image") == "$name-$index.png")
            val reference = measure(bytes(expected.getString("image")))
            val initial = if (index == 0) first else session.page(index)
            val frame = if (initial.page.steps > 0) session.page(index, Int.MAX_VALUE) else initial
            val jpeg = frame.page.jpeg
            if (initial.page.steps > 0) check(!jpeg.contentEquals(initial.page.jpeg))
            val actual = measure(jpeg)
            val text = session.text(index)
            if (text.contains(token, ignoreCase = true)) hits.add(index)
            val score = OfficeDeviceMetrics.compare(reference, actual, expected.getString("text"), text,
                expected.getDouble("aspect"))
            val digest = jpeg.sha256()
            val thumb = measure(session.thumbnail(index, 256).page.jpeg)
            check(thumb.printed > 0 && maxOf(thumb.width, thumb.height) in 1..256)
            scores.put(JSONObject().put("width", actual.width).put("height", actual.height)
                .put("textRecall", score.textRecall).put("aspectError", score.aspectError)
                .put("layout", score.layout).put("printed", score.printed).put("colorOverlap", score.colorOverlap)
                .put("passed", score.passed).put("jpegSha256", digest).put("steps", initial.page.steps)
                .put("thumbnailEdge", maxOf(thumb.width, thumb.height)))
        }
        row.put("stage", "search")
        val matches = session.search(token) {}
        check(hits.isNotEmpty() && matches.map { it.page } == hits)
        check(matches.all { it.excerpt.contains(token, ignoreCase = true) })
        row.put("searchHits", hits.size)
        if (first.count > 1) check(session.page(0).index == 0 && token in session.text(0))

        row.put("stage", "pdf-write")
        val ink = (0 until first.count).associateWith { sample(it) }
        val file = File(output, "$name.pdf")
        file.outputStream().buffered().use {
            session.writePdf(it, PageInkSnapshot(ink.mapValues { listOf(it.value) })) {}
        }
        row.put("stage", "pdf-reopen")
        bridge.send(file)
        val reopened = PdfEdits.read(bridge, normalized = true)
        check(!reopened.hasLegacy && reopened.indices.size == ink.size && reopened.strokes.keys == ink.keys)
        for ((page, stroke) in ink) compare(stroke, reopened.strokes.getValue(page).single())
        row.put("inkPages", reopened.strokes.size)
        row.put("stage", "pdf-strip")
        reopened.writeBackground(bridge, File(output, "$name.clean.pdf"))
        if (name.startsWith("word-mixed.") || name.startsWith("slides-multipage.")) {
            row.put("stage", "recovery")
            recover(format, first.count, token)
            row.put("recovered", true)
            if (format.startsWith("doc")) {
                row.put("stage", "edit")
                edit()
                row.put("edited", true)
            }
        }
        row.put("stage", "complete")
    }

    private fun recover(kind: String, count: Int, token: String) {
        fun fails(block: () -> Unit) = check(runCatching(block).exceptionOrNull() is IOException)
        fails { bridge.transfer(byteArrayOf(1, 2).inputStream(), 3) }
        fails { session.open(kind) }
        bridge.send(byteArrayOf(0x50, 0x4b, 3, 4))
        fails { session.open(kind) }
        fails { bridge.request("textPage", 0, maxChars = 1) }
        check(session.pageCount == count && session.page(0).count == count && token in session.text(0))
        check(session.search(token) {}.first().page == 0)
    }

    private fun edit() {
        val mark = "本地批注 \\ \"office\" <&> 📝"
        check(session.paragraphs(0).rows.isNotEmpty())
        session.replaceParagraph(0, mark, 0)
        check(session.paragraphs(0).rows.first() == mark)
        bridge.send(session.wordFile())
        session.open("docx")
        check(session.paragraphs(0).rows.first() == mark && session.search("本地批注") {}.isNotEmpty())
    }

    private fun sample(page: Int): Stroke {
        val y = 74f + 9f * page
        return Stroke(listOf(
            Sample(Vec(160f, y), .4f, 6f, 0L, 9f, -7f, true),
            Sample(Vec(216f, y + 8f), .8f, 6f, 9L, 12f, 5f, true),
            Sample(Vec(371f, y), .6f, 6f, 21L, 8f, 3f, true)
        ), InkStyle(0xffb32154.toInt(), 6f, InkTaper.NONE), layer = 1 + page % 3, order = page.toLong())
    }

    private fun compare(expected: Stroke, actual: Stroke) {
        check(actual.id == expected.id && actual.order == expected.order && actual.layer == expected.layer)
        check(actual.style.color == expected.style.color && actual.samples.size == expected.samples.size)
        check(abs(actual.style.width - expected.style.width) < .02f)
        for ((a, b) in expected.samples.zip(actual.samples)) {
            check(a.pos.distance(b.pos) < .2f && abs(a.pressure - b.pressure) < .001f && b.hasPressure)
            check(a.time == b.time && abs(a.tiltX - b.tiltX) < .01f && abs(a.tiltY - b.tiltY) < .01f)
        }
    }
}
