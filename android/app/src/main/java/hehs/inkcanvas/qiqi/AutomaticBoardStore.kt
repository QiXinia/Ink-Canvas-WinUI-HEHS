package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.board.BoardSnapshot
import java.io.File
import java.io.IOException
import java.io.InputStream
import java.nio.file.Files
import java.nio.file.LinkOption.NOFOLLOW_LINKS
import java.util.UUID
import java.util.concurrent.CancellationException

internal data class AutomaticBoard(val name: String, val modified: Long, val bytes: Long)

/** Automatic copies have a dedicated private directory and a strictly generated filename. */
internal class AutomaticBoardStore(
    private val files: File,
    private val decode: (InputStream) -> BoardSnapshot = BoardSnapshot::load,
    private val now: () -> Long = System::currentTimeMillis,
) {
    private val directory = File(files, "board-automatic")

    fun list(): List<AutomaticBoard> = synchronized(lock) {
        if (!Files.exists(directory.toPath(), NOFOLLOW_LINKS)) return@synchronized emptyList()
        checkDirectory()
        val files = directory.listFiles() ?: throw IOException("Cannot list automatic archives")
        files.asSequence().filter { isAutomatic(it) }.map(::describe)
            .sortedWith(compareByDescending<AutomaticBoard> { it.modified }.thenByDescending { it.name })
            .toList()
    }

    fun save(snapshot: BoardSnapshot, mayPublish: () -> Boolean, retention: () -> Int?): AutomaticBoard = synchronized(lock) {
        if (!mayPublish()) throw CancellationException()
        val target = File(directory, "automatic-${now()}-${UUID.randomUUID()}.icink")
        val saved = ArchiveStatusStore(files).track(snapshot, { file: AutomaticBoard -> file.name to file.bytes }) {
            if (!directory.isDirectory) directory.mkdirs()
            checkDirectory()
            writePrivateBoard(snapshot, target, mayPublish)
            describe(target)
        }
        retention()?.takeIf { it in AutomaticArchivePolicy.KEEP_RANGE }?.let { keep ->
            runCatching { prune(saved, keep, retention) }
        }
        saved
    }

    fun read(item: AutomaticBoard): BoardSnapshot = synchronized(lock) {
        checkDirectory()
        require(namePattern.matches(item.name))
        val input = File(directory, item.name)
        if (!isAutomatic(input) || describe(input) != item) throw IOException("Automatic archive changed")
        input.inputStream().buffered().use(decode)
    }

    private fun prune(saved: AutomaticBoard, keep: Int, retention: () -> Int?) {
        for (item in list().asSequence().filterNot { it.name == saved.name }.drop(keep - 1)) {
            if (retention() != keep) return
            val candidate = File(directory, item.name)
            if (isAutomatic(candidate) && describe(candidate) == item) {
                runCatching { Files.deleteIfExists(candidate.toPath()) }
            }
        }
    }

    private fun checkDirectory() {
        if (!Files.isDirectory(directory.toPath(), NOFOLLOW_LINKS) || directory.canonicalFile.parentFile != files.canonicalFile)
            throw IOException("Automatic archive storage unavailable")
    }

    private fun isAutomatic(file: File) = namePattern.matches(file.name) && Files.isRegularFile(file.toPath(), NOFOLLOW_LINKS)
    private fun describe(file: File) = AutomaticBoard(file.name, file.lastModified(), file.length())

    companion object {
        private val lock = Any()
        private val namePattern = Regex("automatic-[0-9]{1,19}-[a-f0-9]{8}-[a-f0-9]{4}-4[a-f0-9]{3}-[89ab][a-f0-9]{3}-[a-f0-9]{12}[.]icink")
    }
}
