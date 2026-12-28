package hehs.inkcanvas.qiqi

import hehs.inkcanvas.qiqi.board.InkStyle
import hehs.inkcanvas.qiqi.board.Sample
import hehs.inkcanvas.qiqi.board.Stroke
import hehs.inkcanvas.qiqi.board.Vec
import hehs.inkcanvas.qiqi.features.OfficeContract
import hehs.inkcanvas.qiqi.features.PdfWebRoute
import org.json.JSONArray
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertThrows
import org.junit.Test

class ProtectedPdfTest {
    @Test fun isolatedRendererOnlyRoutesItsOwnPackagedAssets() {
        val entry = PdfWebRoute.ENTRY
        val app = entry.substringBeforeLast('/') + '/'
        assertEquals("pdf-fallback/reader.html", PdfWebRoute.asset(entry, "GET", true)?.name)
        assertEquals("text/javascript", PdfWebRoute.asset(app + "limits.js", "GET", false)?.type)
        assertEquals("text/javascript", PdfWebRoute.asset(app + "secure-ink.js", "GET", false)?.type)
        assertEquals("text/javascript", PdfWebRoute.asset(app + "range-source.js", "GET", false)?.type)
        assertEquals("text/javascript", PdfWebRoute.asset(app + "pdfjs/pdf.worker.min.mjs", "GET", false)?.type)
        assertEquals("application/wasm", PdfWebRoute.asset(app + "pdfjs/wasm/jbig2.wasm", "GET", false)?.type)
        assertNull(PdfWebRoute.asset(app + "pdfjs/../reader.js", "GET", false))
        assertNull(PdfWebRoute.asset(app + "pdfjs/%2e%2e/reader.js", "GET", false))
        assertNull(PdfWebRoute.asset(app + "pdfjs/wasm/quickjs-eval.wasm", "GET", false))
        assertNull(PdfWebRoute.asset(entry + "?other=1", "GET", true))
        assertNull(PdfWebRoute.asset(app + "reader.js", "GET", true))
        assertNull(PdfWebRoute.asset(entry, "POST", true))
        assertNull(PdfWebRoute.asset(entry.replace(".invalid/", ".invalid.example/"), "GET", false))
    }

    @Test fun restoresEditableInkAtTheFinalPageWithoutLosingColorOrPageUnits() {
        val last = OfficeContract.MAX_PDF_PAGES - 1
        val samples = listOf(Sample(Vec(15f, 80f)), Sample(Vec(730f, 940f)))
        val before = Stroke(samples, InkStyle(color = 0x80ffd12f.toInt(), width = 4.5f))
        val records = encodeProtectedInk(PageInkSnapshot(mapOf(last to listOf(before))), last + 1)
        assertEquals(200 * 1024 * 1024, OfficeContract.MAX_PDF_DOCUMENT - OfficeContract.MAX_PDF_REVISION)
        assertEquals(2000, last + 1)
        val reopened = decodeProtectedInk(records, last + 1).getValue(last).single()
        assertEquals(samples.map { it.copy(width = before.style.width) }, reopened.samples)
        assertEquals(before.style.color, reopened.style.color)
        assertEquals(before.style.width, reopened.style.width, 0.001f)
        assertThrows(IllegalArgumentException::class.java) { decodeProtectedInk(records, last) }
        assertThrows(IllegalArgumentException::class.java) {
            decodeProtectedInk(JSONArray("""[{"page":0,"color":4278190080,"width":3,"points":[42]}]"""), last + 1)
        }
    }

    @Test fun rangeRequestsStayWithinTheRegisteredFileAndChunkLimit() {
        val id = "9dce9223-a13d-4b92-984c-8bf407091d26"
        val prefix = PdfWebRoute.ORIGIN + "source/$id/"
        val length = OfficeContract.MAX_PDF_DOCUMENT.toLong()
        assertEquals((length - 524288) to 524288, PdfWebRoute.range(prefix + "${length - 524288}/524288", "GET", false, id, length))
        for (suffix in listOf("0/524289", "$length/1", "${length - 1}/2", "0/0", "-1/6", "0/1?x=2", "0/1/2", "../0/1")) {
            assertNull(PdfWebRoute.range(prefix + suffix, "GET", false, id, length))
        }
        assertNull(PdfWebRoute.range(prefix + "0/1", "POST", false, id, length))
        assertNull(PdfWebRoute.range(prefix + "0/1", "GET", true, id, length))
        assertNull(PdfWebRoute.range(prefix + "0/1", "GET", false, "wrong", length))
    }
}
