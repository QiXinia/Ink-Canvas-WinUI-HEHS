package hehs.inkcanvas.qiqi.features

import org.json.JSONArray
import org.junit.Assert.*
import org.junit.Test
import java.util.Base64

class ScanSessionTest {
    private val sample = ScanPage("/9j/AA==", 320, 240)

    @Test fun quadrilateralClampsSourceCoordinatesAndRejectsCrossings() {
        assertTrue(validSheet(fullSheet))
        assertFalse(validSheet(fullSheet.dropLast(1)))
        assertFalse(validSheet(listOf(Double.NaN) + fullSheet.drop(1)))
        assertEquals(fullSheet, moveCorner(fullSheet, 0, -.02, -.04))
        assertSame(fullSheet, moveCorner(fullSheet, 0, .85, .95))
        assertFalse(validSheet(moveCorner(fullSheet, 0, .85, .95, marking = true)))
        assertEquals(listOf(.1, .2), moveCorner(fullSheet, 0, .1, .2).take(2))
    }

    @Test fun galleryCorrectionReplacesOnlyTheSelectedSlotAtCapacity() {
        val book = ScanBook()
        repeat(OfficeContract.SCAN_PAGE_LIMIT) { book.save(sample) }
        val prior = book.pages
        assertThrows(OfficeSizeException::class.java) { book.save(sample) }
        assertSame(prior, book.pages)
        val portrait = sample.copy(width = 180)
        book.save(portrait, 3)
        assertEquals(3, book.selected)
        assertSame(portrait, book.pages[3])
        assertSame(sample, book.pages[4])
        book.move(0)
        assertSame(portrait, book.pages.first())
        book.delete()
        assertSame(sample, book.pages.first())
        assertEquals(0, book.selected)
        book.clear()
        assertEquals(-1, book.selected)
    }

    @Test fun comparisonWrapsAndSwapsPreviouslyChosenSlots() {
        val picks = comparisonPages(5, 4, 4)
        assertEquals(listOf(4, 0, 1, 2), picks)
        assertEquals(listOf(1, 0, 4, 2), selectComparisonPage(picks, 0, 1, 5))
        assertEquals(listOf(4, 3, 1, 2), selectComparisonPage(picks, 1, 3, 5))
        assertSame(picks, selectComparisonPage(picks, 0, 7, 5))
        assertTrue(comparisonPages(3, 1, 4).isEmpty())
        assertTrue(comparisonPages(3, 1, 3).isEmpty())
    }

    @Test fun malformedFramesAndEditsAreRefusedLocally() {
        assertThrows(IllegalArgumentException::class.java) { ScanPage("PNG", 320, 240) }
        assertThrows(IllegalArgumentException::class.java) { ScanPage("/9j/\"abc", 320, 240) }
        assertThrows(IllegalArgumentException::class.java) { ScanPage("/9j/", 1921, 240) }
        assertThrows(IllegalArgumentException::class.java) { Correction(fullSheet, 6) }
        assertThrows(IllegalArgumentException::class.java) { Correction(fullSheet, 1, 4) }
    }

    @Test fun transferUsesExactByteLengthsAndOrderedGalleryForBothExports() {
        var transfer = ByteArray(0)
        var lastArgs = listOf<Any>()
        val port = object : OfficeTransport {
            override fun call(method: String, vararg args: Any) = error(method)
            override fun request(method: String, vararg args: Any, maxChars: Int): Any {
                lastArgs = args.toList()
                return when {
                    method == "scanPdf" -> Base64.getEncoder().encodeToString("%PDF-1.7".toByteArray())
                    method == "scanImage" && args[0] == true -> JSONArray().put("iVBORw0KGgo=")
                    method in setOf("scanImage", "openScan", "renderScan") ->
                        JSONArray().put(sample.encoded).put(320).put(240).put(JSONArray(fullSheet))
                    else -> error(method)
                }
            }
        }
        val scan = ScanSession(port) { input, length ->
            transfer = input.readBytes()
            assertEquals(length, transfer.size.toLong())
        }
        assertEquals(sample, scan.open(byteArrayOf(7, 8)))
        assertArrayEquals(byteArrayOf(7, 8), transfer)
        assertEquals(sample, scan.render(Correction(fullSheet, 5, 1, true)))
        assertArrayEquals(fullSheet.toDoubleArray(), lastArgs.first() as DoubleArray, 0.0)
        assertEquals(listOf(5, 1, true), lastArgs.drop(1))
        val pages = listOf(sample.copy(encoded = "/9j/AQ=="), sample)
        assertEquals(sample, scan.compare(pages))
        assertEquals(pages.map { it.encoded }, JSONArray(String(transfer)).let { listOf(it.getString(0), it.getString(1)) })
        assertEquals(8, scan.png(pages).size)
        assertEquals("%PDF-1.7", String(scan.pdf(pages)))
        assertThrows(IllegalArgumentException::class.java) { scan.compare(pages.take(1)) }
        assertThrows(OfficeSizeException::class.java) { scan.pdf(emptyList()) }
    }
}
