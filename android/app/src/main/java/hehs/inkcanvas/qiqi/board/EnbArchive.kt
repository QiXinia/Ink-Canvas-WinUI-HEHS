package hehs.inkcanvas.qiqi.board

import java.io.ByteArrayOutputStream
import java.io.File
import java.io.FilterOutputStream
import java.io.OutputStream
import java.text.Normalizer
import java.util.Locale
import java.util.zip.CRC32
import java.util.zip.ZipEntry
import java.util.zip.ZipFile
import java.util.zip.ZipOutputStream

internal const val ENB_MAX_ARCHIVE = 128 * 1024 * 1024
internal const val ENB_MAX_XML = 32 * 1024 * 1024
internal const val ENB_MAX_IMAGE = 24 * 1024 * 1024
private const val ENB_MAX_ENTRIES = 4096

/** Seek within the staged archive. Entry names are references, never filesystem paths. */
internal class EnbArchive(file: File) : AutoCloseable {
    private val zip = ZipFile(file)
    val entries: Map<String, ZipEntry>

    init {
        try {
            require(file.length() in 1L..ENB_MAX_ARCHIVE.toLong() && zip.size() in 1..ENB_MAX_ENTRIES) {
                "Invalid ENB archive size"
            }
            var remaining = ENB_MAX_ARCHIVE.toLong()
            entries = buildMap {
                val all = zip.entries()
                while (all.hasMoreElements()) {
                    val entry = all.nextElement()
                    val path = enbPath(entry.name.removeSuffix("/")) ?: error("Invalid ENB archive path")
                    require(entry.method == ZipEntry.STORED || entry.method == ZipEntry.DEFLATED)
                    require(entry.size in 0..remaining && entry.compressedSize in 0..ENB_MAX_ARCHIVE.toLong()) {
                        "Expanded ENB archive exceeds its size limit"
                    }
                    remaining -= entry.size
                    require(path !in this) { "Duplicate ENB archive path" }
                    put(path, entry)
                }
            }
        } catch (failure: Throwable) {
            zip.close()
            throw failure
        }
    }

    fun read(entry: ZipEntry, limit: Int): ByteArray {
        require(!entry.isDirectory && entry.size in 1..limit.toLong()) { "Invalid ENB entry size" }
        val result = ByteArray(entry.size.toInt())
        zip.getInputStream(entry).use { input ->
            var offset = 0
            while (offset < result.size) {
                if (Thread.currentThread().isInterrupted) throw InterruptedException()
                val count = input.read(result, offset, minOf(64 * 1024, result.size - offset))
                require(count > 0) { "Incomplete ENB archive entry" }
                offset += count
            }
            require(input.read() == -1) { "ENB entry exceeds its declared size" }
        }
        require(CRC32().apply { update(result) }.value == entry.crc) { "Damaged ENB archive entry" }
        return result
    }

    override fun close() = zip.close()
}

internal fun enbPath(raw: String): String? {
    if (raw.length !in 1..512 || raw.isBlank() || raw.any { it.isISOControl() || it == ':' }) return null
    val path = raw.replace('\\', '/')
    if (path.split('/').any { it.isEmpty() || it == "." || it == ".." }) return null
    return Normalizer.normalize(path, Normalizer.Form.NFC).lowercase(Locale.ROOT)
}

/** Keep XML and image data bounded in both STORE and DEFLATE output. */
internal class EnbArchiveWriter(output: OutputStream, private val stored: Boolean) : AutoCloseable {
    private val zip = ZipOutputStream(object : FilterOutputStream(output) {
        override fun close() = flush()
        override fun write(buffer: ByteArray, off: Int, len: Int) = out.write(buffer, off, len)
    })
    private var entries = 0
    private var remaining = ENB_MAX_ARCHIVE

    fun entry(name: String, bytes: ByteArray, store: Boolean = stored) {
        require(++entries <= ENB_MAX_ENTRIES && bytes.size <= remaining) { "ENB output exceeds its archive limit" }
        remaining -= bytes.size
        val entry = ZipEntry(name)
        if (store) {
            entry.method = ZipEntry.STORED
            entry.size = bytes.size.toLong()
            entry.crc = CRC32().apply { update(bytes) }.value
        }
        zip.putNextEntry(entry)
        zip.write(bytes)
        zip.closeEntry()
    }

    fun xml(name: String, render: (OutputStream) -> Unit) {
        val data = ByteArrayOutputStream()
        render(object : OutputStream() {
            override fun write(value: Int) {
                require(data.size() < ENB_MAX_XML)
                data.write(value)
            }

            override fun write(buffer: ByteArray, offset: Int, size: Int) {
                require(size <= ENB_MAX_XML - data.size())
                data.write(buffer, offset, size)
            }
        })
        entry(name, data.toByteArray())
    }

    override fun close() = zip.close()
}
