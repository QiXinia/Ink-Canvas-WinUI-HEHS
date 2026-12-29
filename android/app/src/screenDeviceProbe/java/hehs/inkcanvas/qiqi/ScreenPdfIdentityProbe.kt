package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.board.EraserSweep
import hehs.inkcanvas.qiqi.board.Stroke
import hehs.inkcanvas.qiqi.features.OfficeBridge
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import kotlin.math.abs

/** Exercise the packaged WebView PDF importer and the reader's editable export on a synthetic legacy PDF. */
internal fun ScreenProbeActivity.provePdfStrokeIdentities() {
    val bridge = OfficeBridge(this)
    task("dialogs.toast.saveFailed", {
        bridge.use { renderer ->
            val source = File(filesDir, "qa-legacy-id-collision.pdf")
            fun inspect(file: File): PdfEdits {
                renderer.send(file)
                return PdfEdits.read(renderer, normalized = true)
            }
            val read = inspect(source)
            val original = read.strokes.getValue(0)
            check(original.size == 2 && original.map(Stroke::id).toSet().size == 2)
            check(read.formerStrokes.getValue(0).single() == original.last())
            check(inspect(source).strokes == read.strokes)
            val background = File.createTempFile("qa-stripped-", ".pdf", cacheDir)
            try {
                read.writeBackground(renderer, background)
                val repaired = File(filesDir, "qa-legacy-id-repaired.pdf")
                PageInkSnapshot(read.strokes).writePdfCopy(renderer, background, repaired, { _, _ -> })
                val reopened = inspect(repaired).strokes.getValue(0)
                check(reopened.map(Stroke::id) == original.map(Stroke::id))
                for ((before, after) in original.zip(reopened)) {
                    check(before.layer == after.layer && before.samples.size == after.samples.size)
                    for ((a, b) in before.samples.zip(after.samples)) {
                        check(a.pressure == b.pressure && abs(a.width - b.width) < .001f && a.pos.distance(b.pos) < .001f)
                    }
                }
                val first = reopened.first().samples
                val center = (first.first().pos + first.last().pos) * .5f
                val kept = checkNotNull(EraserSweep(center, center, 14f).erasePage(reopened, whole = true))
                check(kept == listOf(reopened.last()))
                val erased = File(filesDir, "qa-legacy-id-erased.pdf")
                PageInkSnapshot(mapOf(0 to kept)).writePdfCopy(renderer, background, erased, { _, _ -> })
                val surviving = inspect(erased).strokes.getValue(0).single()
                check(surviving.id == kept.single().id && surviving.layer == 1)
                JSONObject().put("recovered", JSONArray(original.map(Stroke::id)))
                    .put("oldWinner", read.formerStrokes.getValue(0).single().id)
                    .put("afterErase", surviving.id).put("samples", surviving.samples.size)
            } finally { background.delete() }
        }
    }) { report -> File(filesDir, "pdf-identity-proof.json").writeText(report.toString()) }
}
