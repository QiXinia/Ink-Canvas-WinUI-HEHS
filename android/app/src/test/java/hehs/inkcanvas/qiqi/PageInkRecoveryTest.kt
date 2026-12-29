package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.board.InkStyle
import hehs.inkcanvas.qiqi.board.EraserSweep
import hehs.inkcanvas.qiqi.board.InkTaper
import hehs.inkcanvas.qiqi.board.InkWash
import hehs.inkcanvas.qiqi.board.Sample
import hehs.inkcanvas.qiqi.board.ShapeSource
import hehs.inkcanvas.qiqi.board.Stroke
import hehs.inkcanvas.qiqi.board.Vec
import hehs.inkcanvas.qiqi.board.projectRoot
import hehs.inkcanvas.qiqi.features.OfficeContract
import java.io.File
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.util.UUID
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import org.junit.Assert.*
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder

/** Synthetic bytes only. The application has no software or unencrypted key fallback. */
internal class InkRecoveryFixture(val dir: File) {
    val key: SecretKey = KeyGenerator.getInstance("AES").apply { init(256) }.generateKey()
    val store = PageInkStore({ dir }, { key })
    val entries get() = dir.listFiles().orEmpty().filter { it.extension == "ink" }
    fun pdf(body: String = "lesson"): PageInkSource {
        val file = File(dir.parentFile, "source.pdf").apply { writeText("%PDF-1.7\n$body\n%%EOF") }
        return checkNotNull(PageInkSource.pdf(file).second)
    }
    fun office(ext: String): File {
        val file = File(dir.parentFile, "lesson.$ext")
        ZipOutputStream(file.outputStream()).use { zip ->
            val main = if (ext.startsWith("doc")) "word/document.xml" else "ppt/presentation.xml"
            for (name in listOf("[Content_Types].xml", main)) {
                zip.putNextEntry(ZipEntry(name))
                zip.write("synthetic classroom material".toByteArray())
                zip.closeEntry()
            }
        }
        return file
    }
}

class PageInkRecoveryTest {
    @get:Rule val folder = TemporaryFolder()
    private val fixture by lazy { InkRecoveryFixture(folder.newFolder()) }
    private val store get() = fixture.store

    private fun pen(x: Float = 52f) = Stroke(listOf(
        Sample(Vec(x, 81f), .4f, 7.2f, 35, -22f, 25f, true), Sample(Vec(x + 4f, 85f), .8f, 9f, 56)
    ), InkStyle(width = 9f, taper = InkTaper.INK_WASH, wash = InkWash(), seed = 13), layer = 2, order = 45)

    private fun reject(block: () -> Unit) {
        try { block() } catch (_: Exception) { return }
        fail("Invalid recovery data must fail closed")
    }

    @Test fun sourceUsesAllStagedBytesAndRecognizesSplitEscapedPdfNames() {
        val file = File(folder.root, "named.pdf")
        val body = "%PDF-1.7\n" + " ".repeat(65523)
        file.writeText(body + "/InkCanvasVersion 4")
        val (ink, digest) = PageInkSource.pdf(file)
        assertTrue(ink)
        assertNotNull(digest)
        val original = PageInkTarget(digest!!, 2)
        val copy = file.copyTo(File(folder.root, "renamed.pdf"))
        assertEquals(original.name, PageInkTarget(PageInkSource.pdf(copy).second!!, 2).name)
        copy.appendText("X")
        assertNotEquals(original.name, PageInkTarget(PageInkSource.pdf(copy).second!!, 2).name)
        for (name in listOf("/Encrypt", "/#45ncr#79pt", "/Encr#79pt", "/EncryptMetadata")) {
            file.writeText(body + name + " 10 0 R")
            assertNull(PageInkSource.pdf(file).second)
        }
    }

    @Test fun ooxmlNeedsMatchingMainPartAndDoesNotTrustAPasswordContainerRenamedAsDocx() {
        for (ext in listOf("docx", "pptx", "ppsx")) {
            val file = fixture.office(ext)
            assertNotNull(PageInkSource.office(file, ext))
            assertNull(PageInkSource.office(file, if (ext == "docx") "pptx" else "docx"))
            file.writeBytes(byteArrayOf(0xd0.toByte(), 0xcf.toByte(), 0x11, 0xe0.toByte()))
            assertNull(PageInkSource.office(file, ext))
        }
    }

