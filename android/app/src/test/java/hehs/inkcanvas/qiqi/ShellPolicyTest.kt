package hehs.inkcanvas.qiqi

import org.junit.Assert.*
import org.junit.Test
import java.io.ByteArrayOutputStream
import java.util.Locale

class ShellPolicyTest {
    @Test fun mobileAndTabletAffordancesFollowUsableWindowNotDeviceType() {
        val portrait = BoardLayout.forSize(360, 720)
        assertEquals(CanvasLayout.PHONE, portrait.mode)
        assertTrue(portrait.barCapacity >= 6)
        val landscape = BoardLayout.forSize(780, 320)
        assertTrue(landscape.side)
        assertTrue(landscape.barCapacity >= 6)
        assertTrue(BoardLayout.forSize(800, 1200).tablet)
        assertTrue(BoardLayout.forSize(1320, 760).wide)
        for (width in 240..1400 step 29) for (height in 235..1110 step 41) {
            val layout = BoardLayout.forSize(width, height)
            assertTrue(layout.panelWidth <= width - layout.margin * 2)
            assertTrue(layout.button >= 48)
            assertTrue(layout.barCapacity * layout.button + layout.margin * 2 + 12 <=
                if (layout.side) height else width)
        }
    }

    @Test fun selectedPageOrderDuplicatesAndInvalidUserInput() {
        assertEquals(listOf(4, 3, 2, 7, 0), pageRange("5-3，8、3；1", 8, 5))
        assertEquals(listOf(0, 1, 2, 3), pageRange("1 至 4", 4, 4))
        assertEquals(listOf(2, 0), pageRange("3,3,1", 3, 2))
        assertEquals(listOf(0, 1, 2, 4, 6), pageRange("١−٣،٥؛٧", 7, 7))
        assertEquals(listOf(3, 1, 2), pageRange("४、２－𝟛", 4, 3))
        for (bad in listOf("", ",", "1,", "0", "1-8", "-2", "6..2", "1x", "1+2", "1-2-3")) {
            assertThrows(IllegalArgumentException::class.java) { pageRange(bad, 6, 6) }
        }
        assertThrows(PageLimitException::class.java) { pageRange("1-2000000000", Int.MAX_VALUE, 99) }
        assertThrows(PageLimitException::class.java) { pageRange("1", 1, 0) }
    }

    @Test fun documentImageSizesPreserveAspectWithoutTwoLongEdges() {
        assertEquals(RasterSize(1000, 2000), rasterSize(0.5f, 2000))
        assertEquals(RasterSize(1600, 900), rasterSize(16f / 9f, 1600))
        assertEquals(RasterSize(2048, 1), rasterSize(1e7f, 2048))
        assertThrows(IllegalArgumentException::class.java) { rasterSize(Float.NaN, 1024) }
        assertThrows(IllegalArgumentException::class.java) { rasterSize(-1f, 1024) }
    }

    @Test fun streamingPdfKeepsRealByteOffsetsAndPerPageDimensions() {
        val output = ByteArrayOutputStream()
        val pdf = RasterPdfWriter(output, 2)
        pdf.addPage(RasterSize(640, 320), byteArrayOf(0, 13, -1, -2, 42))
        assertThrows(IllegalStateException::class.java) { pdf.finish() }
        pdf.addPage(RasterSize(320, 640), ByteArray(100) { it.toByte() })
        pdf.finish()
        val data = output.toString("ISO-8859-1")
        assertTrue(data.startsWith("%PDF-1.4"))
        assertTrue(data.contains("/MediaBox [0 0 792 396]"))
        assertTrue(data.contains("/MediaBox [0 0 396 792]"))
        assertTrue(data.contains("/Kids [3 0 R 6 0 R]"))
        val xref = data.substringAfter("startxref\n").substringBefore('\n').toInt()
        val table = data.substring(xref).lines()
        assertEquals("xref", table[0])
        assertEquals("0 9", table[1])
        for (id in 1..8) {
            val offset = table[id + 2].take(10).toInt()
            assertTrue(data.startsWith("$id 0 obj\n", offset))
        }
        assertThrows(IllegalStateException::class.java) { pdf.finish() }
    }

    @Test fun languageRegionsAndScriptsMatchExistingCatalog() {
        val available = listOf("en-US", "en-GB", "zh-Hans", "zh-Hant-HK", "zh-Hant-TW",
            "es-ES", "es-419", "ar", "id-ID")
        fun match(tag: String) = matchLanguage(Locale.forLanguageTag(tag), available)
        assertEquals("zh-Hant-HK", match("zh-MO"))
        assertEquals("zh-Hant-TW", match("zh-Hant"))
        assertEquals("zh-Hans", match("zh-SG"))
        assertEquals("en-GB", match("en-GB"))
        assertEquals("es-419", match("es-MX"))
        assertEquals("id-ID", match("in-ID"))
        assertEquals("ar", match("ar-EG"))
        assertEquals("en-US", match("xx"))
    }
}
