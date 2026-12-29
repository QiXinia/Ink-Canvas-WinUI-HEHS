package hehs.inkcanvas.qiqi.board

import java.io.InputStream
import java.io.OutputStream
import java.security.MessageDigest

internal const val MAX_BOARD_PDF_BYTES = 200 * 1024 * 1024
internal const val MAX_BRIDGED_BOARD_PDF_BYTES = 24 * 1024 * 1024

/** The preview image keeps its own blob. This descriptor addresses the optional single-page PDF. */
internal data class BoardPdfReference(val sha256: String, val length: Int) {
    init {
        require(HASH.matches(sha256) && length in 1..MAX_BOARD_PDF_BYTES)
    }

    val path get() = "pdf-source/$sha256.pdf"
    val metadata get() = """$PREFIX{"sha256":"$sha256","length":$length}"""

    companion object {
        const val PREFIX = "inkcanvas.pdf-page.v1:"
        private val HASH = Regex("[0-9a-f]{64}")
        private val PATH = Regex("pdf-source/([0-9a-f]{64})\\.pdf")
        private const val SHA = """"sha256"\s*:\s*"([0-9a-f]{64})""""
        private const val LENGTH = """"length"\s*:\s*([1-9][0-9]{0,8})"""
        private val hashFirst = Regex("""\s*$SHA\s*,\s*$LENGTH\s*""")
        private val lengthFirst = Regex("""\s*$LENGTH\s*,\s*$SHA\s*""")

        fun hashAtPath(path: String): String? = PATH.matchEntire(path)?.groupValues?.get(1)

        fun parse(metadata: String?): BoardPdfReference? {
            if (metadata == null || metadata.length > 512 || !metadata.startsWith(PREFIX)) return null
            val json = metadata.removePrefix(PREFIX).trim()
            if (!json.startsWith('{') || !json.endsWith('}')) return null
            val fields = json.substring(1, json.lastIndex)
            val forward = hashFirst.matchEntire(fields)
            if (forward != null) return make(forward.groupValues[1], forward.groupValues[2])
            val reverse = lengthFirst.matchEntire(fields) ?: return null
            return make(reverse.groupValues[2], reverse.groupValues[1])
        }

        private fun make(sha256: String, length: String): BoardPdfReference? =
            length.toIntOrNull()?.takeIf { it in 1..MAX_BOARD_PDF_BYTES }?.let { BoardPdfReference(sha256, it) }
    }
}

/** Hash and bound optional entries while streaming. Neither caller nor destination is closed. */
internal fun readBoardPdf(input: InputStream, output: OutputStream?, limit: Int): BoardPdfReference? {
    require(limit in 0..MAX_BOARD_PDF_BYTES)
    val digest = MessageDigest.getInstance("SHA-256")
    val buffer = ByteArray(32 * 1024)
    var size = 0
    while (true) {
        if (Thread.currentThread().isInterrupted) throw InterruptedException()
        val count = input.read(buffer)
        if (count == -1) break
        require(count > 0 && count <= limit - size) { "Board PDF attachment exceeds its budget" }
        size += count
        digest.update(buffer, 0, count)
        output?.write(buffer, 0, count)
    }
    if (size == 0) return null
    val digits = "0123456789abcdef"
    val sha256 = buildString(64) {
        for (part in digest.digest()) {
            val octet = part.toInt() and 255
            append(digits[octet ushr 4])
            append(digits[octet and 15])
        }
    }
    return BoardPdfReference(sha256, size)
}
