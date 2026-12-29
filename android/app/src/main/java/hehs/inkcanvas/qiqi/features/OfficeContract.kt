// Generated from shared/courseware/contract.json by tools/gen-courseware-contract.mjs. Do not edit.
package hehs.inkcanvas.qiqi.features

internal object OfficeContract {
    const val RENDERER_ORIGIN = "https://courseware.inkcanvas.invalid/"
    const val OFFICE_RENDERER_URL = "https://courseware.inkcanvas.invalid/renderer.html"
    const val CHUNK = 196608
    const val MAX_DOCUMENT = 50331648
    const val MAX_FRAME = 8388608
    const val MAX_PAGES = 1000
    const val MAX_PDF_DOCUMENT = 226492416
    const val MAX_PDF_PAGES = 2000
    const val MAX_PDF_REVISION = 16777216
    const val SCAN_PAGE_LIMIT = 24
    const val SCAN_PAGE_CHARS = 8388608
    const val SCAN_TEXT_LIMIT = 41943040
    const val SCAN_EDGE = 1920
    const val SCAN_MIN_CROSS = 0.002
    val scanFilters = listOf("app.scan.filter.original", "app.scan.filter.color", "app.scan.filter.mono", "modules.other.visualizer.toolbar.documentBrighten", "modules.other.visualizer.toolbar.highContrastMono", "modules.other.visualizer.toolbar.inverted")
    val types = mapOf(
        "doc" to "application/msword",
        "docx" to "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        "ppt" to "application/vnd.ms-powerpoint",
        "pptx" to "application/vnd.openxmlformats-officedocument.presentationml.presentation",
        "pps" to "application/vnd.ms-powerpoint",
        "ppsx" to "application/vnd.openxmlformats-officedocument.presentationml.slideshow"
    )
    val assets = mapOf(
        "renderer.html" to "text/html",
        "renderer.js" to "text/javascript",
        "legacy-office.js" to "text/javascript",
        "office-tiff.js" to "text/javascript",
        "office-vector.js" to "text/javascript",
        "office-math.js" to "text/javascript",
        "office-diagrams.js" to "text/javascript",
        "office-content.js" to "text/javascript",
        "office-attachments.js" to "text/javascript",
        "office-word-text.js" to "text/javascript",
        "office-word-shapes.js" to "text/javascript",
        "office-word-margins.js" to "text/javascript",
        "office-word.js" to "text/javascript",
        "office-tables.js" to "text/javascript",
        "office-drawing.js" to "text/javascript",
        "office-slides.js" to "text/javascript",
        "office-charts.js" to "text/javascript",
        "jszip.min.js" to "text/javascript",
        "pptxgen.bundle.js" to "text/javascript",
        "msgpack.min.js" to "text/javascript",
        "uink.js" to "text/javascript",
        "scan-contract.js" to "text/javascript",
        "paper-scan.js" to "text/javascript",
        "pdf-lib.min.js" to "text/javascript",
        "pdf-editable-ink.js" to "text/javascript",
        "ggb-import.js" to "text/javascript",
        "chart.umd.js" to "text/javascript",
        "pptxviewjs.min.js" to "text/javascript",
        "docx-preview.min.js" to "text/javascript",
        "html2canvas.min.js" to "text/javascript",
        "x2t.js" to "text/javascript",
        "x2t.wasm.gz" to "application/gzip"
    )
    val methods = setOf(
        "begin",
        "append",
        "open",
        "page",
        "textPage",
        "findText",
        "attachmentText",
        "media",
        "fingerprints",
        "paragraphs",
        "wordXml",
        "replaceParagraph",
        "wordFile",
        "createSlides",
        "writeGgb",
        "readGgb",
        "readUink",
        "stageUinkResources",
        "writeUink",
        "openScan",
        "renderScan",
        "scanPdf",
        "scanImage",
        "closeScan",
        "pdfInk",
        "stripPdfInk",
        "takeBoardPdfPage",
        "status",
        "take",
        "clearResult",
        "commit",
        "discard",
        "close"
    )
}
