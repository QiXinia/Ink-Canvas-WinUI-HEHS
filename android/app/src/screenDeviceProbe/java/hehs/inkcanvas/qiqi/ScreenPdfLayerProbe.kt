package hehs.inkcanvas.qiqi

import android.graphics.BitmapFactory
import android.graphics.Color
import hehs.inkcanvas.qiqi.board.Affine
import hehs.inkcanvas.qiqi.board.BoardSnapshot
import hehs.inkcanvas.qiqi.board.Box
import hehs.inkcanvas.qiqi.board.Vec
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import kotlin.math.roundToInt

/** Runs the real board PDF exporter on a device using a synthetic whiteboard supplied by the test. */
internal fun ScreenProbeActivity.proveEditablePdfLayers() {
    task("dialogs.toast.saveFailed", {
        val source = File(filesDir, "qa-editable-board-source.icink").inputStream().use(BoardSnapshot::load)
        val output = File(filesDir, "qa-editable-board.pdf")
        check(output.outputStream().buffered().use { source.writeDocument(OutputKind.PDF, it) })
        val bytes = output.readBytes()
        val raw = bytes.toString(Charsets.ISO_8859_1)
        val marker = checkNotNull(Regex("/Filter /DCTDecode /Length (\\d+) >>\\nstream\\n").find(raw))
        val bitmap = checkNotNull(BitmapFactory.decodeByteArray(bytes, marker.range.last + 1, marker.groupValues[1].toInt()))
        val geometry = source.document.page.outputFrame(source.document.page.viewport)
        val report = try {
            val fit = Affine.fit(geometry, Box(0f, 0f, bitmap.width.toFloat(), bitmap.height.toFloat()))
            fun pixel(point: Vec): Int = fit(point).let { bitmap.getPixel(it.x.roundToInt(), it.y.roundToInt()) }
            val fixed = pixel(Vec(15f, 74f))
            val foreground = pixel(Vec(131f, 74f))
            val editable = pixel(Vec(-3f, 23f))
            check(Color.blue(fixed) > Color.red(fixed) + 80)
            check(Color.red(foreground) > 225 && Color.green(foreground) > 200 && Color.blue(foreground) < 115)
            check(Color.red(editable) > 245 && Color.green(editable) > 245 && Color.blue(editable) > 245)
            val rasterInk = source.rasterizedPdfInk(0, bitmap.width, bitmap.height)
            check(rasterInk.size == 2)
            JSONObject().put("flattened", JSONArray(rasterInk.sorted())).put("pixels", JSONArray(listOf(fixed, foreground, editable)))
                .put("bytes", bytes.size)
        } finally { bitmap.recycle() }
        source to report
    }) { (source, report) ->
        board.load(source)
        savedOrReplaced()
        File(filesDir, "pdf-layer-proof.json").writeText(report.toString())
    }
}
