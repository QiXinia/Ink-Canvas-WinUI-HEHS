package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.board.BoardFile
import hehs.inkcanvas.qiqi.board.BoardPage
import hehs.inkcanvas.qiqi.board.BoardSnapshot
import hehs.inkcanvas.qiqi.board.Deck
import hehs.inkcanvas.qiqi.board.Vec
import java.io.File
import java.nio.file.FileAlreadyExistsException
import java.util.UUID
import java.util.concurrent.CancellationException
import org.junit.Assert.*
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder

class ArchiveStorageTest {
    @get:Rule val temporary = TemporaryFolder()
    private val time = 2L * ExchangeCopies.LIFETIME_MS
    private val expired = time - ExchangeCopies.LIFETIME_MS - 60_000L

    private fun board(title: String = "Geometry") = BoardSnapshot(
        BoardFile(main = Deck(listOf(BoardPage(name = title)))), 1L, Vec(800f, 600f))

    private fun file(parent: File, name: String, bytes: Int = 20, modified: Long = time) = File(parent, name).apply {
        requireNotNull(parentFile).mkdirs()
        writeBytes(ByteArray(bytes))
        assertTrue(setLastModified(modified))
    }

    @Test fun successAndFailureSurviveAnotherStoreInstanceWithoutReplacingTheBoard() {
        val files = temporary.newFolder("files")
        val library = LocalBoardStore(files)
        assertEquals(ArchiveStatus(), ArchiveStatusStore(files).read())
        val named = library.saveCopy("Lesson", board("Original"))
        val initial = ArchiveStatusStore(files).read().success!!
        assertEquals("Lesson.icink", initial.title)
        assertEquals(named.bytes, initial.bytes)
        assertEquals(1, initial.pages)
        assertThrows(FileAlreadyExistsException::class.java) { library.saveCopy("Lesson", board("Other")) }
        val state = ArchiveStatusStore(files).read()
        assertEquals(initial, state.success)
        assertTrue(state.failure!!.nameInUse)
        assertTrue(state.failure.at >= initial.at)
        assertEquals("Original", library.read(named).document.page.name)
        val history = library.checkpoint(board())
        assertEquals(history.name + ".icink", ArchiveStatusStore(files).read().success!!.title)
        assertEquals(state.failure, ArchiveStatusStore(files).read().failure)
    }

    @Test fun statusWriteFailureAndCancelledExportKeepPublishedDataAndLastStatus() {
        val files = temporary.newFolder("files")
        val library = LocalBoardStore(files)
        val status = ArchiveStatusStore(files)
        val saved = library.checkpoint(board())
        val before = status.read()
        assertThrows(CancellationException::class.java) {
            status.track(board(), { _: String -> "Cancelled.icink" to 0L }) { throw CancellationException() }
        }
        assertEquals(before, status.read())
        val record = File(files, "board-archive-status.properties")
        assertTrue(record.delete())
        assertTrue(record.mkdir())
        val independent = library.saveCopy("Kept", board())
        assertEquals("Geometry", library.read(independent).document.page.name)
        assertEquals("Geometry", library.read(saved).document.page.name)
    }

    @Test fun cleanRechecksTimeAttributesAndInUseWhileKeepingUnapprovedAndCameraFiles() {
        val cache = temporary.newFolder("cache")
        val exchange = File(cache, "exchange")
        fun copy(extension: String, modified: Long = expired) = file(exchange, "${UUID.randomUUID()}.$extension", 11, modified)
        val removable = copy("icink")
        val used = copy("png")
        val updated = copy("enb")
        val recent = copy("pdf", time)
        val threshold = copy("pdf", time - ExchangeCopies.LIFETIME_MS)
        val camera = copy("jpg")
        val unrelated = copy("json")
        val unknown = file(exchange, "unknown.pdf", modified = expired)
        val outside = file(cache, "${UUID.randomUUID()}.pdf", modified = expired)
        val copies = ExchangeCopies(cache) { time }
        val approved = copies.inspect()
        assertEquals(55L, approved.bytes)
        assertEquals(setOf(removable.name, used.name, updated.name), approved.expired.map { it.name }.toSet())
        // A subsequent write still looks old, but its attributes no longer match the confirmed candidate.
        assertTrue(updated.setLastModified(expired + 5_000L))
        val later = copy("pdf")
        val reader = copies.openCopy(used) { it }
        val secondReader = copies.openCopy(used) { it }
        try {
            reader()
            assertFalse(copies.inspect().expired.any { it.name == used.name })
            assertEquals(ShareCleanup(11, 1, 2), copies.clean(approved.expired))
            assertFalse(removable.exists())
            listOf(used, updated, recent, threshold, camera, unrelated, unknown, outside, later)
                .forEach { assertTrue(it.name, it.isFile) }
        } finally { secondReader() }
        assertTrue(copies.inspect().expired.any { it.name == used.name })
    }

    @Test fun inventoryReadsRecoveryFilesWithoutPruningOrCountingThemAsShareCopies() {
        val files = temporary.newFolder("files")
        val noBackup = temporary.newFolder("no_backup")
        val cache = temporary.newFolder("cache")
        val preferences = temporary.newFolder("shared_prefs")
        val store = LocalBoardStore(files)
        val named = store.saveCopy("Saved", board())
        val manual = store.checkpoint(board())
        val draft = file(files, "draft.icink", 15, expired)
        val draftBackup = file(files, "draft.icink.bak", 10, expired)
        val readerRecovery = file(File(noBackup, "reader-ink"), "old.bin", 18, expired)
        val config = file(preferences, "preferences.xml", 12)
        val share = file(File(cache, "exchange"), "${UUID.randomUUID()}.pdf", 35, expired)
        val usage = localStorageUsage(files, noBackup, cache, preferences)
        assertEquals(listOf(named), usage.books)
        assertEquals(listOf(manual), usage.checkpoints)
        assertEquals(43L, usage.recoveryBytes)
        assertTrue(usage.settingsBytes >= 12L)
        assertEquals(35L, usage.shares.bytes)
        assertEquals(1, ExchangeCopies(cache).clean(usage.shares.expired).removed)
        assertFalse(share.exists())
        listOf(draft, draftBackup, readerRecovery, config).forEach { assertTrue(it.isFile) }
        assertEquals(listOf(named), store.list(false))
        assertEquals(listOf(manual), store.list(true))
    }
}
