package hehs.inkcanvas.qiqi.board

import java.io.ByteArrayOutputStream
import java.util.zip.ZipEntry
import java.util.zip.ZipInputStream
import java.util.zip.ZipOutputStream
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertSame
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder

class BoardPdfStorageTest {
    @get:Rule val files = TemporaryFolder()

    @Test fun referenceRejectsAmbiguousPathsAndOutOfRangeLengths() {
        val hash = "ab".repeat(32)
        val reference = BoardPdfReference(hash, 904)
        val prefix = BoardPdfReference.PREFIX
        assertEquals(reference, BoardPdfReference.parse(reference.metadata))
        assertEquals(reference, BoardPdfReference.parse("$prefix { \"length\": 904, \"sha256\": \"$hash\" }"))
        assertEquals(hash, BoardPdfReference.hashAtPath(reference.path))
        assertNull(BoardPdfReference.hashAtPath("pdf-source/../$hash.pdf"))
        assertNull(BoardPdfReference.parse("${prefix}{\"sha256\":\"$hash\",\"length\":209715201}"))
        assertNull(BoardPdfReference.parse("${prefix}{\"sha256\":\"$hash\",\"length\":904,\"length\":5}"))
        assertNull(BoardPdfReference.parse(reference.metadata.replace(hash, hash.uppercase())))
    }

    @Test fun attachmentIsReadWithinItsBoundAndCheckedBeforeItCanBeReused() {
        val contents = "%PDF-synthetic storage test".encodeToByteArray()
        val output = ByteArrayOutputStream()
        val reference = checkNotNull(readBoardPdf(contents.inputStream(), output, contents.size))
        assertArrayEquals(contents, output.toByteArray())
        assertThrows(IllegalArgumentException::class.java) {
            readBoardPdf(contents.inputStream(), null, contents.size - 1)
        }
        val storage = BoardPdfStorage.inAppFiles(files.root)
        val first = checkNotNull(storage.stage(contents.inputStream(), contents.size))
        first.use { staged ->
            assertNull(storage.validate(staged, reference) { false })
            assertNull(storage.validate(staged, reference.copy(length = reference.length + 1)) { error("Invalid size") })
        }
        assertFalse(first.file.exists())
        val accepted = checkNotNull(storage.stage(contents.inputStream(), contents.size)).use { staged ->
            checkNotNull(storage.validate(staged, reference) { it.readBytes().contentEquals(contents) })
        }
        checkNotNull(storage.stage(contents.inputStream(), contents.size)).use { staged ->
            assertSame(accepted, storage.validate(staged, reference) { error("Already checked") })
        }
        assertArrayEquals(contents, accepted.file.readBytes())
    }

    @Test fun archivesDeduplicateAttachmentsAndRetainThePreviewOnInvalidPdf() {
        val source = "%PDF-synthetic archive tests".encodeToByteArray()
        val reference = checkNotNull(readBoardPdf(source.inputStream(), null, source.size))
        val preview = byteArrayOf(4, 5, 6)
        val image = BoardObject(ObjectKind.IMAGE, Box(11f, 15f, 210f, 270f), data = preview, name = "Page")
        val seed = BoardFile(Deck(listOf(BoardPage(listOf(image, image.duplicated(mutableMapOf()))))))
        val entries = BoardArchive.read(encode(seed).inputStream()).toMutableMap()
        val original = entries.getValue("board.json").decodeToString()
        val manifest = org.json.JSONObject(original)
        val images = manifest.getJSONArray("Pages").getJSONObject(0).getJSONArray("Images")
        for (index in 0 until images.length()) images.getJSONObject(index).put("Metadata", reference.metadata)
        entries["board.json"] = manifest.toString().encodeToByteArray()
        entries[reference.path] = source

        fun read(verify: (java.io.File) -> Boolean) = BoardCodec.read(zip(entries).inputStream(),
            BoardPdfStorage.inAppFiles(files.root), verify)
        val rejected = read { false }
        assertArrayEquals(preview, (rejected.page.elements.first() as BoardObject).data)
        assertNull((rejected.page.elements.first() as BoardObject).pdfSource)
        val fallback = unzip(encode(rejected))
        assertTrue(reference.path !in fallback)
        assertTrue(BoardPdfReference.PREFIX !in fallback.getValue("board.json").decodeToString())

        entries[reference.path] = byteArrayOf(5, 4, 3)
        val mismatched = read { error("A hash mismatch must be rejected before parsing") }
        assertNull((mismatched.page.elements.first() as BoardObject).pdfSource)
        entries[reference.path] = source

        var validations = 0
        val accepted = read { validations++; it.readBytes().contentEquals(source) }
        assertEquals(1, validations)
        val objects = accepted.page.elements.filterIsInstance<BoardObject>()
        assertSame(objects[0].pdfSource, objects[1].pdfSource)
        assertEquals(reference.length.toLong(), accepted.pdfSourceBytes)
        val moved = accepted.changing(accepted.page.copy(elements = listOf(objects[1].transformed(Affine(x = 17f)))))
        val saved = unzip(encode(moved))
        assertEquals(1, saved.keys.count { it.startsWith("pdf-source/") })
        assertArrayEquals(source, saved.getValue(reference.path))
        assertTrue(unzip(encode(accepted.changing(BoardPage()))).keys.none { it.startsWith("pdf-source/") })
    }

    private fun encode(file: BoardFile) = ByteArrayOutputStream().also { BoardCodec.write(file, it) }.toByteArray()

    private fun zip(entries: Map<String, ByteArray>) = ByteArrayOutputStream().also { output ->
        ZipOutputStream(output).use { zip ->
            for ((path, bytes) in entries) {
                zip.putNextEntry(ZipEntry(path))
                zip.write(bytes)
                zip.closeEntry()
            }
        }
    }.toByteArray()

    private fun unzip(bytes: ByteArray): Map<String, ByteArray> = buildMap {
        ZipInputStream(bytes.inputStream()).use { zip ->
            while (true) {
                val next = zip.nextEntry ?: break
                put(next.name, zip.readBytes())
            }
        }
    }
}
