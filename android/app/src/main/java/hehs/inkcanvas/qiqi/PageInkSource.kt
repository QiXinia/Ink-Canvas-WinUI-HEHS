package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.features.OfficeContract
import java.io.File
import java.io.RandomAccessFile
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.security.MessageDigest
import java.util.zip.ZipFile

/** Derived from the exact staged bytes before removal of editable PDF stamps or conversion of Office documents. */
internal class PageInkSource private constructor(val kind: String, val digest: ByteArray) {
    val word get() = kind.startsWith("doc")

    companion object {
        fun sha256(bytes: ByteArray): ByteArray = MessageDigest.getInstance("SHA-256").digest(bytes)

        fun pdf(file: File): Pair<Boolean, PageInkSource?> {
            val names = PdfNames()
            val digest = hash(file, names)
            return names.ink to if (names.encrypted) null else PageInkSource("pdf", digest)
        }

        fun office(file: File, kind: String): PageInkSource? {
            if (kind !in OfficeContract.types || file.length() !in 1L..OfficeContract.MAX_DOCUMENT.toLong()) return null
            val word = kind.startsWith("doc")
            // Password-protected OOXML has an OLE wrapper. Never infer eligibility from the suffix alone.
            val eligible = try {
                if (kind.endsWith("x")) {
                    val main = if (word) "word/document.xml" else "ppt/presentation.xml"
                    ZipFile(file).use { zip ->
                        zip.getEntry("[Content_Types].xml") != null && zip.getEntry(main) != null
                    }
                } else RandomAccessFile(file, "r").use { LegacyOfficeHeader(it).unprotected(word) }
            } catch (_: Exception) { false }
            return if (eligible) PageInkSource(kind, hash(file)) else null
        }

        private fun hash(file: File, names: PdfNames? = null): ByteArray {
            val digest = MessageDigest.getInstance("SHA-256")
            val bytes = ByteArray(64 * 1024)
            file.inputStream().use { input ->
                while (true) {
                    if (Thread.currentThread().isInterrupted) throw InterruptedException()
                    val size = input.read(bytes)
                    if (size < 0) break
                    digest.update(bytes, 0, size)
                    names?.scan(bytes, size)
                }
            }
            return digest.digest()
        }
    }
}

/** Keep both name matches and #xx escape state across blocks. A false positive only disables recovery. */
private class PdfNames {
    var ink = false
    var encrypted = false
    private var index = -1
    private var name = ""
    private var escape = -1

    fun scan(bytes: ByteArray, size: Int) {
        for (i in 0 until size) {
            var ch = bytes[i].toInt().toChar()
            if (ch == '/') {
                index = 0
                escape = -1
                continue
            }
            if (index < 0) continue
            if (escape >= 0) {
                val digit = ch.digitToIntOrNull(16)
                if (digit == null) { index = -1; continue }
                if (escape == 16) { escape = digit; continue }
                ch = (escape * 16 + digit).toChar()
                escape = -1
            } else if (ch == '#') { escape = 16; continue }
            if (index == 0) name = if (ch == 'I') "InkCanvasVersion" else "Encrypt"
            if (ch != name[index]) { index = -1; continue }
            if (++index == name.length) {
                if (name == "Encrypt") encrypted = true else ink = true
                index = -1
            }
        }
    }
}

/**
 * Inspect only the MS-DOC FibBase or MS-PPT CurrentUserAtom and its referenced UserEditAtom.
 * Unknown layouts, extra DIFAT sectors, ambiguous streams and malformed chains opt out.
 * This is an eligibility check for recovery. The existing Office converter still opens the document.
 */
private class LegacyOfficeHeader(private val file: RandomAccessFile) {
    private fun read(offset: Long, size: Int): ByteBuffer {
        file.seek(offset)
        val bytes = ByteArray(size)
        file.readFully(bytes)
        return ByteBuffer.wrap(bytes).order(ByteOrder.LITTLE_ENDIAN)
    }