    private fun legacy(word: Boolean, encrypted: Boolean, invalid: Boolean = false, ppt2002: Boolean = false): File {
        val data = ByteBuffer.allocate(12 * 512).order(ByteOrder.LITTLE_ENDIAN)
        data.putLong(0, 0xe11ab1a1e011cfd0UL.toLong()).putShort(28, -2).putShort(30, 9).putShort(32, 6)
        data.putInt(44, 1).putInt(48, 1).putInt(56, 4096).putInt(76, 0)
        data.putInt(512 + 4, if (invalid) 1 else -2)
        val root = 1024
        data.put(root + 66, 5).putInt(root + 116, 2).putLong(root + 120, 512)
        val entry = root + 128
        val name = (if (word) "WordDocument" else "Current User").toByteArray(Charsets.UTF_16LE)
        name.copyInto(data.array(), entry)
        data.putShort(entry + 64, (name.size + 2).toShort()).put(entry + 66, 2)
        data.putInt(entry + 116, if (word) 2 else 1).putLong(entry + 120, if (word) 4096 else 64)
        if (word) {
            data.putShort(1536, 0xa5ec.toShort()).putShort(1546, if (encrypted) 0x100 else 0)
        } else {
            data.putInt(1600, 0x0ff60000).putInt(1608, 20)
            data.putInt(1612, if (encrypted) 0xf3d1c4df.toInt() else 0xe391c05f.toInt())
            val body = entry + 128
            val slides = "PowerPoint Document".toByteArray(Charsets.UTF_16LE)
            slides.copyInto(data.array(), body)
            data.putShort(body + 64, (slides.size + 2).toShort()).put(body + 66, 2)
            data.putInt(body + 116, 3).putLong(body + 120, 4096)
            data.putInt(1616, 508).putInt(512 + 3 * 4, 6)
            data.putInt(2048 + 508, 0x0ff50000).putInt(3584, if (ppt2002) 0x20 else 0x1c)
        }
        return File(folder.root, "legacy.bin").apply { writeBytes(data.array()) }
    }

    @Test fun binaryWordAndPresentationRequireUnambiguousUnprotectedHeaders() {
        for (ext in listOf("doc", "ppt", "pps")) {
            val word = ext == "doc"
            assertNotNull(PageInkSource.office(legacy(word, false), ext))
            assertNull(PageInkSource.office(legacy(word, true), ext))
            assertNull(PageInkSource.office(legacy(word, false, invalid = true), ext))
            if (!word) assertNull(PageInkSource.office(legacy(false, false, ppt2002 = true), ext))
        }
    }

    @Test fun sharedLegacyAndModernWordAndSlideDocumentsRemainEligible() {
        val directory = File(projectRoot(), "shared/courseware/fixtures")
        val files = org.json.JSONArray(File(directory, "manifest.json").readText())
        assertTrue(files.length() >= 8)
        for (i in 0 until files.length()) {
            val file = File(directory, files.getJSONObject(i).getString("name"))
            assertNotNull(file.name, PageInkSource.office(file, file.extension))
        }
    }

    @Test fun encryptedDeltaPreservesErasurePressureLayersAndOneUndoAcrossPagesWithoutCopyingOriginals() {
        val secret = "ORIGINAL_TEXT_MUST_STAY_OUT"
        val source = fixture.pdf(secret)
        val old = pen().copy(shape = true, source = ShapeSource(UUID.randomUUID().toString(), "math", secret))
        val erase = pen(72f)
        val initial = mapOf(0 to listOf(old, erase), 2 to listOf(erase))
        val target = PageInkTarget(source, 3, initial)
        val add = pen(400f)
        val second = pen(200f)
        val content = PageInkSnapshot(mapOf(0 to listOf(old, add), 1 to listOf(second)))
        val unchanged = PageInkSnapshot(mapOf(0 to listOf(old, erase), 2 to listOf(erase)))
        val (record, none) = store.read(target)
        assertNull(none)
        assertNull(target.encode(unchanged, 0))
        val clear = checkNotNull(target.encode(content, 0))
        assertFalse(clear.toString(Charsets.ISO_8859_1).contains(secret))
        reject { target.encode(PageInkSnapshot(mapOf(1 to listOf(old))), 0) }
        store.write(record, content)
        val encrypted = fixture.entries.single()
        assertFalse(encrypted.name.contains("source"))
        assertFalse(encrypted.readBytes().toString(Charsets.ISO_8859_1).contains(secret))
        assertFalse(encrypted.readBytes().contentEquals(clear))
        val imported = old.copy()
        val reload = initial + (0 to listOf(imported, erase.copy()))
        val draft = checkNotNull(store.read(PageInkTarget(source, 3, reload)).second)
        assertSame(imported, draft.changes[0]!!.first())
        assertEquals(listOf(imported, add), draft.changes[0])
        assertEquals(listOf(second), draft.changes[1])
        assertEquals(emptyList<Stroke>(), draft.changes[2])
        val history = PageInkJournal()
        history.reset(reload)
        assertTrue(history.change(draft.changes))
        assertEquals(setOf(0, 1, 2), history.changedPages())
        assertTrue(history.undo(1))
        assertFalse(history.dirty)
        assertTrue(history.redo(2))
        assertEquals(listOf(second), history.strokes(1))
        store.write(record, unchanged)
        assertTrue(fixture.entries.isEmpty())
    }

