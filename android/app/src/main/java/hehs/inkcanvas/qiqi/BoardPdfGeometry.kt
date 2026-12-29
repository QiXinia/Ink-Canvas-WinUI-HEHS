package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.board.Affine
import hehs.inkcanvas.qiqi.board.Box
import kotlin.math.max

internal data class PdfPointSize(val width: Float, val height: Float) {
    init {
        require(width in 1f..14_400f && height in 1f..14_400f)
    }

    val widthText get() = width.toString().removeSuffix(".0")
    val heightText get() = height.toString().removeSuffix(".0")
}

/** The whiteboard has a physical size in DIPs. The JPEG is sampled separately for display. */
internal class BoardPdfGeometry(frame: Box) {
    val paper: PdfPointSize
    val image: RasterSize
    val toInk: Affine
    val toRaster: Affine

    init {
        require(frame.width.isFinite() && frame.height.isFinite() && frame.width > 0f && frame.height > 0f)
        val pointsPerDip = minOf(.75, 14_400.0 / max(frame.width, frame.height))
        paper = PdfPointSize((frame.width * pointsPerDip).coerceIn(1.0, 14_400.0).toFloat(),
            (frame.height * pointsPerDip).coerceIn(1.0, 14_400.0).toFloat())
        image = rasterSize(paper.width / paper.height, 2048)

        // Leave any padding required by the PDF minimum page size after the content.
        // Map both the bitmap and the stamp through the same point space.
        val inkScale = (pointsPerDip / .75).toFloat()
        toInk = Affine(a = inkScale, d = inkScale, x = -frame.left * inkScale, y = -frame.top * inkScale)
        toRaster = toInk.then(Affine(a = image.width * .75f / paper.width, d = image.height * .75f / paper.height))
    }
}
