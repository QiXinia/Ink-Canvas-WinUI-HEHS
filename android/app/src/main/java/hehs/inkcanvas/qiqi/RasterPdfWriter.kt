package hehs.inkcanvas.qiqi

import java.io.ByteArrayOutputStream
import java.io.OutputStream
import java.util.UUID
import java.util.zip.DeflaterOutputStream

/**
 * Streams one JPEG page at a time. The xref holds byte offsets only so exporting a long
 * classroom deck doesn't retain every rendered bitmap until the last page is finished.
 */
internal class RasterPdfWriter(private val output: OutputStream, private val pageCount: Int) {
    private val offsets: MutableList<Long>
    private var position = 0L
    private var written = 0
    private var finished = false

    init {
        require(pageCount in 1..9999)
        offsets = MutableList(3 + 3 * pageCount) { 0L }
        raw("%PDF-1.4\n%âãÏÓ\n")
        obj(1, "<< /Type /Catalog /Pages 2 0 R >>")
        val kids = (0 until pageCount).joinToString(" ") { "${3 + it * 3} 0 R" }
        obj(2, "<< /Type /Pages /Kids [$kids] /Count $pageCount >>")
    }

    fun addPage(image: RasterSize, jpeg: ByteArray, stamp: InkStamp? = null,
                paper: PdfPointSize? = null) {
        check(!finished && written < pageCount)
        require(jpeg.isNotEmpty())
        val id = 3 + written * 3
        val dimensions = paper ?: rasterSize(image.width.toFloat() / image.height, 792)
            .let { PdfPointSize(it.width.toFloat(), it.height.toFloat()) }
        val width = dimensions.widthText
        val height = dimensions.heightText
        val size = "$width $height"
        val annotation = if (stamp == null) "" else "/Annots [${addStamp(stamp, size)} 0 R] "
        obj(id, "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 $size] $annotation" +
            "/Resources << /XObject << /Img ${id + 2} 0 R >> >> /Contents ${id + 1} 0 R >>")
        val commands = "q $width 0 0 $height 0 0 cm /Img Do Q\n"
        obj(id + 1, "<< /Length ${commands.length} >>\nstream\n${commands}endstream")
        offsets[id + 2] = position
        raw("${id + 2} 0 obj\n<< /Type /XObject /Subtype /Image /Width ${image.width} " +
            "/Height ${image.height} /ColorSpace /DeviceRGB /BitsPerComponent 8 " +
            "/Filter /DCTDecode /Length ${jpeg.size} >>\nstream\n")
        output.write(jpeg)
        position += jpeg.size
        raw("\nendstream\nendobj\n")
        written++
    }

    private fun addStamp(stamp: InkStamp, size: String): Int {
        val packet = stamp.packet
        val data = stream(deflate(packet.data))
        // The Windows reader consumes the layer stream bytes directly, without an inflater.
        val layers = if (packet.layers.any { it.toInt() != 0 })
            "/InkCanvasLayers ${stream(packet.layers, flate = false)} 0 R " else ""
        val contours = if (packet.contours.isNotEmpty())
            "/InkCanvasContours ${stream(deflate(packet.contours))} 0 R " else ""
        val states = stamp.alphas.joinToString(" ") { alpha ->
            val value = pdfNumber(alpha / 255f)
            "/GS$alpha << /Type /ExtGState /ca $value /CA $value >>"
        }
        val appearance = stream(stamp.compressedAppearance,
            "/Type /XObject /Subtype /Form /FormType 1 /BBox [0 0 $size] " +
                "/Resources << /ExtGState << $states >> >>")
        val annotation = reserve()
        obj(annotation, "<< /Type /Annot /Subtype /Stamp /F 4 /Rect [0 0 $size] " +
            "/Contents (Ink Canvas editable ink) /NM (InkCanvas-${UUID.randomUUID()}) " +
            "/InkCanvasVersion 1 /InkCanvasData $data 0 R $layers$contours/AP << /N $appearance 0 R >> >>")
        return annotation
    }

    private fun reserve(): Int {
        offsets.add(0)
        return offsets.lastIndex
    }

    private fun stream(bytes: ByteArray, attributes: String = "", flate: Boolean = true): Int {
        val id = reserve()
        offsets[id] = position
        val filter = if (flate) "/Filter /FlateDecode " else ""
        raw("$id 0 obj\n<< $attributes ${filter}/Length ${bytes.size} >>\nstream\n")
        output.write(bytes)
        position += bytes.size
        raw("\nendstream\nendobj\n")
        return id
    }

    private fun deflate(data: ByteArray): ByteArray {
        val packed = ByteArrayOutputStream()
        DeflaterOutputStream(packed).use { it.write(data) }
        return packed.toByteArray()
    }

    fun finish() {
        check(!finished && written == pageCount)
        val xref = position
        raw("xref\n0 ${offsets.size}\n0000000000 65535 f \n")
        for (index in 1 until offsets.size) {
            raw(offsets[index].toString().padStart(10, '0') + " 00000 n \n")
        }
        raw("trailer\n<< /Size ${offsets.size} /Root 1 0 R >>\nstartxref\n$xref\n%%EOF\n")
        output.flush()
        finished = true
    }

    private fun obj(id: Int, content: String) {
        offsets[id] = position
        raw("$id 0 obj\n$content\nendobj\n")
    }

    private fun raw(text: String) {
        val bytes = text.toByteArray(Charsets.ISO_8859_1)
        output.write(bytes)
        position += bytes.size
    }
}