    fun unprotected(word: Boolean): Boolean {
        val header = read(0, 512)
        require(header.getLong(0) == 0xe11ab1a1e011cfd0UL.toLong() && header.getShort(28).toInt() == -2)
        val shift = header.getShort(30).toInt()
        require(shift in listOf(9, 12) && header.getShort(32).toInt() == 6 && header.getInt(56) == 4096)
        val size = 1 shl shift
        val sectors = (file.length() / size).toInt() - 1
        fun sector(index: Int): Long {
            require(index in 0 until sectors)
            return (index + 1) * size.toLong()
        }
        val count = header.getInt(44)
        require(count in 1..109 && header.getInt(72) == 0)
        val fat = List(count) { read(sector(header.getInt(76 + 4 * it)), size) }
        fun next(index: Int) = fat[index * 4 / size].getInt(index * 4 % size)

        var id = header.getInt(48)
        val visited = mutableSetOf<Int>()
        var root = -1
        var rootLength = 0L
        var start = -1
        var length = 0L
        var slides = -1
        var slideBytes = 0L
        val target = if (word) "WordDocument" else "Current User"
        while (id != -2) {
            require(visited.add(id) && visited.size <= 512)
            val directory = read(sector(id), size)
            for (offset in 0 until size step 128) {
                val type = directory.get(offset + 66).toInt()
                if (type == 5) {
                    require(root == -1 && visited.size == 1 && offset == 0)
                    root = directory.getInt(offset + 116)
                    rootLength = directory.getLong(offset + 120)
                }
                if (type != 2) continue
                val n = directory.getShort(offset + 64).toInt()
                require(n in 2..64 && n % 2 == 0)
                val name = String(directory.array(), offset, n - 2, Charsets.UTF_16LE)
                require(!name.equals("EncryptedPackage", true) && !name.equals("EncryptionInfo", true))
                if (!word && name.equals("PowerPoint Document", true)) {
                    require(slides == -1)
                    slides = directory.getInt(offset + 116)
                    slideBytes = directory.getLong(offset + 120)
                    require(slides >= 0 && slideBytes in 4096..file.length())
                }
                if (!name.equals(target, true)) continue
                require(start == -1)
                start = directory.getInt(offset + 116)
                length = directory.getLong(offset + 120)
                require(start >= 0 && length in 32..file.length())
            }
            id = next(id)
        }
        if (start < 0) return false
        val position = if (length >= 4096) sector(start) else {
            val offset = start * 64L
            require(offset + 32 <= rootLength && rootLength <= file.length())
            repeat((offset / size).toInt()) {
                require(visited.add(root))
                sector(root)
                root = next(root)
            }
            sector(root) + offset % size
        }
        val stream = read(position, 32)
        return if (word) {
            stream.getShort(0) == 0xa5ec.toShort() && (stream.getShort(10).toInt() and 0x8100) == 0 &&
                stream.getInt(14) == 0
        } else {
            if (stream.getInt(0) != 0x0ff60000 || stream.getInt(8) != 20 ||
                stream.getInt(12) != 0xe391c05f.toInt()) return false
            // PowerPoint 2002 can emit the clear token even for encrypted files (MS-PPT 2.3.2).
            // Require a UserEditAtom without encryptSessionPersistIdRef. Follow fragmented FAT chains.
            val edit = stream.getInt(16)
            require(edit >= 0 && edit + 36L <= slideBytes)
            repeat(edit / size) {
                require(visited.add(slides))
                sector(slides)
                slides = next(slides)
            }
            val at = edit % size
            val first = minOf(8, size - at)
            val record = ByteBuffer.allocate(8).order(ByteOrder.LITTLE_ENDIAN)
            record.put(read(sector(slides) + at, first))
            if (first < 8) record.put(read(sector(next(slides)), 8 - first))
            record.getInt(0) == 0x0ff50000 && record.getInt(4) == 0x1c
        }
    }
}
