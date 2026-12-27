package hehs.inkcanvas.qiqi.plugins

import com.google.zxing.BinaryBitmap
import com.google.zxing.DecodeHintType
import com.google.zxing.RGBLuminanceSource
import com.google.zxing.ReaderException
import com.google.zxing.common.GlobalHistogramBinarizer
import com.google.zxing.common.HybridBinarizer
import com.google.zxing.common.BitMatrix
import com.google.zxing.qrcode.QRCodeReader
import com.google.zxing.qrcode.decoder.Decoder
import kotlin.math.abs

/** Accept only an InkCast ticket. No other QR payload is opened or dispatched. */
internal object InkCastScanner {
    fun decode(width: Int, height: Int, pixels: IntArray): InkCastInvitation {
        require(width > 0 && height > 0 && width.toLong() * height in 1..4_000_000L)
        require(pixels.size == width * height)
        val source = RGBLuminanceSource(width, height, pixels)
        val hints = mapOf(DecodeHintType.TRY_HARDER to true)
        for (filter in listOf(HybridBinarizer(source), GlobalHistogramBinarizer(source))) {
            val binary = BinaryBitmap(filter)
            try {
                val text = QRCodeReader().decode(binary, hints).text
                return InkCastInvitation.parse(text)
            } catch (_: ReaderException) {
                try {
                    val text = decodeSmallSquare(binary.blackMatrix)
                    if (text != null) return InkCastInvitation.parse(text)
                } catch (_: ReaderException) { /* Try the second luminance threshold. */ }
            }
        }
        throw IllegalArgumentException("Invalid InkCast code")
    }

    // Some system camera activities only return a 176 x 144 thumbnail. If a square,
    // front-facing symbol fills the image, the normal finder can miss a one-pixel module.
    // Resample only standard QR dimensions whose alternating timing tracks fit the image.
    private fun decodeSmallSquare(image: BitMatrix): String? {
        val bounds = image.enclosingRectangle ?: return null
        val (left, top, width, height) = bounds
        if (minOf(width, height) !in 57..288 || abs(width - height) > minOf(width, height) / 12) return null
        val decoder = Decoder()
        for (side in 57..minOf(width, height, 177) step 4) {
            for (offset in listOf(.5, 0.0, 1.0)) {
                fun sample(x: Int, y: Int): Boolean {
                    val ix = ((x + .5) * width / side + offset).toInt().coerceIn(0, width - 1)
                    val iy = ((y + .5) * height / side + offset).toInt().coerceIn(0, height - 1)
                    return image[left + ix, top + iy]
                }
                var errors = 0
                for (i in 8 until side - 8) {
                    val dark = i % 2 == 0
                    if (sample(i, 6) != dark) errors++
                    if (sample(6, i) != dark) errors++
                }
                if (errors > (side - 16) / 3) continue
                val cells = BitMatrix(side)
                for (y in 0 until side) for (x in 0 until side) if (sample(x, y)) cells.set(x, y)
                try {
                    return decoder.decode(cells).text
                } catch (_: ReaderException) { /* Try a different pixel alignment. */ }
            }
        }
        return null
    }
}
