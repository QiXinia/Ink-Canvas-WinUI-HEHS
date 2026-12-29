package hehs.inkcanvas.qiqi.board

import java.io.BufferedInputStream
import java.io.ByteArrayOutputStream
import java.io.FilterInputStream
import java.io.FilterOutputStream
import java.io.InputStream
import java.io.OutputStream
import java.util.zip.ZipEntry
import java.util.zip.ZipInputStream
import java.util.zip.ZipOutputStream
import kotlin.math.min

/**
 * Regular entries stay in memory. Optional PDF attachments stream to private storage.
 * Both limits apply to expanded bytes, even for entries with no declared sizes.
 */
internal object BoardArchive {
    const val MAX_MANIFEST = 12 * 1024 * 1024
    private const val MAX_BYTES = MAX_MEDIA + MAX_MANIFEST + 4 * 1024 * 1024
    private const val MAX_COMPRESSED_BYTES = MAX_BYTES + MAX_BOARD_PDF_BYTES + 4 * 1024 * 1024
    private const val MAX_ENTRIES = 4096
    private val extension = Regex("extensions/[a-zA-Z0-9.-]+\\.bin")

    fun retain(name: String) = name == "archive.json" || extension.matches(name)

    internal class Content(val entries: Map<String, ByteArray>, val pdf: Map<String, BoardPdfStorage.Staged>) : AutoCloseable {
        override fun close() = pdf.values.forEach(BoardPdfStorage.Staged::close)
    }

    fun read(input: InputStream): Map<String, ByteArray> = read(input, null).use { it.entries }

    fun read(input: InputStream, storage: BoardPdfStorage?): Content {
        val stream = BufferedInputStream(input)
        stream.mark(2)
        val zipped = stream.read() == 0x50 && stream.read() == 0x4b
        stream.reset()
        if (!zipped) return Content(mapOf("" to stream.bounded(MAX_MANIFEST)), emptyMap())
        val raw = ZipSource(stream)
        val entries = LinkedHashMap<String, ByteArray>()
        val pdf = LinkedHashMap<String, BoardPdfStorage.Staged>()
        val names = HashSet<String>()
        val result = Content(entries, pdf)
        try {
            ZipInputStream(raw).use { zip ->
                var remaining = MAX_BYTES
                var pdfRemaining = MAX_BOARD_PDF_BYTES
                while (true) {
                    val entry = zip.nextEntry ?: break
                    val name = entry.name
                    require(name.length in 1..512 && !name.startsWith('/') && '\\' !in name && ':' !in name &&
                        name.split('/').none { it == "." || it == ".." } && names.size < MAX_ENTRIES &&
                        names.add(name)) { "Invalid board archive entry" }
                    val hash = if (name.startsWith("pdf-source/")) BoardPdfReference.hashAtPath(name) else null
                    if (hash != null) {
                        require(entry.size <= pdfRemaining) { "Board PDF attachment too large" }
                        val staged = storage?.stage(zip, pdfRemaining)
                        val reference = if (storage != null) staged?.reference else readBoardPdf(zip, null, pdfRemaining)
                        pdfRemaining -= reference?.length ?: 0
                        if (staged != null && staged.reference.sha256 == hash) pdf[hash] = staged else staged?.close()
                    } else {
                        val maxSize = min(if (name == "board.json") MAX_MANIFEST else MAX_MEDIA, remaining)
                        require(entry.size <= maxSize) { "Board entry too large" }
                        val data = zip.bounded(maxSize)
                        remaining -= data.size
                        entries[name] = data
                    }
                    zip.closeEntry() // checks the actual length and CRC, including data descriptors
                }
                raw.checkDirectory(names.size)
            }
            require("board.json" in entries) { "Missing board manifest" }
            return result
        } catch (failure: Throwable) {
            result.close()
            throw failure
        }
    }

    fun write(output: OutputStream, entries: Map<String, ByteArray>, pdf: Collection<BoardPdfSource> = emptyList()) {
        require("board.json" in entries && entries.size + pdf.size <= MAX_ENTRIES &&
            entries.values.sumOf { it.size.toLong() } <= MAX_BYTES &&
            entries.getValue("board.json").size <= MAX_MANIFEST &&
            pdf.sumOf { it.reference.length.toLong() } <= MAX_BOARD_PDF_BYTES) { "Board archive is too large" }
        val destination = object : FilterOutputStream(output) {
            override fun close() = flush() // caller owns the document provider stream
            override fun write(buffer: ByteArray, off: Int, len: Int) = out.write(buffer, off, len)
        }
        ZipOutputStream(destination).use { zip ->
            zip.setLevel(1)
            for ((name, bytes) in entries) {
                zip.putNextEntry(ZipEntry(name))
                zip.write(bytes)
                zip.closeEntry()
            }
            for (source in pdf) {
                zip.putNextEntry(ZipEntry(source.reference.path))
                source.file.inputStream().use { input ->
                    check(input.copyTo(zip, 32 * 1024) == source.reference.length.toLong()) { "Incomplete PDF attachment" }
                }
                zip.closeEntry()
            }
        }
    }

    private fun InputStream.bounded(limit: Int): ByteArray {
        val bytes = ByteArrayOutputStream()
        val buffer = ByteArray(16_384)
        while (true) {
            val read = read(buffer)
            if (read == -1) break
            require(read > 0 && read <= limit - bytes.size()) { "Board size limit exceeded" }
            bytes.write(buffer, 0, read)
        }
        return bytes.toByteArray()
    }

    /**
     * ZipInputStream normally accepts a file cut off at the first byte of the directory.
     * Keep only the trailer and optional comment to distinguish a complete save from
     * an interrupted one, including bytes ZipInputStream has already read ahead.
     */
    private class ZipSource(source: InputStream) : FilterInputStream(source) {
        private val tail = ByteArray(65535 + 22)
        private var count = 0
        private var head = 0

        override fun close() = Unit

        override fun read(): Int {
            val v = super.read()
            if (v != -1) {
                require(++count <= MAX_COMPRESSED_BYTES) { "Compressed board too large" }
                tail[head] = v.toByte()
                head = (head + 1) % tail.size
            }
            return v
        }

        override fun read(b: ByteArray, off: Int, len: Int): Int {
            val n = super.read(b, off, len)
            if (n <= 0) return n
            count += n
            require(count <= MAX_COMPRESSED_BYTES) { "Compressed board too large" }
            var copied = 0
            while (copied < n) {
                val chunk = min(n - copied, tail.size - head)
                b.copyInto(tail, head, off + copied, off + copied + chunk)
                head = (head + chunk) % tail.size
                copied += chunk
            }
            return n
        }

        private fun byteAt(i: Int) = tail[(head + i - count + tail.size) % tail.size].toInt() and 255
        private fun word(i: Int) = byteAt(i) or (byteAt(i + 1) shl 8)
        private fun dword(i: Int) = word(i).toLong() or (word(i + 2).toLong() shl 16)

        fun checkDirectory(entries: Int) {
            val buffer = ByteArray(8192)
            while (read(buffer) > 0) Unit
            for (i in count - 22 downTo maxOf(0, count - tail.size)) {
                if (dword(i) == 0x06054b50L && i + 22 + word(i + 20) == count &&
                    dword(i + 4) == 0L && word(i + 8) == entries && word(i + 10) == entries &&
                    dword(i + 12) >= entries * 46L && dword(i + 12) + dword(i + 16) == i.toLong()) return
            }
            throw IllegalArgumentException("Incomplete board archive")
        }
    }
}
