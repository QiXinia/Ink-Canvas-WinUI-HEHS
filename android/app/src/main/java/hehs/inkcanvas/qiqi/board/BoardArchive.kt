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
 * Reads entries in memory only. Limits apply to the stream as it expands, even for
 * data descriptors with no declared sizes. Do not expose filesystem paths to archives.
 */
internal object BoardArchive {
    const val MAX_MANIFEST = 12 * 1024 * 1024
    private const val MAX_BYTES = MAX_MEDIA + MAX_MANIFEST + 4 * 1024 * 1024
    private const val MAX_ENTRIES = 4096
    private val extension = Regex("extensions/[a-zA-Z0-9.-]+\\.bin")

    fun retain(name: String) = name == "archive.json" || extension.matches(name)

    fun read(input: InputStream): Map<String, ByteArray> {
        val stream = BufferedInputStream(input)
        stream.mark(2)
        val zipped = stream.read() == 0x50 && stream.read() == 0x4b
        stream.reset()
        if (!zipped) return mapOf("" to stream.bounded(MAX_MANIFEST))
        val raw = ZipSource(stream)
        val entries = LinkedHashMap<String, ByteArray>()
        ZipInputStream(raw).use { zip ->
            var remaining = MAX_BYTES
            while (true) {
                val entry = zip.nextEntry ?: break
                val name = entry.name
                require(name.length in 1..512 && !name.startsWith('/') && '\\' !in name && ':' !in name &&
                    name.split('/').none { it == "." || it == ".." } && name !in entries &&
                    entries.size < MAX_ENTRIES) { "Invalid board archive entry" }
                val maxSize = if (name == "board.json") MAX_MANIFEST else MAX_MEDIA
                require(entry.size <= min(maxSize, remaining)) { "Board entry too large" }
                val data = zip.bounded(min(maxSize, remaining))
                zip.closeEntry() // checks the actual data length and CRC, including data descriptors
                remaining -= data.size
                entries[name] = data
            }
            raw.checkDirectory(entries.size)
        }
        require("board.json" in entries) { "Missing board manifest" }
        return entries
    }

    fun write(output: OutputStream, entries: Map<String, ByteArray>) {
        require("board.json" in entries && entries.size <= MAX_ENTRIES &&
            entries.values.sumOf { it.size.toLong() } <= MAX_BYTES &&
            entries.getValue("board.json").size <= MAX_MANIFEST) { "Board archive is too large" }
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
                require(++count <= MAX_BYTES + 4 * 1024 * 1024) { "Compressed board too large" }
                tail[head] = v.toByte()
                head = (head + 1) % tail.size
            }
            return v
        }

        override fun read(b: ByteArray, off: Int, len: Int): Int {
            val n = super.read(b, off, len)
            if (n <= 0) return n
            count += n
            require(count <= MAX_BYTES + 4 * 1024 * 1024) { "Compressed board too large" }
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
