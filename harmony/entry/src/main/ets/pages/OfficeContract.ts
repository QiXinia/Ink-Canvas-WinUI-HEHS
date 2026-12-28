// Generated from shared/courseware/contract.json by tools/gen-courseware-contract.mjs. Do not edit.
export const RENDERER_ORIGIN = "https://courseware.inkcanvas.invalid/";
export const OFFICE_RENDERER_URL = "https://courseware.inkcanvas.invalid/renderer.html";
export const CHUNK = 196608;
export const MAX_DOCUMENT = 50331648;
export const MAX_FRAME = 8388608;
export const MAX_PAGES = 1000;
export const MAX_PDF_DOCUMENT = 226492416;
export const MAX_PDF_PAGES = 2000;
export const MAX_PDF_REVISION = 16777216;
export const SCAN_PAGE_LIMIT = 24;
export const SCAN_PAGE_CHARS = 8388608;
export const SCAN_TEXT_LIMIT = 41943040;
export const SCAN_EDGE = 1920;
export const SCAN_MIN_CROSS = 0.002;
export const SCAN_FILTERS: string[] = ["app.scan.filter.original","app.scan.filter.color","app.scan.filter.mono","modules.other.visualizer.toolbar.documentBrighten","modules.other.visualizer.toolbar.highContrastMono","modules.other.visualizer.toolbar.inverted"];
export const OFFICE_TYPES: string[] = ["doc","docx","ppt","pptx","pps","ppsx"];
export const OPEN_DOCUMENT_TYPES: Map<string, string> = new Map([
  ["com.microsoft.word.doc","doc"],
  ["org.openxmlformats.wordprocessingml.document","docx"],
  ["com.microsoft.powerpoint.ppt","ppt"],
  ["org.openxmlformats.presentationml.presentation","pptx"],
  ["com.microsoft.powerpoint.pps","pps"],
  ["org.openxmlformats.presentationml.slideshow","ppsx"],
  ["com.adobe.pdf","pdf"],
  ["application/msword","doc"],
  ["application/vnd.openxmlformats-officedocument.wordprocessingml.document","docx"],
  ["application/vnd.ms-powerpoint","ppt"],
  ["application/vnd.openxmlformats-officedocument.presentationml.presentation","pptx"],
  ["application/vnd.openxmlformats-officedocument.presentationml.slideshow","ppsx"],
  ["application/pdf","pdf"]
]);
export const RENDERER_ASSETS: Map<string, string> = new Map([
  ["renderer.html","text/html"],
  ["renderer.js","text/javascript"],
  ["legacy-office.js","text/javascript"],
  ["office-tiff.js","text/javascript"],
  ["office-vector.js","text/javascript"],
  ["office-math.js","text/javascript"],
  ["office-diagrams.js","text/javascript"],
  ["office-content.js","text/javascript"],
  ["office-attachments.js","text/javascript"],
  ["office-word-text.js","text/javascript"],
  ["office-word-shapes.js","text/javascript"],
  ["office-word-margins.js","text/javascript"],
  ["office-word.js","text/javascript"],
  ["office-tables.js","text/javascript"],
  ["office-drawing.js","text/javascript"],
  ["office-slides.js","text/javascript"],
  ["office-charts.js","text/javascript"],
  ["jszip.min.js","text/javascript"],
  ["pptxgen.bundle.js","text/javascript"],
  ["msgpack.min.js","text/javascript"],
  ["uink.js","text/javascript"],
  ["scan-contract.js","text/javascript"],
  ["paper-scan.js","text/javascript"],
  ["pdf-lib.min.js","text/javascript"],
  ["pdf-editable-ink.js","text/javascript"],
  ["ggb-import.js","text/javascript"],
  ["chart.umd.js","text/javascript"],
  ["pptxviewjs.min.js","text/javascript"],
  ["docx-preview.min.js","text/javascript"],
  ["html2canvas.min.js","text/javascript"],
  ["x2t.js","text/javascript"],
  ["x2t.wasm.gz","application/gzip"]
]);
