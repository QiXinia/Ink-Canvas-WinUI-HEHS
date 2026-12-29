package hehs.inkcanvas.qiqi

import android.graphics.Path
import hehs.inkcanvas.qiqi.board.InkPainter
import hehs.inkcanvas.qiqi.board.Stroke
import hehs.inkcanvas.qiqi.board.WashGeometry
import java.io.ByteArrayOutputStream
import java.io.Writer
import java.util.zip.DeflaterOutputStream
import kotlin.math.abs
import kotlin.math.roundToLong

internal data class InkStamp(
    val packet: PdfPayload,
    val compressedAppearance: ByteArray,
    val alphas: Set<Int>
)

internal fun pdfNumber(value: Float): String {
    require(value.isFinite() && abs(value) < 100_000_000f)
    val millesimal = (value.toDouble() * 1000).roundToLong()
    val absolute = abs(millesimal)
    val fraction = absolute % 1000
    val integral = (if (millesimal < 0) "-" else "") + (absolute / 1000).toString()
    return if (fraction == 0L) integral else integral + "." + fraction.toString().padStart(3, '0').trimEnd('0')
}

/**
 * Build a PDF Stamp from the same filled paths used on the canvas. A single fill per layer keeps
 * marker overlaps translucent and preserves Ink Wash grain without rasterizing editable ink.
 */
internal fun inkStamp(strokes: List<Stroke>, paper: RasterSize): InkStamp =
    inkStamp(strokes, paper.width.toFloat(), paper.height.toFloat())

internal fun inkStamp(strokes: List<Stroke>, paper: PdfPointSize): InkStamp =
    inkStamp(strokes, paper.width, paper.height, paper.heightText)

internal fun inkStamp(strokes: List<Stroke>, width: Float, height: Float): InkStamp =
    inkStamp(strokes, width, height, pdfNumber(height))

private fun inkStamp(strokes: List<Stroke>, width: Float, height: Float, heightText: String): InkStamp {
    require(width > 0f && height > 0f && width.isFinite() && height.isFinite())
    val packet = PdfInkBinary.encode(strokes)
    val painter = InkPainter()
    val compressed = ByteArrayOutputStream()
    val alphas = sortedSetOf<Int>()
    DeflaterOutputStream(compressed).writer(Charsets.US_ASCII).buffered(32 * 1024).use { out ->
        // Persisted stroke data uses DIPs with a top-left origin. The page uses 72 points/inch.
        out.write("q 0.75 0 0 -0.75 0 $heightText cm\n")
        for (stroke in strokes) {
            if (Thread.currentThread().isInterrupted) throw InterruptedException()
            val paths = painter.build(stroke)
            val color = stroke.style.displayColor
            val red = pdfNumber(((color ushr 16) and 255) / 255f)
            val green = pdfNumber(((color ushr 8) and 255) / 255f)
            val blue = pdfNumber((color and 255) / 255f)
            val wash = paths.size > 1
            val holes = if (wash && !paths[4].isEmpty) paths[4].approximate(.15f) else null
            val layers = if (wash) WashGeometry.OPACITY else intArrayOf(255)
            out.write("$red $green $blue rg\n")
            for (index in layers.indices) {
                val path = paths[index]
                val alpha = (color ushr 24) * layers[index] / 255
                if (path.isEmpty || alpha == 0) continue
                alphas.add(alpha)
                out.write("q /GS$alpha gs\n")
                if (holes != null && index != 1) {
                    out.write("0 0 ${pdfNumber(width * 4f / 3f)} ${pdfNumber(height * 4f / 3f)} re\n")
                    out.path(holes)
                    out.write("W* n\n")
                }
                out.path(path.approximate(.15f))
                out.write(if (path.fillType == Path.FillType.EVEN_ODD) "f* Q\n" else "f Q\n")
            }
            if (compressed.size() > 32 * 1024 * 1024) throw MediaLimitException()
        }
        out.write("Q\n")
    }
    return InkStamp(packet, compressed.toByteArray(), alphas)
}

/** Path.approximate reports the same cumulative fraction on both sides of a moveTo. */
private fun Writer.path(values: FloatArray) {
    var previous = -1f
    var start = true
    var i = 0
    while (i + 2 < values.size) {
        val fraction = values[i]
        val move = start || previous == fraction
        if (move && !start) write("h\n")
        write(pdfNumber(values[i + 1]))
        write(" ")
        write(pdfNumber(values[i + 2]))
        write(if (move) " m\n" else " l\n")
        previous = fraction
        start = false
        i += 3
    }
    if (!start) write("h\n")
}
