package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.board.BoardSnapshot
import java.io.File
import java.io.IOException
import java.io.InputStream
import java.nio.file.FileAlreadyExistsException
import java.nio.file.Files
import java.nio.file.LinkOption
import java.text.Normalizer
import java.util.UUID
import java.util.concurrent.CancellationException

internal data class LocalBoard(
    val name: String, val modified: Long, val bytes: Long, val checkpoint: Boolean
)

internal fun writePrivateBoard(snapshot: BoardSnapshot, file: File, mayPublish: () -> Boolean = { true }) {
    val temp = File.createTempFile("writing-", ".tmp", file.parentFile)
    try {
        temp.outputStream().use { output ->
            val buffered = output.buffered(64 * 1024)
            snapshot.save(buffered)
            buffered.flush()
            output.fd.sync()
        }
        if (Thread.currentThread().isInterrupted) throw InterruptedException()
        if (!mayPublish()) throw CancellationException()
        Files.move(temp.toPath(), file.toPath())
    } finally {
        // Only our incomplete temporary file can exist here. A published board is never overwritten.
        temp.delete()
    }
}

/** Private ICINK files follow HarmonyOS board-library and board-history naming conventions. */
internal class LocalBoardStore(private val files: File, val decode: (InputStream) -> BoardSnapshot = BoardSnapshot::load) {
    private val status = ArchiveStatusStore(files)

    private fun directory(history: Boolean) = File(files, if (history) "board-history" else "board-library")

    private fun checkedDirectory(history: Boolean): File {
        val dir = directory(history)
        if (!dir.isDirectory && !dir.mkdirs()) throw IOException("Document storage unavailable")
        require(dir.canonicalFile.parentFile == files.canonicalFile && !Files.isSymbolicLink(dir.toPath()))
        return dir
    }

    private fun checkedFile(item: LocalBoard): File {
        if (item.checkpoint) require(snapshotPattern.matches(item.name))
        else require(safeTitle(item.name) == item.name)
        val file = File(checkedDirectory(item.checkpoint), item.name + EXTENSION)
        if (!Files.isRegularFile(file.toPath(), LinkOption.NOFOLLOW_LINKS)) throw IOException("Missing document")
        return file
    }

    private fun entry(file: File, history: Boolean) = LocalBoard(
        file.name.removeSuffix(EXTENSION), file.lastModified(), file.length(), history
    )

    fun list(history: Boolean): List<LocalBoard> {
        if (!Files.exists(directory(history).toPath(), LinkOption.NOFOLLOW_LINKS)) return emptyList()
        val dir = checkedDirectory(history)
        val items = dir.listFiles() ?: throw IOException("Cannot list documents")
        return items.asSequence().filter { it.name.endsWith(EXTENSION) }
            .filter { Files.isRegularFile(it.toPath(), LinkOption.NOFOLLOW_LINKS) }
            .map { entry(it, history) }
            .filter { if (history) snapshotPattern.matches(it.name) else safeTitle(it.name) == it.name }
            .sortedWith(compareByDescending<LocalBoard> { it.modified }.thenByDescending { it.name })
            .toList()
    }

    private fun destination(title: String): File {
        val name = requireNotNull(safeTitle(title))
        val dir = checkedDirectory(false)
        val filenames = dir.list() ?: throw IOException("Cannot list documents")
        if (filenames.any { it.equals(name + EXTENSION, ignoreCase = true) }) throw FileAlreadyExistsException(name)
        return File(dir, name + EXTENSION)
    }

    private fun save(snapshot: BoardSnapshot, file: File, history: Boolean): LocalBoard {
        writePrivateBoard(snapshot, file)
        return entry(file, history)
    }

    fun saveCopy(title: String, snapshot: BoardSnapshot) = synchronized(writes) {
        recordSave(snapshot) { save(snapshot, destination(title), history = false) }
    }

    fun checkpoint(snapshot: BoardSnapshot) = synchronized(writes) {
        recordSave(snapshot) {
            val id = System.currentTimeMillis().toString() + "-" + UUID.randomUUID().toString().take(8)
            save(snapshot, File(checkedDirectory(true), id + EXTENSION), history = true)
        }
    }

    private fun recordSave(snapshot: BoardSnapshot, write: () -> LocalBoard) =
        status.track(snapshot, { (name, _, bytes, _) -> name + EXTENSION to bytes }, write)

    fun read(item: LocalBoard): BoardSnapshot = checkedFile(item).inputStream().buffered().use {
        decode(it)
    }

    /** Decode first. A damaged archive or failed backup must leave the current document unchanged. */
    fun restore(item: LocalBoard, current: BoardSnapshot): BoardSnapshot = synchronized(writes) {
        require(item.checkpoint)
        val saved = read(item)
        checkpoint(current)
        saved
    }

    fun rename(item: LocalBoard, title: String) = synchronized(writes) {
        require(!item.checkpoint)
        val original = checkedFile(item)
        if (item.name == safeTitle(title)) return@synchronized item
        val next = destination(title)
        Files.move(original.toPath(), next.toPath())
        entry(next, false)
    }

    fun delete(item: LocalBoard) = synchronized(writes) {
        Files.delete(checkedFile(item).toPath())
    }

    companion object {
        private const val EXTENSION = ".icink"
        private val writes = Any()
        private val snapshotPattern = Regex("[0-9]+-[a-f0-9]{8}")
        private val invalid = Regex("""[/\\:*?"<>|\u0000-\u001f\u007f\u202a-\u202e\u2066-\u2069]""")

        fun safeTitle(input: String): String? {
            val text = Normalizer.normalize(input.trim(), Normalizer.Form.NFC)
            val name = if (text.endsWith(EXTENSION, ignoreCase = true))
                text.dropLast(EXTENSION.length).trimEnd() else text
            return name.takeIf { it.isNotBlank() && !it.startsWith('.') && !it.endsWith('.') &&
                !it.endsWith(EXTENSION, ignoreCase = true) && !invalid.containsMatchIn(it) &&
                it.toByteArray().size <= 200 }
        }
    }
}
