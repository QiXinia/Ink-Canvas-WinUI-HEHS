package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.board.BoardFile
import hehs.inkcanvas.qiqi.board.BoardObject
import hehs.inkcanvas.qiqi.board.BoardPage
import hehs.inkcanvas.qiqi.board.BoardSnapshot
import hehs.inkcanvas.qiqi.board.Box
import hehs.inkcanvas.qiqi.board.Deck
import hehs.inkcanvas.qiqi.board.ObjectKind
import hehs.inkcanvas.qiqi.board.Vec
import java.io.File
import java.util.concurrent.CancellationException
import org.junit.Assert.*
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder

class AutomaticBoardStoreTest {
    @get:Rule val temporary = TemporaryFolder()

    private fun board(revision: Long, content: Boolean = true, side: Boolean = false): BoardSnapshot {
        val item = BoardObject(kind = ObjectKind.TEXT, rect = Box(10f, 12f, 126f, 48f), text = "Sample $revision")
        val page = BoardPage(name = "Board $revision", elements = if (content) listOf(item) else emptyList())
        val file = if (side) BoardFile(side = Deck(listOf(page))) else BoardFile(main = Deck(listOf(page)))
        return BoardSnapshot(file, revision, Vec(800f, 600f))
    }

    @Test fun defaultPolicySkipsSavedUnchangedAndEmptyBoardsAndIncludesSideBoardContent() {
        val policy = AutomaticArchivePolicy()
        assertFalse(policy.periodic)
        assertFalse(policy.onExit)
        assertNull(policy.keep)
        assertFalse(policy.eligible(board(1), dirty = false, savedRevision = 0))
        assertFalse(policy.eligible(board(1), dirty = true, savedRevision = 1))
        assertFalse(policy.eligible(board(1, content = false), dirty = true, savedRevision = 0))
        assertTrue(policy.eligible(board(1, side = true), dirty = true, savedRevision = 0))
        assertTrue(policy.copy(onlyChanged = false, skipEmpty = false)
            .eligible(board(1, content = false), dirty = false, savedRevision = 1))
    }

    @Test fun retentionAfterSuccessKeepsOnlyApprovedAutomaticCopiesIndependentOfOtherRecovery() {
        val root = temporary.root
        val manual = LocalBoardStore(root)
        val checkpoint = manual.checkpoint(board(10))
        val named = manual.saveCopy("Lesson", board(11))
        val draft = File(root, "draft.icink").apply { writeText("Recovery") }
        val reader = File(temporary.newFolder("noBackup"), "reader-ink/recovery.bin").apply {
            requireNotNull(parentFile).mkdirs()
            writeText("Annotation")
        }
        var now = 1000L
        val automatic = AutomaticBoardStore(root, now = { now++ })
        val first = automatic.save(board(1), { true }) { null }
        val second = automatic.save(board(2), { true }) { null }
        assertTrue(File(root, "board-automatic/${first.name}").setLastModified(1000))
        assertTrue(File(root, "board-automatic/${second.name}").setLastModified(2000))
        val unrelated = File(root, "board-automatic/Manual.icink").apply { writeText("Keep") }
        assertEquals(2, automatic.list().size)
        val newest = automatic.save(board(3), { true }) { 2 }
        assertEquals(setOf(second.name, newest.name), automatic.list().map { it.name }.toSet())
        assertEquals("Sample 3", (automatic.read(newest).document.page.elements.single() as BoardObject).text)
        assertEquals("Board 10", manual.read(checkpoint).document.page.name)
        assertEquals("Board 11", manual.read(named).document.page.name)
        assertEquals("Recovery", draft.readText())
        assertEquals("Annotation", reader.readText())
        assertEquals("Keep", unrelated.readText())
    }

    @Test fun suspendedPublicationDoesNotReplaceStatusOrTriggerRetention() {
        val root = temporary.root
        val store = AutomaticBoardStore(root)
        store.save(board(1), { true }) { null }
        store.save(board(2), { true }) { null }
        val status = ArchiveStatusStore(root).read()
        val original = store.list()
        assertThrows(CancellationException::class.java) { store.save(board(3), { false }) { 1 } }
        var checks = 0
        assertThrows(CancellationException::class.java) { store.save(board(3), { ++checks == 1 }) { 1 } }
        assertEquals(original, store.list())
        assertEquals(status, ArchiveStatusStore(root).read())
        assertEquals(original.map { it.name }.toSet(), File(root, "board-automatic").list()!!.toSet())
    }

    @Test fun savedPageCountIncludesMainAndSideBoards() {
        val store = AutomaticBoardStore(temporary.root)
        val saved = store.save(board(1, side = true), { true }) { null }
        val restored = store.read(saved)
        assertEquals(1, restored.document.main.pages.size)
        assertEquals(1, restored.document.side?.pages?.size)
        assertEquals(2, ArchiveStatusStore(temporary.root).read().success?.pages)
    }
}
