package hehs.inkcanvas.qiqi

import android.graphics.Bitmap
import android.graphics.Color
import hehs.inkcanvas.qiqi.board.BoardFile
import hehs.inkcanvas.qiqi.board.BoardPage
import hehs.inkcanvas.qiqi.board.BoardPdfReference
import hehs.inkcanvas.qiqi.board.BoardPdfStorage
import hehs.inkcanvas.qiqi.board.BoardSnapshot
import hehs.inkcanvas.qiqi.board.Deck
import hehs.inkcanvas.qiqi.board.InkStyle
import hehs.inkcanvas.qiqi.board.Sample
import hehs.inkcanvas.qiqi.board.Stroke
import hehs.inkcanvas.qiqi.board.Vec
import java.io.ByteArrayOutputStream
import org.junit.Assert.*
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35])
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class PdfImportImageFallbackTest {
    @get:Rule val files = TemporaryFolder()

    @Test fun imageFallbackCountsOnlyRequestedPagesAndLeavesTheirEditableInk() {
        val stroke = Stroke(listOf(Sample(Vec(22f, 36f), pressure = .48f, width = 4f, time = 17L, hasPressure = true)), InkStyle())
        val ink = PageInkSnapshot(mapOf(15 to listOf(stroke.copy(id = "other")), 1999 to listOf(stroke)))
        val selected = PdfSlot(1999)
        val rendered = mutableListOf<Int>()
        val progress = mutableListOf<Int>()
        val result = preparePdfBoardPages(listOf(selected), ink, progress::add) { index, _ ->
            rendered += index
            preview()
        }
        assertEquals(listOf(1999), rendered)
        assertEquals(listOf(1), progress)
        assertEquals(1, result.pdfImageFallbackCount)
        val page = result.pages.single()
        val image = requireNotNull(page.pageBackground)
        assertTrue(image.locked)
        assertNull(image.pdfSource)
        val editable = page.elements.filterIsInstance<Stroke>().single()
        assertEquals(stroke.id, editable.id)
        assertEquals(stroke.samples.single().pressure, editable.samples.single().pressure, 0f)
        assertTrue(editable.samples.single().hasPressure)
        assertEquals(stroke.samples.single().time, editable.samples.single().time)
    }

    @Test fun mixedImportsCountTheirActualMissingAttachmentsAfterRotationAndDeduplication() {
        val size = Vec(80f, 120f)
        val board = BoardSnapshot(BoardFile(Deck(listOf(BoardPage(viewport = size)))), 0L, size)
        val bytes = ByteArrayOutputStream().also { board.writeDocument(OutputKind.PDF, it) }.toByteArray()
        assertTrue(bytes.isNotEmpty())
        val storage = BoardPdfStorage.inAppFiles(files.newFolder())
        val source = requireNotNull(storage.stage(bytes.inputStream(), bytes.size)?.use { staged ->
            storage.validate(staged, staged.reference) { true }
        })
        val ink = PageInkSnapshot(emptyMap())
        val selected = listOf(PdfSlot(7), PdfSlot(81, 1), PdfSlot(114))
        val mixed = preparePdfBoardPages(selected, ink, {}, pdf = { if (it.source == 81) null else source }) { _, _ -> preview() }
        assertEquals(listOf<BoardPdfReference?>(source.reference, null, source.reference),
            mixed.pages.map { it.pageBackground?.pdfSource?.reference })
        assertEquals(1, mixed.pdfImageFallbackCount)
        assertTrue(mixed.pages[1].viewport.x > mixed.pages[1].viewport.y)
        val vectorOnly = preparePdfBoardPages(listOf(selected.first()), ink, {}, pdf = { source }) { _, _ -> preview() }
        assertEquals(0, vectorOnly.pdfImageFallbackCount)
    }

    private fun preview() = Bitmap.createBitmap(80, 120, Bitmap.Config.ARGB_8888).apply { eraseColor(Color.WHITE) }
}
