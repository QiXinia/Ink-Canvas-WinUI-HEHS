package hehs.inkcanvas.qiqi

import android.app.Activity
import android.graphics.Bitmap
import android.graphics.RectF
import android.graphics.pdf.PdfRenderer
import android.net.Uri
import android.os.Build
import hehs.inkcanvas.qiqi.board.BackgroundPages
import hehs.inkcanvas.qiqi.board.BoardPdfReference
import hehs.inkcanvas.qiqi.board.BoardPdfSource
import hehs.inkcanvas.qiqi.board.BoardPdfStorage
import hehs.inkcanvas.qiqi.board.Stroke
import hehs.inkcanvas.qiqi.features.OfficeBridge
import hehs.inkcanvas.qiqi.features.OfficeContract
import java.io.File

/** Search bounds are fractions of a page, independent of the reader's current zoom or raster size. */
internal data class PdfMatch(val page: Int, val regions: List<RectF>)

/** Create and close on the UI thread. Stage a verified file on the serial reader worker. */
internal fun interface PdfCopy : AutoCloseable {
    fun write(output: File, progress: (Int, Int) -> Unit)
    override fun close() {}
}

/** Create on the UI thread, then prepare an import on the reader worker. */
internal fun interface PdfBoardImport : AutoCloseable {
    fun prepare(pages: List<PdfSlot>, ink: PageInkSnapshot, bytesLeft: Long, progress: (Int) -> Unit): BackgroundPages
    override fun close() {}
}

/** Open, render, search, import and close run on one worker. Create a copy or cancel from the UI. */
internal interface PdfBook : AutoCloseable {
    val count: Int
    val hasLegacy: Boolean
    val supportsText: Boolean get() = Build.VERSION.SDK_INT >= 35
    val supportsPageImport: Boolean get() = true
    val supportsPageArrangement: Boolean get() = supportsPageImport
    val canAnnotate: Boolean get() = true
    fun open()
    fun pageSize(index: Int): RasterSize
    fun render(index: Int, edge: Int): Bitmap
    fun search(term: String, progress: (Int) -> Unit): List<PdfMatch>
    fun pageText(index: Int): String
    val initialInk: Map<Int, List<Stroke>> get() = emptyMap()
    val formerInitialInk: InkPages get() = emptyMap()
    val recoverySource: PageInkSource? get() = null
    val copyFactory: ((PageInkSnapshot, PdfArrangement?) -> PdfCopy)? get() = null
    val originalUri: Uri? get() = null
    fun importPages(pages: List<PdfSlot>, ink: PageInkSnapshot, progress: (Int) -> Unit): BackgroundPages
    fun boardImport(): PdfBoardImport? = null
    fun cancel() {}
}

