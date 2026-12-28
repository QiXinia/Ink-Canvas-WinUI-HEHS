package hehs.inkcanvas.qiqi.plugins

import java.io.ByteArrayOutputStream
import java.io.InputStream
import java.nio.ByteBuffer

internal data class InkCastMedia(val kind: Int, val name: String, val bytes: ByteArray) {
    companion object {
        const val MAX_FILE = 24 * 1024 * 1024
        const val MAX_FRAME = 512 * 1024

        fun fromFile(name: String, input: InputStream): InkCastMedia {
            val data = ByteArrayOutputStream()
            val buffer = ByteArray(32 * 1024)
            while (true) {
                val size = input.read(buffer)
                if (size < 0) break
                require(size > 0 && data.size() + size <= MAX_FILE)
                data.write(buffer, 0, size)
            }
            val bytes = data.toByteArray()
            val kind = when {
                bytes.startsWith(byteArrayOf(-1, -40, -1)) -> 1
                bytes.startsWith(byteArrayOf(-119, 80, 78, 71, 13, 10, 26, 10)) -> 2
                bytes.startsWith("%PDF-".toByteArray(Charsets.US_ASCII)) -> 3
                else -> error("Unsupported presentation file")
            }
            val label = name.filter { !it.isISOControl() && it !in "/\\:" &&
                it !in '\u202a'..'\u202e' && it !in '\u2066'..'\u2069' }
                .trim().take(60).takeUnless { it.isBlank() || it == "." || it == ".." }
                ?: when (kind) { 1 -> "Photo.jpg"; 2 -> "Image.png"; else -> "Document.pdf" }
            return InkCastMedia(kind, label, bytes)
        }

        private fun ByteArray.startsWith(prefix: ByteArray) =
            size >= prefix.size && prefix.indices.all { this[it] == prefix[it] }
    }

    fun header(live: Boolean): ByteArray {
        require(if (live) kind == 4 && name.isEmpty() && bytes.size in 1..MAX_FRAME
            else kind in 1..3 && name.isNotEmpty() && bytes.size in 1..MAX_FILE)
        val encoded = name.toByteArray(Charsets.UTF_8)
        require(encoded.size <= 192)
        return ByteBuffer.allocate(7 + encoded.size).put(kind.toByte()).putInt(bytes.size)
            .putShort(encoded.size.toShort()).put(encoded).array()
    }
}
