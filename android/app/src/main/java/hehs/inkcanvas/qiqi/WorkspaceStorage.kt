package hehs.inkcanvas.qiqi

import java.io.File
import java.io.IOException
import java.nio.file.FileVisitResult
import java.nio.file.Files
import java.nio.file.LinkOption.NOFOLLOW_LINKS
import java.nio.file.NoSuchFileException
import java.nio.file.Path
import java.nio.file.SimpleFileVisitor
import java.nio.file.attribute.BasicFileAttributes

internal data class LocalStorageUsage(val books: List<LocalBoard>, val checkpoints: List<LocalBoard>,
                                      val recoveryBytes: Long, val settingsBytes: Long, val shares: ShareCopies,
                                      val automatic: List<AutomaticBoard>)

internal fun localStorageUsage(files: File, noBackup: File, cache: File, preferences: File): LocalStorageUsage {
    val library = LocalBoardStore(files)
    val drafts = listOf("draft.icink", "draft.icink.bak", "draft.icink.new")
    return LocalStorageUsage(
        library.list(false), library.list(true),
        drafts.sumOf { storedBytes(File(files, it)) } + storedBytes(File(noBackup, "reader-ink")),
        storedBytes(preferences) + storedBytes(File(files, "board-archive-status.properties")),
        ExchangeCopies(cache).inspect(),
        AutomaticBoardStore(files).list(),
    )
}

private fun storedBytes(root: File): Long {
    val path = root.toPath()
    if (!Files.exists(path, NOFOLLOW_LINKS)) return 0
    var bytes = 0L
    Files.walkFileTree(path, object : SimpleFileVisitor<Path>() {
        override fun visitFile(file: Path, attrs: BasicFileAttributes): FileVisitResult {
            if (attrs.isRegularFile) bytes += attrs.size()
            return FileVisitResult.CONTINUE
        }

        override fun visitFileFailed(file: Path, exc: IOException): FileVisitResult {
            // Draft and settings writes may be published while storage sizes are being measured.
            if (exc is NoSuchFileException) return FileVisitResult.CONTINUE
            throw exc
        }
    })
    return bytes
}
