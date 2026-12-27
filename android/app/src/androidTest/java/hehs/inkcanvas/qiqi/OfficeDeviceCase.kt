package hehs.inkcanvas.qiqi

import android.content.res.AssetManager
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Rect
import hehs.inkcanvas.qiqi.OfficeDeviceMetrics.EDGE
import hehs.inkcanvas.qiqi.OfficeDeviceMetrics.Frame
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
import kotlin.math.abs

/** All work is serial on the instrumentation thread. Only OfficeBridge touches the WebView. */
internal class OfficeDeviceCase(
    private val assets: AssetManager, private val cache: File, private val bridge: OfficeBridge,
    private val report: JSONObject
) {
    private val session = OfficeSession(bridge)

    private fun measure(bitmap: Bitmap): Frame {
        try {
            val reduced = Bitmap.createBitmap(EDGE, EDGE, Bitmap.Config.ARGB_8888)
            try {
                val canvas = Canvas(reduced)
                canvas.drawColor(Color.WHITE)
                canvas.drawBitmap(bitmap, null, Rect(0, 0, EDGE, EDGE), Paint(Paint.FILTER_BITMAP_FLAG))
                val pixels = IntArray(EDGE * EDGE)
                reduced.getPixels(pixels, 0, EDGE, 0, 0, EDGE, EDGE)
                return OfficeDeviceMetrics.frame(bitmap.width, bitmap.height, pixels)
            } finally { reduced.recycle() }
        } finally { bitmap.recycle() }
    }

    private fun jpeg(bytes: ByteArray) = measure(checkNotNull(
        BitmapFactory.decodeByteArray(bytes, 0, bytes.size)
    ))

    private fun reference(name: String) = assets.open("office-device/$name").use {
        measure(checkNotNull(BitmapFactory.decodeStream(it)))
    }

    fun verify(source: JSONObject): Boolean {
        val name = source.getString("name")
        require(name.matches(Regex("(?:word-[a-z]+[.]docx?|slides-[a-z]+[.](?:ppt|pps)x?)")))
        val pages = source.getJSONArray("pages")
        val token = source.getString("token")
        val format = checkNotNull(OfficeRoute.format(name, null))
        report.put("stage", "transfer")
        assets.open("office-device/$name").use { bridge.send(it.readBytes()) }

        report.put("stage", "open")
        val first = session.open(format)
        report.put("received", first.count).put("legacy", format in listOf("doc", "ppt", "pps"))
        check(first.index == 0 && first.count == pages.length())
        val visual = mutableListOf<Frame>()
        val measurements = JSONArray()
        report.put("pages", measurements)
        var found = false
        var accepted = true
        for (index in 0 until first.count) {
            report.put("stage", "page").put("at", index)
            val frame = if (index == 0) first else session.page(index)
            val page = if (frame.page.steps > 0) session.page(index, frame.page.steps) else frame
            val rendered = jpeg(page.page.jpeg)
            val expected = pages.getJSONObject(index)
            val png = "$name-$index.png"
            require(expected.getString("image") == png)
            val benchmark = reference(png)
            report.put("stage", "text")
            val actual = session.text(index)
            found = found || actual.contains(token)
            val result = OfficeDeviceMetrics.compare(benchmark, rendered,
                expected.getString("text"), actual, expected.getDouble("aspect"))
            measurements.put(JSONObject().put("width", rendered.width).put("height", rendered.height)
                .put("textRecall", result.textRecall).put("aspectError", result.aspectError)
                .put("layout", result.layout).put("printed", result.printed).put("colorOverlap", result.colorOverlap)
                .put("referenceColors", benchmark.colors.sum()).put("colors", rendered.colors.sum()))
            visual += rendered
            accepted = accepted && result.passed
        }

        report.put("stage", "search").put("token", found)
        val matches = session.search(token) {}
        report.put("search", matches.isNotEmpty())
        report.put("stage", "thumbnail")
        val thumbnail = jpeg(session.thumbnail(first.count - 1, 256).page.jpeg)
        report.put("thumbnail", thumbnail.printed > 0)
        if (first.count > 1) {
            report.put("stage", "return")
            val home = session.page(0)
            check(home.index == 0 && token in session.text(0))
        }

        val ink = (0 until first.count).associateWith { page -> sample(page) }
        val file = File.createTempFile("office-probe-", ".pdf", cache)
        try {
            report.put("stage", "pdf-write")
            file.outputStream().buffered().use { out ->
                session.writePdf(out, PageInkSnapshot(ink.mapValues { listOf(it.value) })) {}
            }
            report.put("pdfBytes", file.length())
            report.put("stage", "pdf-render")
            file.readPdf { pdf ->
                check(pdf.pageCount == first.count)
                for (index in visual.indices) {
                    val image = pdf.openPage(index).use { measure(it.renderPaper(1024)) }
                    val sourceFrame = visual[index]
                    val agreement = OfficeDeviceMetrics.compare(sourceFrame, image, "", "",
                        sourceFrame.width.toDouble() / sourceFrame.height)
                    measurements.getJSONObject(index).put("pdfLayout", agreement.layout)
                    check(image.printed > 0 && agreement.layout >= .60)
                }
                report.put("pdfPages", pdf.pageCount)
            }
            report.put("stage", "pdf-reopen")
            bridge.send(file)
            val reopened = PdfEdits.read(bridge, normalized = true)
            check(!reopened.hasLegacy && reopened.indices.size == ink.size && reopened.strokes.keys == ink.keys)
            for ((index, stroke) in ink) compare(stroke, reopened.strokes.getValue(index).single())
            report.put("inkPages", reopened.strokes.size)
        } finally { file.delete() }
        report.put("stage", "complete")
        return accepted && found && matches.isNotEmpty() && thumbnail.printed > 0
    }

    /** Three pressure and tilt samples, with different layers on adjacent pages. */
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
