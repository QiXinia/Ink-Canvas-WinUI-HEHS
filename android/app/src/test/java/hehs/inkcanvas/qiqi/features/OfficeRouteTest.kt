package hehs.inkcanvas.qiqi.features

import org.junit.Assert.*
import org.junit.Test

class OfficeRouteTest {
    @Test fun onlyDeclaredAssetsCanLoadInTheOfflineBrowser() {
        val root = OfficeContract.RENDERER_ORIGIN
        assertEquals("renderer.html", OfficeRoute.asset(OfficeContract.OFFICE_RENDERER_URL, "GET", true))
        for (file in OfficeContract.assets.keys) assertEquals(file, OfficeRoute.asset(root + file, "GET", false))
        for (name in listOf("", "../x2t.js", "unknown.js", "%2e%2e/renderer.js", "renderer.js?a", "assets/x2t.js")) {
            assertNull(OfficeRoute.asset(root + name, "GET", false))
        }
        assertNull(OfficeRoute.asset("file:///android_asset/renderer.html", "GET", true))
        assertNull(OfficeRoute.asset(root + "renderer.js", "GET", true))
        assertNull(OfficeRoute.asset(root + "renderer.js", "POST", false))
        assertNull(OfficeRoute.asset("https://localhost/renderer.html", "GET", true))
        assertEquals("x2t.wasm.gzip", OfficeRoute.packagedName("x2t.wasm.gz"))
        assertEquals("renderer.html", OfficeRoute.packagedName("renderer.html"))
        assertEquals("application/gzip", OfficeContract.assets["x2t.wasm.gz"])
    }

    @Test fun sixOfficeFormatsResolveByExtensionOrMimeWithoutTrustingUnknownFiles() {
        for (ext in listOf("doc", "docx", "ppt", "pptx", "pps", "ppsx")) {
            assertEquals(ext, OfficeRoute.format("第二章.version." + ext.uppercase(), "application/octet-stream"))
        }
        assertEquals("pptx", OfficeRoute.format("2026", OfficeContract.types["pptx"] + "; charset=utf-8"))
        assertEquals("pps", OfficeRoute.format("show.pps", OfficeContract.types["ppt"]))
        for (type in listOf("application/mspowerpoint", "application/powerpoint")) {
            assertTrue(type in OfficeRoute.mimeTypes)
            assertEquals("ppt", OfficeRoute.format("2026", " ${type.uppercase()} ; name=lecture"))
            assertEquals("pps", OfficeRoute.format("lecture.pps", type))
        }
        assertNull(OfficeRoute.format("sample.dat", "application/octet-stream"))
    }
}
