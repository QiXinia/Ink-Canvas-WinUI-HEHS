package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.board.BoardFile
import hehs.inkcanvas.qiqi.board.BoardPage
import hehs.inkcanvas.qiqi.board.BoardSnapshot
import hehs.inkcanvas.qiqi.board.Deck
import hehs.inkcanvas.qiqi.board.Vec
import org.junit.Assert.*
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.File
import java.nio.file.FileAlreadyExistsException

class LocalBoardStoreTest {
    @get:Rule val temporary = TemporaryFolder()
    private val store get() = LocalBoardStore(temporary.root)

    private fun sample(title: String) = BoardSnapshot(
        BoardFile(main = Deck(listOf(BoardPage(name = title)))), 1L, Vec(960f, 640f))

    @Test fun validNamesRemainPortableAndCannotEscapeThePrivateDirectory() {
        for (value in listOf("", ".hidden", "..", "../x", "x\\y", "A:B", "bad\u202efile",
                "A/../B", "final.", "x.icink.icink", "页".repeat(70))) {
            assertNull(value, LocalBoardStore.safeTitle(value))
        }
        assertEquals("课后笔记", LocalBoardStore.safeTitle(" 课后笔记.ICINK "))
        assertEquals("Café", LocalBoardStore.safeTitle("Cafe\u0301"))
        for (name in listOf("../photo", ".temp", "x/hidden")) {
            assertThrows(IllegalArgumentException::class.java) { store.read(LocalBoard(name, 0, 0, false)) }
            assertThrows(IllegalArgumentException::class.java) { store.delete(LocalBoard(name, 0, 0, true)) }
        }
    }

    @Test fun collisionsNeverOverwriteNamedCopies() {
        val item = store.saveCopy("Lesson", sample("initial"))
        assertThrows(FileAlreadyExistsException::class.java) { store.saveCopy("lesson.icink", sample("new")) }
        assertEquals("initial", store.read(item).document.page.name)
        val renamed = store.rename(item, "新讲义")
        assertEquals(listOf("新讲义"), store.list(false).map { it.name })
        assertEquals("initial", store.read(renamed).document.page.name)
        assertTrue(store.list(true).isEmpty())
        store.delete(renamed)
        assertTrue(store.list(false).isEmpty())
    }

    @Test fun restoringCreatesAnIndependentCheckpointAndKeepsTheOriginal() {
        val older = store.checkpoint(sample("older"))
        val restored = store.restore(older, sample("recent"))
        assertEquals("older", restored.document.page.name)
        val history = store.list(true)
        assertEquals(2, history.size)
        assertEquals(setOf("older", "recent"), history.map { store.read(it).document.page.name }.toSet())
        val file = File(temporary.root, "board-history/${older.name}.icink")
        file.writeText("broken")
        assertThrows(Exception::class.java) { store.restore(older, sample("never published")) }
        assertEquals(2, store.list(true).size)
    }
}
