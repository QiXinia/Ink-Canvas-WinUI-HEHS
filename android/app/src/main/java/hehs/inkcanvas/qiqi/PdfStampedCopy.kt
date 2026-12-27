package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.features.OfficeContract
import hehs.inkcanvas.qiqi.features.RendererConnection
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.util.Base64

/** The renderer owns the PDF objects. Only fixed, binary stroke and form-appearance fields cross the bridge. */
internal fun PageInkSnapshot.writeStampData(geometry: JSONArray, target: File, progress: (Int, Int) -> Unit) {
    val indices = pages.sorted()
    require(geometry.length() == indices.size)
    val encoder = Base64.getEncoder()
    target.outputStream().buffered(64 * 1024).use { output ->
        output.write('['.code)
        var remaining = OfficeContract.MAX_DOCUMENT - 2
        for ((number, index) in indices.withIndex()) {
            if (Thread.currentThread().isInterrupted) throw InterruptedException()
            val page = geometry.getJSONObject(number)
            require(page.getInt("page") == index)
            val width = page.getDouble("width").toFloat()
            val height = page.getDouble("height").toFloat()
            require(width in 1f..1_000_000f && height in 1f..1_000_000f)
            val stamp = inkStamp(strokes(index, width * 4f / 3f), width, height)
            val payload = stamp.packet
            val count = stamp.compressedAppearance.size.toLong() + payload.data.size +
                payload.layers.size + payload.contours.size
            if (count * 4 / 3 > remaining) throw MediaLimitException()
            val row = JSONObject()
                .put("page", index)
                .put("data", encoder.encodeToString(payload.data))
                .put("layers", encoder.encodeToString(payload.layers))
                .put("contours", encoder.encodeToString(payload.contours))
                .put("appearance", encoder.encodeToString(stamp.compressedAppearance))
                .put("alphas", JSONArray(stamp.alphas))
                .toString().toByteArray(Charsets.UTF_8)
            remaining -= row.size + if (number > 0) 1 else 0
            if (remaining < 0) throw MediaLimitException()
            if (number > 0) output.write(','.code)
            output.write(row)
            progress(number + 1, indices.size)
        }
        output.write(']'.code)
    }
}

/** Validate the geometry returned by the renderer before re-keying source-page ink. */
internal fun PdfArrangement.organizedInk(ink: PageInkSnapshot, geometry: JSONArray): PageInkSnapshot {
    val targets = pages.indices.filter { pages[it].source in ink.pages }
    require(geometry.length() == targets.size)
    val strokes = targets.mapIndexed { row, output ->
        val size = geometry.getJSONObject(row)
        require(size.getInt("page") == output)
        val width = size.getDouble("width").toFloat()
        val height = size.getDouble("height").toFloat()
        require(width in 1f..1_000_000f && height in 1f..1_000_000f)
        output to pages[output].strokes(ink, INK_PAGE_WIDTH, INK_PAGE_WIDTH * height / width)
    }
    return PageInkSnapshot(strokes.toMap())
}

/** Stage and validate before prompting for a destination, so a failed conversion creates no user file. */
internal fun PageInkSnapshot.writePdfCopy(
    renderer: RendererConnection, source: File, target: File, progress: (Int, Int) -> Unit,
    arrangement: PdfArrangement? = null
) {
    renderer.send(source)
    val sizes = if (arrangement == null) {
        renderer.request("pdfInk", "prepareStamps", pages.sorted().toIntArray()) as JSONArray
    } else {
        renderer.request("pdfInk", "preparePlan", arrangement.arguments(this)) as JSONArray
    }
    val prepared = arrangement?.organizedInk(this, sizes) ?: this
    val data = File.createTempFile("pdf-stamps-", ".json", target.parentFile)
    try {
        prepared.writeStampData(sizes, data, progress)
        renderer.send(data)
    } finally { data.delete() }
    val encoded = renderer.request("pdfInk", "stamp", maxChars = 64 * 1024 * 1024 + 8) as String
    writePdfFrame(encoded, target, OfficeContract.MAX_DOCUMENT)
}
