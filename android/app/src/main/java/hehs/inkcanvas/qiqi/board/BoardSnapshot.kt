package hehs.inkcanvas.qiqi.board

import android.graphics.Bitmap
import java.io.File
import java.io.InputStream
import java.io.OutputStream
import kotlin.math.abs
import kotlin.math.max
import org.json.JSONArray

/** Immutable document handle. Saving, rendering and decoding can run off the UI thread. */
class BoardSnapshot internal constructor(
    internal val document: BoardFile,
    val revision: Long,
    private val fallback: Vec
) {
    val pageCount: Int get() = document.deck.pages.size
    val pageIndex: Int get() = document.deck.index
    val isSideBoard: Boolean get() = document.inSide

    internal fun pageOutputFrame(index: Int): Box = document.deck.pages[index].outputFrame(fallback)

    fun pageRatio(index: Int): Float {
        val frame = pageOutputFrame(index)
        return frame.width / frame.height
    }

    fun exportPageBitmap(index: Int, width: Int, height: Int, includeInk: Boolean = true): Bitmap =
        BoardRenderer().render(document.deck.pages[index], fallback, width, height, includeInk)

    internal fun rasterizedPdfInk(index: Int, toRaster: Affine): Set<String> {
        val page = document.deck.pages[index]
        val frame = pageOutputFrame(index)
        val scale = minOf(abs(toRaster.a), abs(toRaster.d))
        val items = page.ordered
        val paint = items.map { item ->
            val bounds = item.bounds.transformed(page.outputView)
            when (item) {
                is Stroke -> PdfPaintBounds(bounds, item.samples.size, occludesInk = item.samples.isNotEmpty(), group = item.group)
                is BoardObject -> PdfPaintBounds(bounds, occludesInk = !item.isPageBackground &&
                    !(item.kind == ObjectKind.IMAGE && item.opacity == 0f))
            }
        }
        val rasterized = rasterizedPdfLayers(paint, frame, max(1f, 1f / scale))
        return buildSet {
            for (position in items.indices) if (rasterized[position]) add(items[position].id)
        }
    }

    internal fun exportPdfBackground(index: Int, width: Int, height: Int, rasterInk: Set<String>, toRaster: Affine): Bitmap =
        BoardRenderer().render(document.deck.pages[index], fallback, width, height, includeInk = false,
            rasterInk = rasterInk, frameToOutput = toRaster)

    /** Use the page's export transform to align PDF annotations with the raster image. */
    internal fun transformedStrokes(index: Int, width: Float, height: Float): List<Stroke> {
        require(width.isFinite() && height.isFinite() && width > 0 && height > 0)
        val fit = Affine.fit(pageOutputFrame(index), Box(0f, 0f, width, height))
        return transformedStrokes(index, fit, emptySet())
    }

    internal fun transformedStrokes(index: Int, frameTransform: Affine, excluding: Set<String>): List<Stroke> {
        val page = document.deck.pages[index]
        val transform = page.outputView.then(frameTransform)
        return page.ordered.mapNotNull { item ->
            (item as? Stroke)?.takeUnless { it.id in excluding }?.transformed(transform)
        }
    }

    fun exportStrokes(index: Int, width: Float, height: Float): String {
        val result = JSONArray()
        for (stroke in transformedStrokes(index, width, height)) result.put(StrokeJson.write(stroke))
        return result.toString()
    }

    fun save(output: OutputStream) = BoardCodec.write(document, output)

    internal fun saveEnb(output: OutputStream, stored: Boolean = false) = writeEnb(document, fallback, output, stored)

    companion object {
        fun load(input: InputStream): BoardSnapshot = BoardSnapshot(BoardCodec.read(input), 0, Vec(1280f, 720f))

        internal fun load(input: InputStream, storage: BoardPdfStorage, verifyPdf: (File) -> Boolean): BoardSnapshot =
            BoardSnapshot(BoardCodec.read(input, storage, verifyPdf), 0, Vec(1280f, 720f))
    }
}

/** A prepared batch owns its original bytes. The view only publishes it after every page succeeds. */
class BackgroundPages private constructor(internal val pages: List<BoardPage>) {
    internal val pdfImageFallbackCount get() = pages.count { it.pageBackground?.pdfSource == null }

    companion object {
        fun prepare(images: List<ByteArray>, ink: List<String> = emptyList()): BackgroundPages {
            require(images.size in 1..MAX_PAGES && (ink.isEmpty() || ink.size == images.size))
            return preparePages(images) { index, scale ->
                val strokes = ink.getOrNull(index)
                if (strokes.isNullOrBlank()) return@preparePages emptyList()
                require(strokes.length <= BoardArchive.MAX_MANIFEST)
                val rows = JSONArray(strokes)
                require(rows.length() <= MAX_ELEMENTS)
                List(rows.length()) { StrokeJson.read(rows.getJSONObject(it)).transformed(Affine.scale(scale)) }
            }
        }

        /** Map imported ink to the same 1440-unit long edge as the locked background. */
        internal fun preparePages(
            images: List<ByteArray>, pdf: List<BoardPdfSource?> = emptyList(), ink: (Int, Float) -> List<Stroke>
        ): BackgroundPages {
            require(images.size in 1..MAX_PAGES && (pdf.isEmpty() || pdf.size == images.size))
            require(images.sumOf { it.size.toLong() } <= MAX_MEDIA) { "Imported media exceeds document budget" }
            var points = MAX_POINTS
            var elementCount = MAX_ELEMENTS - images.size
            val pages = images.mapIndexed { index, bytes ->
                val info = BoardImages.inspect(bytes)
                val scale = 1440f / max(info.size.x, info.size.y)
                val viewport = info.size * scale
                val background = BoardObject(
                    ObjectKind.IMAGE, Box(0f, 0f, viewport.x, viewport.y), data = bytes.copyOf(),
                    contentType = info.mime, name = "Page " + (index + 1), locked = true, order = 0,
                    isPageBackground = true, pdfSource = pdf.getOrNull(index),
                )
                val elements = mutableListOf<Element>(background)
                var layers = 1
                val identifiers = mutableSetOf<String>()
                for ((i, stroke) in ink(index, scale).withIndex()) {
                    points -= stroke.samples.size
                    elementCount--
                    require(points >= 0 && elementCount >= 0)
                    layers = max(layers, stroke.layer + 1)
                    val id = if (identifiers.add(stroke.id)) stroke.id else newId()
                    elements += stroke.copy(order = i + 1L, id = id)
                }
                BoardPage(elements, layers = layers, viewport = viewport, slide = BoardSlide(newId(), viewport))
            }
            return BackgroundPages(pages)
        }
    }
}
