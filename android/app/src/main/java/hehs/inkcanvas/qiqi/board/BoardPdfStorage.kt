package hehs.inkcanvas.qiqi.board

import java.io.File
import java.io.InputStream
import java.lang.ref.WeakReference
import java.nio.file.Files
import java.nio.file.StandardCopyOption

/** Holds a checked single-page source. Copies of a page share the same immutable file. */
internal class BoardPdfSource internal constructor(val reference: BoardPdfReference, val file: File)

/** Optional PDF sources live outside the bitmap heap and remain reachable through document history. */
internal class BoardPdfStorage private constructor(private val directory: File) {
    internal class Staged(val reference: BoardPdfReference, val file: File) : AutoCloseable {
        override fun close() {
            file.delete()
        }
    }

    private class Stored(val file: File, val bytes: Int, val source: WeakReference<BoardPdfSource>)
    private val sources = HashMap<BoardPdfReference, Stored>()

    private val workingDirectory by lazy {
        require(!Files.isSymbolicLink(directory.toPath()))
        check(directory.isDirectory || directory.mkdirs()) { "PDF attachment storage unavailable" }
        // This directory belongs only to this process's PDF sources. Documents retain their
        // original attachments in the ICINK archive, so orphaned staging files can be removed.
        directory.listFiles()?.filter { fileName.matches(it.name) }?.forEach { it.delete() }
        directory
    }

    fun stage(input: InputStream, limit: Int): Staged? {
        val file = File.createTempFile("page-", ".pdf", workingDirectory)
        var staged: Staged? = null
        try {
            val reference = file.outputStream().use { readBoardPdf(input, it, limit) } ?: return null
            staged = Staged(reference, file)
            return staged
        } finally {
            if (staged == null) file.delete()
        }
    }

    fun validate(staged: Staged, expected: BoardPdfReference, checkSource: (File) -> Boolean): BoardPdfSource? {
        if (staged.reference != expected || staged.file.length() != expected.length.toLong()) return null
        synchronized(sources) { sources[expected]?.source?.get() }?.let { return it }
        if (!checkSource(staged.file)) return null

        synchronized(sources) {
            sources[expected]?.source?.get()?.let { return it }
            val expired = sources.entries.iterator()
            var occupied = 0L
            while (expired.hasNext()) {
                val stored = expired.next().value
                if (stored.source.get() == null && (stored.file.delete() || !stored.file.exists())) expired.remove()
                else occupied += stored.bytes
            }
            if (occupied + expected.length > STORAGE_BYTES) return null

            if (sources.containsKey(expected)) return null
            val output = File.createTempFile("page-", ".pdf", workingDirectory)
            try {
                Files.move(staged.file.toPath(), output.toPath(), StandardCopyOption.REPLACE_EXISTING)
            } catch (failure: Exception) {
                output.delete()
                throw failure
            }
            return BoardPdfSource(expected, output).also { sources[expected] = Stored(output, expected.length, WeakReference(it)) }
        }
    }

    companion object {
        private const val STORAGE_BYTES = 2L * MAX_BOARD_PDF_BYTES
        private val fileName = Regex("page-[0-9]+\\.pdf")
        private val stores = HashMap<File, BoardPdfStorage>()

        /** All workspaces in this app process share original files and a finite disk budget. */
        fun inAppFiles(files: File): BoardPdfStorage {
            val directory = File(files.canonicalFile, "board-pdf-sources")
            return synchronized(stores) { stores.getOrPut(directory) { BoardPdfStorage(directory) } }
        }
    }
}