    @Test fun splitStrokesKeepTheirPositionsAroundOriginalShapesAfterRepeatedEncryptedRecovery() {
        val source = fixture.pdf()
        val secret = "DO_NOT_COPY_SHAPE_METADATA"
        val shape = pen(72f).copy(shape = true, source = ShapeSource(UUID.randomUUID().toString(), "math", secret))
        val original = pen().copy(samples = listOf(
            Sample(Vec(40f, 200f), .2f, 8f, 10, -25f, -12f, true),
            Sample(Vec(640f, 200f), .8f, 12f, 110, 15f, 28f, true)
        ))
        val tail = pen(120f)
        val ink = listOf(original, shape, tail)
        val target = PageInkTarget(source, 1, mapOf(0 to ink))
        val cut = EraserSweep(Vec(340f, 130f), Vec(340f, 290f), 14f)
        val next = checkNotNull(cut.erasePage(ink, whole = false)) + pen(250f)
        assertEquals(5, next.size)
        assertTrue(next[0].samples.last().pos.x < 340f && next[1].samples.first().pos.x > 340f)
        assertEquals(.48f, next[0].samples.last().pressure, .001f)
        assertEquals(.52f, next[1].samples.first().pressure, .001f)
        assertTrue(next.take(2).all { it.layer == 2 && it.order == 45L && it.style == original.style })
        val content = PageInkSnapshot(mapOf(0 to next))
        val plain = checkNotNull(target.encode(content, 0L))
        assertFalse(plain.toString(Charsets.ISO_8859_1).contains(secret))
        val bytes = ByteBuffer.wrap(plain)
        bytes.position(24) // timestamp, page count, page 0, one deletion, index 0
        assertEquals(-1, bytes.int)
        assertEquals(3, bytes.int)
        assertArrayEquals(intArrayOf(0, 1, 4), IntArray(3) { bytes.int })
        for ((offset, value) in listOf(32 to -1, 36 to 0, 40 to 5, 28 to 0, 28 to Int.MAX_VALUE)) {
            val invalid = plain.clone()
            ByteBuffer.wrap(invalid).putInt(offset, value)
            reject { target.decode(invalid, 0L) }
        }
        reject { target.encode(PageInkSnapshot(mapOf(0 to listOf(tail, shape))), 0L) }
        reject { target.encode(PageInkSnapshot(mapOf(0 to listOf(next[0], next[0]))), 0L) }
        store.write(store.read(target).first, content)
        repeat(3) {
            val opened = ink.map { stroke -> stroke.copy() }
            val reader = PageInkTarget(source, 1, mapOf(0 to opened))
            val (record, draft) = store.read(reader)
            val restored = checkNotNull(draft).changes.getValue(0)
            assertEquals(next, restored)
            assertSame(opened[1], restored[2])
            assertSame(opened[2], restored[3])
            store.write(record, PageInkSnapshot(draft.changes))
        }
        val retained = listOf(shape, tail)
        assertEquals(retained, cut.erasePage(ink, whole = true))
        assertSame(retained, cut.erasePage(retained, whole = false))
        assertNull(cut.cut(original, maxFragments = 1))
    }

    @Test fun editableRecoveryPreservesFractionalTimesFromThePenPathAndEraser() {
        val source = fixture.pdf()
        val original = pen().copy(samples = listOf(
            Sample(Vec(40f, 200f), .2f, 8f, hasPressure = true).atTime(10.375),
            Sample(Vec(640f, 200f), .8f, 12f, hasPressure = true).atTime(110.625),
        ))
        val target = PageInkTarget(source, 1, mapOf(0 to listOf(original)))
        val cut = EraserSweep(Vec(340f, 130f), Vec(340f, 290f), 14f)
        val pieces = checkNotNull(cut.erasePage(listOf(original), whole = false))
        assertEquals(2, pieces.size)
        assertTrue(pieces.all { it.samples.all { point -> point.subMillisecond != 0f } })
        val (record, _) = store.read(target)
        store.write(record, PageInkSnapshot(mapOf(0 to pieces)))
        assertEquals(pieces, checkNotNull(store.read(target).second).changes.getValue(0))
    }

