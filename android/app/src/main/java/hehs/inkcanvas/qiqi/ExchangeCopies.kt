package hehs.inkcanvas.qiqi

import java.io.File
import java.io.FileNotFoundException
import java.io.IOException
import java.nio.file.Files
import java.nio.file.LinkOption.NOFOLLOW_LINKS
import java.nio.file.Path
import java.nio.file.attribute.BasicFileAttributes
import java.nio.file.attribute.FileTime

internal data class ShareCopy(val name: String, val bytes: Long, val modified: FileTime,
                              val created: FileTime, val key: Any?)
internal data class ShareCopies(val bytes: Long, val expired: List<ShareCopy>)
internal data class ShareCleanup(val bytes: Long, val removed: Int, val kept: Int)

/** Inspects only temporary files generated for sharing through ExchangeProvider. */
internal class ExchangeCopies(private val cache: File, private val now: () -> Long = System::currentTimeMillis) {
    private val root = File(cache, "exchange").toPath()

    fun inspect(): ShareCopies = synchronized(lock) {
        if (!hasDirectory()) return@synchronized ShareCopies(0, emptyList())
        var bytes = 0L
        val expired = mutableListOf<ShareCopy>()
        val cutoff = now() - LIFETIME_MS
        Files.newDirectoryStream(root).use { items ->
            for (item in items) {
                val copy = read(item) ?: continue
                bytes += copy.bytes
                if (copy.modified.toMillis() < cutoff && item !in active) expired += copy
            }
        }
        ShareCopies(bytes, expired)
    }

    fun clean(approved: List<ShareCopy>): ShareCleanup = synchronized(lock) {
        if (!hasDirectory()) return@synchronized ShareCleanup(0, 0, approved.size)
        val cutoff = now() - LIFETIME_MS
        var bytes = 0L
        var removed = 0
        for (copy in approved) {
            if (!namePattern.matches(copy.name)) continue
            val path = root.resolve(copy.name)
            if (path in active || copy.modified.toMillis() >= cutoff || read(path) != copy) continue
            val deleted = try { Files.deleteIfExists(path) } catch (_: IOException) { false }
            if (deleted) {
                bytes += copy.bytes
                removed++
            }
        }
        ShareCleanup(bytes, removed, approved.size - removed)
    }

    fun <T> useCopy(item: File, write: () -> T): T {
        val release = acquire(item.toPath())
        return try { write() } finally { release() }
    }

    fun <T> openCopy(item: File, open: (() -> Unit) -> T): T {
        // Opening and adding to the active registry both exclude concurrent deletion.
        val release = acquire(item.toPath())
        return try { open(release) } catch (error: Throwable) { release(); throw error }
    }

    private fun acquire(path: Path): () -> Unit = synchronized(lock) {
        if (path.parent != root || !hasDirectory() || read(path) == null) throw FileNotFoundException()
        active[path] = (active[path] ?: 0) + 1
        var released = false
        val release: () -> Unit = {
            synchronized(lock) {
                if (!released) {
                    released = true
                    val count = active.getValue(path)
                    if (count == 1) active.remove(path) else active[path] = count - 1
                }
            }
        }
        release
    }

    private fun hasDirectory(): Boolean = Files.isDirectory(root, NOFOLLOW_LINKS)

    private fun read(path: Path): ShareCopy? {
        val name = path.fileName.toString()
        if (!namePattern.matches(name)) return null
        val info = try { Files.readAttributes(path, BasicFileAttributes::class.java, NOFOLLOW_LINKS) }
        catch (_: IOException) { return null }
        if (!info.isRegularFile) return null
        return ShareCopy(name, info.size(), info.lastModifiedTime(), info.creationTime(), info.fileKey())
    }

    companion object {
        internal const val LIFETIME_MS = 24 * 60 * 60 * 1000L
        private val namePattern = Regex("[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}[.](png|pdf|icink|enb)")
        private val lock = Any()
        private val active = mutableMapOf<Path, Int>()
    }
}
