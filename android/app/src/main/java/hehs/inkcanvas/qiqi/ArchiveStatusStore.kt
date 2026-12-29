package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.board.BoardSnapshot
import java.io.File
import java.nio.file.FileAlreadyExistsException
import java.nio.file.Files
import java.nio.file.LinkOption.NOFOLLOW_LINKS
import java.nio.file.StandardCopyOption.ATOMIC_MOVE
import java.nio.file.StandardCopyOption.REPLACE_EXISTING
import java.util.Properties
import java.util.concurrent.CancellationException

internal data class ArchiveSuccess(val at: Long, val pages: Int, val bytes: Long, val title: String)
internal data class ArchiveFailure(val at: Long, val nameInUse: Boolean)
internal data class ArchiveStatus(val success: ArchiveSuccess? = null, val failure: ArchiveFailure? = null)

/** Tracks local board saves without keeping board contents, external URIs or exception details. */
internal class ArchiveStatusStore(private val files: File) {
    private val file get() = File(files, "board-archive-status.properties")

    fun read(): ArchiveStatus = synchronized(lock) { readStatus() }

    fun <T> track(snapshot: BoardSnapshot, entry: (T) -> Pair<String, Long>, write: () -> T): T {
        val result = try {
            write()
        } catch (error: Exception) {
            if (error !is InterruptedException && error !is CancellationException) update {
                it.copy(failure = ArchiveFailure(System.currentTimeMillis(), error is FileAlreadyExistsException))
            }
            throw error
        }
        update {
            val (title, bytes) = entry(result)
            val safeTitle = title.filterNot { it.isISOControl() || it in '\u202a'..'\u202e' || it in '\u2066'..'\u2069' }
                .take(240)
            val pages = snapshot.document.main.pages.size + (snapshot.document.side?.pages?.size ?: 0)
            it.copy(success = ArchiveSuccess(System.currentTimeMillis(), pages, bytes, safeTitle))
        }
        return result
    }

    private fun readStatus(): ArchiveStatus {
        if (!Files.isRegularFile(file.toPath(), NOFOLLOW_LINKS) || file.length() !in 1L..8192L) return ArchiveStatus()
        val values = Properties()
        try { file.inputStream().use(values::load) } catch (_: Exception) { return ArchiveStatus() }
        val saved = values.getProperty("saved.at")?.toLongOrNull()?.takeIf { it > 0 }
        val pages = values.getProperty("saved.pages")?.toIntOrNull()?.takeIf { it > 0 }
        val bytes = values.getProperty("saved.bytes")?.toLongOrNull()?.takeIf { it >= 0 }
        val title = values.getProperty("saved.title").orEmpty()
        val failed = values.getProperty("failed.at")?.toLongOrNull()?.takeIf { it > 0 }
        return ArchiveStatus(
            if (saved != null && pages != null && bytes != null) ArchiveSuccess(saved, pages, bytes, title) else null,
            failed?.let { ArchiveFailure(it, values.getProperty("failed.nameInUse") == "true") },
        )
    }

    private fun update(change: (ArchiveStatus) -> ArchiveStatus) = synchronized(lock) {
        try {
            val next = change(readStatus())
            val values = Properties()
            next.success?.let { saved ->
                values.setProperty("saved.at", saved.at.toString())
                values.setProperty("saved.pages", saved.pages.toString())
                values.setProperty("saved.bytes", saved.bytes.toString())
                values.setProperty("saved.title", saved.title)
            }
            next.failure?.let { failed ->
                values.setProperty("failed.at", failed.at.toString())
                values.setProperty("failed.nameInUse", failed.nameInUse.toString())
            }
            val pending = Files.createTempFile(files.toPath(), "archive-status-", ".tmp")
            try {
                pending.toFile().outputStream().use { output ->
                    values.store(output, null)
                    output.fd.sync()
                }
                Files.move(pending, file.toPath(), ATOMIC_MOVE, REPLACE_EXISTING)
            } finally { Files.deleteIfExists(pending) }
        } catch (_: Exception) {
            // Reporting status is independent of whether the board reached its destination.
        }
    }

    private companion object { val lock = Any() }
}