    @Test fun appendOnlyRecordsStillReadAndWriteTheOriginalWireFormat() {
        val original = pen(100f)
        val retained = pen(200f)
        val added = pen(300f)
        val target = PageInkTarget(fixture.pdf(), 1, mapOf(0 to listOf(original, retained)))
        val strokes = PdfInkBinary.encode(listOf(added))
        val prior = ByteBuffer.allocate(32 + strokes.data.size + strokes.layers.size)
            .putLong(50L).putInt(1).putInt(0).putInt(1).putInt(0).putInt(1)
            .putInt(strokes.data.size).put(strokes.data).put(strokes.layers).array()
        val restored = target.decode(prior, 50L).changes
        assertEquals(listOf(retained, added), restored[0])
        assertSame(retained, restored.getValue(0)[0])
        assertArrayEquals(prior, target.encode(PageInkSnapshot(restored), 50L))
    }

    @Test fun restoresOldCollisionDraftsWithoutBringingBackDeletedVisibleInk() {
        val source = fixture.pdf()
        val collapsed = "67452301-2301-6745-0123-456701234567"
        val hidden = pen(100f).copy(id = collapsed)
        val visible = pen(200f).copy(id = collapsed)
        val neighbour = pen(300f)
        val appended = pen(400f)
        val inserted = pen(500f)
        val ready = { restorePdfStrokeIdentities(0, listOf(listOf(hidden, visible, neighbour))) }
        val prior = PageInkTarget(source, 1, mapOf(0 to listOf(visible, neighbour)))
        val priorChanges = listOf(inserted, neighbour, appended)
        store.write(store.read(prior).first, PageInkSnapshot(mapOf(0 to priorChanges)))

        val recovered = ready()
        val target = PageInkTarget(source, 1, mapOf(0 to recovered.current), mapOf(0 to checkNotNull(recovered.former)))
        assertArrayEquals(prior.scope, target.scope)
        val (oldRecord, draft) = store.read(target)
        val changes = checkNotNull(draft).changes.getValue(0)
        assertEquals(listOf(100f, 500f, 300f, 400f), changes.map { it.samples.first().pos.x })
        assertFalse(changes.any { it.id == collapsed })
        val newDraft = PageInkSnapshot(mapOf(0 to changes.drop(1)))
        store.write(oldRecord, newDraft)
        val restarted = restorePdfStrokeIdentities(0, listOf(listOf(hidden.copy(), visible.copy(), neighbour.copy())))
        val reopened = PageInkTarget(source, 1, mapOf(0 to restarted.current), mapOf(0 to checkNotNull(restarted.former)))
        val (record, second) = store.read(reopened)
        assertEquals(newDraft.strokes(0, INK_PAGE_WIDTH), checkNotNull(second).changes.getValue(0))
        assertSame(restarted.current.single { it.id == neighbour.id }, second.changes.getValue(0)[1])
        store.write(record, PageInkSnapshot(second.changes))
        assertEquals(second.changes, checkNotNull(store.read(reopened).second).changes)
    }

    @Test fun incompatiblePageCountChangedOriginalOrderWrongDocumentAndTamperingNeverRestore() {
        val file = fixture.pdf()
        val old = pen()
        val first = PageInkTarget(file, 3, mapOf(0 to listOf(old)))
        val other = PageInkTarget(fixture.pdf("another"), 3)
        store.write(store.read(first).first, PageInkSnapshot(mapOf(0 to listOf(old, pen()))))
        assertNull(store.read(other).second)
        reject { store.read(PageInkTarget(file, 2, first.original)) }
        reject { store.read(PageInkTarget(file, 3, mapOf(0 to listOf(pen())))) }
        val saved = fixture.entries.single()
        saved.copyTo(File(fixture.dir, other.name))
        reject { store.read(other) }
        val bytes = saved.readBytes()
        bytes[bytes.lastIndex] = (bytes.last().toInt() xor 1).toByte()
        saved.writeBytes(bytes)
        reject { store.read(first) }
        saved.writeBytes(bytes.copyOf(13))
        reject { store.read(first) }
    }

