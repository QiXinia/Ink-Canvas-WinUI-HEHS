package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.features.OfficeContract
import hehs.inkcanvas.qiqi.features.PdfResultStream
import hehs.inkcanvas.qiqi.features.PdfWebRoute
import java.io.IOException
import org.junit.Assert.*
import org.junit.Test

class BoardPdfRangeTest {
    @Test fun boardSanitizerAndReaderHaveSeparateEntryPoints() {
        val root = PdfWebRoute.ORIGIN
        val board = PdfWebRoute.BOARD_ENTRY
        fun load(url: String, main: Boolean = false) = PdfWebRoute.boardAsset(url, "GET", main)
        assertEquals("pdf-fallback/board.html", load(board, true)?.name)
        assertNull(load(board))
        assertNull(load(PdfWebRoute.ENTRY, true))
        assertNull(load(PdfWebRoute.ENTRY))
        assertNull(PdfWebRoute.asset(board, "GET", true))
        for (name in listOf("pdf-lib.min.js", "pdf-editable-ink.js")) {
            assertEquals(name, load(root + name)?.name)
            assertNull(PdfWebRoute.asset(root + name, "GET", false))
            assertNull(load(root + name, true))
            assertNull(load(root + "../" + name))
            assertNull(load(root + name + "?debug"))
            assertNull(PdfWebRoute.boardAsset(root + name, "POST", false))
        }
        for (name in listOf("reader.js", "range-source.js", "secure-ink.js", "pdfjs/pdf.worker.min.mjs")) {
            assertEquals("pdf-fallback/" + name, load(root + name)?.name)
        }
        assertNull(load(root + "office.js"))
        assertNull(load(root.replace(".invalid/", ".invalid.example/") + "pdf-editable-ink.js"))
        assertNull(load("file:///sdcard/board.html", true))
    }

    @Test fun pageTransferReadsOnlyAsNeededAndNeverExceedsTheBridgeBlock() {
        val size = 2 * OfficeContract.CHUNK + 3
        val data = ByteArray(size) { (255 - it).toByte() }
        val calls = mutableListOf<Pair<Int, Int>>()
        val input = PdfResultStream(size) { offset, length ->
            calls += offset to length
            data.copyOfRange(offset, offset + length)
        }
        assertTrue(calls.isEmpty())
        assertEquals(255, input.read())
        val first = ByteArray(9)
        assertEquals(3, input.read(first, 2, 3))
        assertEquals(listOf(0 to OfficeContract.CHUNK), calls)
        assertArrayEquals(data.copyOfRange(1, 4), first.copyOfRange(2, 5))
        assertArrayEquals(data.copyOfRange(4, size), input.readBytes())
        assertEquals(-1, input.read())
        assertEquals(0, input.read(first, 8, 0))
        assertEquals(listOf(0 to OfficeContract.CHUNK, OfficeContract.CHUNK to OfficeContract.CHUNK,
            (2 * OfficeContract.CHUNK) to 3), calls)
    }

    @Test fun pageTransferRejectsMalformedRepliesBeforeStagingThem() {
        for (actual in listOf(0, 9, 11)) {
            val input = PdfResultStream(10) { _, _ -> ByteArray(actual) }
            assertThrows(IOException::class.java) { input.read(ByteArray(10)) }
        }
        val input = PdfResultStream(1) { _, _ -> error("Must not fetch invalid read") }
        assertThrows(IndexOutOfBoundsException::class.java) { input.read(ByteArray(2), 1, 2) }
    }
}