/** Native PDF pages and the original editable strokes share the exact same page-to-bitmap transform. */
internal class DevicePdfBook(
    private val activity: Activity, private val source: PdfInput, override val originalUri: Uri
) : PdfBook {
    override val count get() = source.pageCount
    override var hasLegacy = source.mayHaveInk
        private set

    private var reader: PdfRenderer? = null
    private var background: File? = null
    override var initialInk: Map<Int, List<Stroke>> = emptyMap()
        private set
    override var formerInitialInk: InkPages = emptyMap()
        private set
    override val recoverySource get() = source.recoverySource.takeUnless { hasLegacy }
    override var copyFactory: ((PageInkSnapshot, PdfArrangement?) -> PdfCopy)? = null
        private set
    private val document get() = checkNotNull(reader)
    private val incremental = if (source.file.length() > OfficeContract.MAX_DOCUMENT)
        runCatching { ProtectedPdfBook(activity, source.file, originalUri) }.getOrNull() else null
    private var incrementalReady = false
    override val supportsPageArrangement get() = source.file.length() <= OfficeContract.MAX_DOCUMENT
    override val canAnnotate get() = !incrementalReady || incremental?.canAnnotate == true
    // Small documents retain full-fidelity editable stamps and structural editing.
    private var bridge = if (source.canExtract) runCatching { OfficeBridge(activity) }.getOrNull() else null

    override fun open() {
        val engine = bridge
        if (engine != null) {
            try {
                engine.send(source.file)
                val edits = PdfEdits.read(engine, normalized = true)
                if (edits.indices.isNotEmpty()) {
                    require(edits.strokes.keys.all { it in 0 until count })
                    val clean = File.createTempFile("ink-background-", ".pdf", source.file.parentFile)
                    background = clean
                    edits.writeBackground(engine, clean)
                    val parsed = clean.openPdfRenderer()
                    if (parsed.pageCount != count) {
                        parsed.close()
                        error("Page count changed while extracting stamps")
                    }
                    reader = parsed
                    initialInk = edits.strokes
                    formerInitialInk = edits.formerStrokes
                }
                hasLegacy = edits.hasLegacy
            } catch (error: Exception) {
                if (error is InterruptedException || Thread.currentThread().isInterrupted) throw error
                // A damaged legacy annotation must not make the unmodified document unreadable.
                background?.delete()
                background = null
                hasLegacy = true
            } finally {
                activity.runOnUiThread { cancel() }
            }
        }
        if (Thread.currentThread().isInterrupted) throw InterruptedException()
        if (reader == null) reader = source.file.openPdfRenderer()
        val file = background ?: source.file
        if (incremental != null) {
            try {
                if (incremental.unlock("") == ProtectedPdfOpen.OPENED && !incremental.isEncrypted && incremental.count == count) {
                    incremental.open()
                    initialInk = incremental.initialInk
                    copyFactory = incremental.copyFactory
                    incrementalReady = true
                }
            } catch (error: Exception) {
                if (error is InterruptedException || Thread.currentThread().isInterrupted) throw error
            } finally {
                if (!incrementalReady) incremental.cancel()
            }
        }
        if (file.length() in 1L..OfficeContract.MAX_DOCUMENT.toLong()) {
            copyFactory = { snapshot, arrangement ->
                require(arrangement == null || (count <= MAX_ORGANIZER_PAGES && arrangement.sources.all { it < count }))
                val renderer = OfficeBridge(activity)
                object : PdfCopy {
                    override fun write(output: File, progress: (Int, Int) -> Unit) {
                        snapshot.writePdfCopy(renderer, file, output, progress, arrangement)
                        check(output.readPdf { it.pageCount } == (arrangement?.pages?.size ?: count))
                    }
                    override fun close() = renderer.close()
                }
            }
        }
    }

    override fun pageSize(index: Int) = document.openPage(index).use { RasterSize(it.width, it.height) }
    override fun render(index: Int, edge: Int): Bitmap =
        if (incrementalReady && index in initialInk) checkNotNull(incremental).render(index, edge)
        else document.openPage(index).use { it.renderPaper(edge) }

    override fun search(term: String, progress: (Int) -> Unit): List<PdfMatch> {
        require(term.isNotBlank() && term.length <= 512)
        if (Build.VERSION.SDK_INT < 35) return emptyList()
        val matches = ArrayList<PdfMatch>()
        for (index in 0 until count) {
            if (Thread.currentThread().isInterrupted) throw InterruptedException()
            document.openPage(index).use { page ->
                val width = page.width.coerceAtLeast(1).toFloat()
                val height = page.height.coerceAtLeast(1).toFloat()
                for (match in page.searchText(term)) {
                    val regions = match.bounds.take(128).mapNotNull { area ->
                        val clipped = RectF(area.left / width, area.top / height, area.right / width, area.bottom / height)
                        clipped.takeIf { it.intersect(0f, 0f, 1f, 1f) && !it.isEmpty }
                    }
                    if (regions.isNotEmpty()) matches += PdfMatch(index, regions)
                    if (matches.size >= PDF_MATCH_LIMIT) return matches
                }
            }
            if (index % 10 == 0 || index == count - 1) progress(index + 1)
        }
        return matches
    }

    override fun pageText(index: Int): String {
        if (Build.VERSION.SDK_INT < 35) return ""
        return document.openPage(index).use { page ->
            buildString {
                for (part in page.textContents) {
                    if (length >= 160_000) break
                    appendLine(part.text.take(160_000 - length))
                }
            }.trim()
        }
    }

    override fun importPages(pages: List<PdfSlot>, ink: PageInkSnapshot, progress: (Int) -> Unit) =
        preparePdfBoardPages(pages, ink, progress, render = ::render)

    override fun boardImport(): PdfBoardImport? {
        val file = background ?: source.file
        val size = file.length()
        if (hasLegacy || source.requiresSecurityCheck || size !in 1L..OfficeContract.MAX_PDF_DOCUMENT.toLong()) return null
        // The full-document bridge remains capped at 48 MiB. Larger inputs expose only bounded ranges.
        val sanitizer = BoardPdfBridge(activity, rangeInput = size > OfficeContract.MAX_DOCUMENT)
        return object : PdfBoardImport {
            override fun prepare(pages: List<PdfSlot>, ink: PageInkSnapshot, bytesLeft: Long,
                                 progress: (Int) -> Unit): BackgroundPages {
                val storage = runCatching { BoardPdfStorage.inAppFiles(activity.filesDir) }.getOrNull()
                if (storage == null || bytesLeft <= 0 ||
                    !sanitizer.prepare(file, pages.map(PdfSlot::source).distinct().toIntArray(), count)) {
                    return importPages(pages, ink, progress)
                }
                var remaining = bytesLeft
                val variants = HashMap<PdfSlot, BoardPdfSource?>()
                val attached = HashSet<BoardPdfReference>()
                return preparePdfBoardPages(pages, ink, progress, pdf = { slot ->
                    if (!variants.containsKey(slot)) variants[slot] = sanitizer.extract(slot.source, slot.turns, remaining, storage)
                    variants[slot]?.also { if (attached.add(it.reference)) remaining -= it.reference.length }
                }, render = ::render)
            }

            override fun close() = sanitizer.close()
        }
    }

    override fun cancel() {
        bridge?.close()
        bridge = null
    }

    override fun close() {
        incremental?.cancel()
        initialInk = emptyMap()
        formerInitialInk = emptyMap()
        copyFactory = null
        try { reader?.close() }
        finally {
            reader = null
            background?.delete()
            source.file.delete()
        }
    }
}

internal const val PDF_MATCH_LIMIT = 500

/** Read dimensions once, on demand. Do not allocate page bitmaps for layout. */
internal fun PdfBook.readingHeights(progress: (Int) -> Unit): FloatArray {
    require(count in 1..PdfReadingLayout.MAX_READING_PAGES)
    return FloatArray(count) { index ->
        if (Thread.currentThread().isInterrupted) throw InterruptedException()
        val size = pageSize(index)
        require(size.width > 0 && size.height > 0)
        if ((index + 1) % 20 == 0 || index == count - 1) progress(index + 1)
        INK_PAGE_WIDTH * size.height / size.width
    }
}