    @Test fun staleReaderCannotOverwriteOrDeleteANewerRevisionEvenAfterSaveAs() {
        val target = PageInkTarget(fixture.pdf(), 3)
        val a = store.read(target).first
        val b = store.read(target).first
        val ink = PageInkSnapshot(mapOf(1 to listOf(pen())))
        store.write(a, ink)
        val before = fixture.entries.single().readBytes()
        reject { store.write(b, ink) }
        reject { store.write(b, null) }
        val c = store.read(target).first
        store.write(a, ink)
        assertFalse(before.contentEquals(fixture.entries.single().readBytes()))
        reject { store.write(c, null) }
        store.write(a, null)
        reject { store.write(c, ink) }
        assertTrue(fixture.entries.isEmpty())
    }

    @Test fun lostKeyOrWriteFailureNeverCreatesAPlaintextFallbackOrReplacesAValidDraft() {
        val target = PageInkTarget(fixture.pdf(), 1)
        val broken = PageInkStore({ fixture.dir }, { error("Keystore locked") })
        val snapshot = PageInkSnapshot(mapOf(0 to listOf(pen())))
        reject { broken.write(broken.read(target).first, snapshot) }
        assertTrue(fixture.dir.listFiles().orEmpty().isEmpty())
        val record = store.read(target).first
        store.write(record, snapshot)
        val valid = fixture.entries.single().readBytes()
        reject { broken.read(target) }
        reject { broken.write(record, snapshot) }
        val temp = File(fixture.dir, target.name + ".tmp")
        assertTrue(temp.mkdir())
        reject { store.write(record, snapshot) }
        assertArrayEquals(valid, fixture.entries.single().readBytes())
        assertNotNull(store.read(target).second)
    }

    @Test fun recordCountAndAgeAreBoundedAndUnrelatedFilesAreNeverPruned() {
        var now = System.currentTimeMillis()
        val timed = PageInkStore({ fixture.dir }, { fixture.key }, { now })
        val board = File(fixture.dir, "draft.icink").apply { writeText("independent") }
        repeat(PageInkStore.LIMIT + 2) { index ->
            val target = PageInkTarget(fixture.pdf("body-$index"), 2)
            timed.write(timed.read(target).first, PageInkSnapshot(mapOf(0 to listOf(pen()))))
        }
        assertEquals(PageInkStore.LIMIT, fixture.entries.size)
        now += PageInkTarget.RETENTION + 60_000L
        timed.read(PageInkTarget(fixture.pdf(), 2))
        assertTrue(fixture.entries.isEmpty())
        assertEquals("independent", board.readText())
    }

    @Test fun pageAndByteBudgetsRejectTheWholeWriteWithoutReplacingAnExistingRecord() {
        val count = OfficeContract.MAX_PDF_PAGES + 1
        val target = PageInkTarget(fixture.pdf(), count)
        val entry = store.read(target).first
        val line = pen()
        val page = listOf(line)
        store.write(entry, PageInkSnapshot(mapOf(0 to page)))
        val before = fixture.entries.single().readBytes()
        reject { store.write(entry, PageInkSnapshot((0 until count).associateWith { page })) }
        reject { store.write(entry, PageInkSnapshot(mapOf(count to page))) }
        reject { target.decode(ByteArray(PageInkTarget.MAX_BYTES + 1), 0L) }
        val delta = checkNotNull(target.encode(PageInkSnapshot(mapOf(0 to page)), 0L))
        reject { target.decode(delta + byteArrayOf(1), 0L) }
        reject { target.decode(delta.copyOf(delta.size - 1), 0L) }
        reject { target.decode(delta, PageInkTarget.RETENTION + 1L) }
        assertArrayEquals(before, fixture.entries.single().readBytes())
        assertEquals(page, store.read(target).second!!.changes[0])
    }

    @Test fun wordValidatesEveryAnnotatedPageAndRefusesMissingOrReflowedPages() {
        val target = PageInkTarget(checkNotNull(PageInkSource.office(fixture.office("docx"), "docx")), 3)
        val ink = PageInkSnapshot(mapOf(0 to listOf(pen()), 2 to listOf(pen())))
        val entry = store.read(target).first
        target.noteLayout(0, byteArrayOf(1))
        reject { store.write(entry, ink) }
        target.noteLayout(2, byteArrayOf(2))
        store.write(entry, ink)
        val draft = checkNotNull(store.read(target).second)
        val pages = mutableListOf<Int>()
        draft.verify(target) { pages += it; byteArrayOf(if (it == 0) 1 else 2) }
        assertEquals(listOf(0, 2), pages)
        reject { draft.verify(target) { byteArrayOf(1) } }
    }
}
