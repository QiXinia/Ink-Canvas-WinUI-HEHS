package hehs.inkcanvas.qiqi.board

import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Path
import android.graphics.RectF
import android.text.Layout
import android.text.StaticLayout
import android.text.TextPaint
import android.util.LruCache
import kotlin.math.floor
import kotlin.math.max
import kotlin.math.roundToInt
import org.json.JSONObject

internal fun Box.rectF() = RectF(left, top, right, bottom)

internal class BoardRenderer(onPdfTile: (() -> Unit)? = null) {
    // Screen annotations reuse the pen engine without painting a whiteboard over other apps.
    var transparentPaper = false
    val ink = InkPainter()
    private val textures = TextureCache()
    private val pdfTiles = onPdfTile?.let(::BoardPdfTiles)
    private val layouts = LruCache<String, Pair<BoardObject, StaticLayout>>(80)
    private val formulas = LruCache<String, Pair<BoardObject, FormulaDrawing>>(48)
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG or Paint.FILTER_BITMAP_FLAG)

    fun clear() {
        textures.clear()
        pdfTiles?.clear()
        layouts.evictAll()
        formulas.evictAll()
        ink.clear()
    }

    fun render(page: BoardPage, fallback: Vec, width: Int, height: Int, includeInk: Boolean,
               rasterInk: Set<String> = emptySet(), frameToOutput: Affine? = null): Bitmap {
        require(width in 1..8192 && height in 1..8192 && width.toLong() * height <= 16_777_216L) {
            "Requested export dimensions exceed the bitmap limit"
        }
        val bitmap = Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888)
        val target = Box(0f, 0f, width.toFloat(), height.toFloat())
        val frame = page.outputFrame(fallback)
        val fit = frameToOutput ?: Affine.fit(frame, target)
        val canvas = Canvas(bitmap)
        canvas.drawColor(color(page.paper))
        canvas.clipRect(frame.transformed(fit).rectF())
        draw(canvas, page, page.outputView.then(fit), includeInk,
            boardClip = frame.transformed(page.outputView.inverse()), rasterInk = rasterInk)
        return bitmap
    }

    fun draw(canvas: Canvas, page: BoardPage, matrix: Affine, includeInk: Boolean = true,
             selected: Set<String> = emptySet(), delta: Affine = Affine.IDENTITY,
             preview: SmartScriptPreview.Frame? = null, boardClip: Box? = null, rasterInk: Set<String> = emptySet(),
             showSelectionTint: Boolean = false) {
        val saved = canvas.save()
        val tiles = pdfTiles.takeIf { boardClip == null }
        if (!transparentPaper) canvas.drawColor(color(page.paper))
        val viewport = boardClip ?: Box(0f, 0f, canvas.width.toFloat(), canvas.height.toFloat()).transformed(matrix.inverse())
        if (tiles != null) tiles.begin(page.ordered.count { item ->
            if (item !is BoardObject || item.pdfSource == null || item.opacity <= 0f) false
            else (if (item.id in selected) item.bounds.transformed(delta) else item.bounds).intersects(viewport)
        })
        canvas.concat(matrix.androidMatrix())
        if (!transparentPaper) pattern(canvas, page, viewport, matrix.scale)
        var formulaPaper: Int? = color(page.paper)
        for (item in page.ordered) {
            if (!includeInk && item is Stroke && item.id !in rasterInk) continue
            val active = item.id in selected
            val transform = if (active) delta else Affine.IDENTITY
            val tint = if (active && showSelectionTint) 0x702563eb else 0
            val inkBounds = (item as? Stroke)?.let { preview?.bounds?.invoke(it) } ?: item.bounds
            val bounds = if (transform == Affine.IDENTITY) inkBounds else inkBounds.transformed(transform)
            if (!bounds.inflated(25f).intersects(viewport)) continue
            val depth = canvas.save()
            if (transform != Affine.IDENTITY) canvas.concat(transform.androidMatrix())
            when (item) {
                is Stroke -> {
                    val samples = preview?.samples?.invoke(item)
                    if (samples == null) ink.draw(canvas, item, tint) else ink.drawMorphed(canvas, item, samples, tint)
                }
                is BoardObject -> {
                    canvas.concat(item.transform.androidMatrix())
                    when (item.kind) {
                        ObjectKind.FORMULA -> formula(canvas, item, formulaPaper)
                        ObjectKind.TEXT -> text(canvas, item)
                        else -> {
                            media(canvas, item) { source, image ->
                                if (tiles == null) false else {
                                    val placement = item.transform.then(transform)
                                    tiles.draw(canvas, source, image, item.rect, placement.then(matrix),
                                        viewport.transformed(placement.inverse()), paint)
                                }
                            }
                            if (item.locked) formulaPaper = null
                        }
                    }
                    if (tint != 0) {
                        paint.style = Paint.Style.STROKE
                        paint.strokeWidth = 3f / item.transform.then(transform).then(matrix).scale.coerceAtLeast(.05f)
                        paint.color = tint
                        canvas.drawRect(item.rect.rectF(), paint)
                        paint.style = Paint.Style.FILL
                    }
                }
            }
            canvas.restoreToCount(depth)
        }
        canvas.restoreToCount(saved)
        tiles?.end()
    }

    private inline fun media(canvas: Canvas, item: BoardObject, drawPdf: (BoardPdfSource, Bitmap) -> Boolean) {
        val video = item.kind == ObjectKind.VIDEO
        if (!video && item.opacity == 0f) return
        val image = textures.bitmap(if (video) item.poster else item.data)
        val rect = item.rect.rectF()
        paint.style = Paint.Style.FILL
        if (image != null) {
            paint.alpha = (item.opacity * 255).roundToInt()
            val source = item.pdfSource
            if (source == null || !drawPdf(source, image)) canvas.drawBitmap(image, null, rect, paint)
            paint.alpha = 255
        } else {
            paint.color = 0xffe8edf3.toInt()
            canvas.drawRect(rect, paint)
            paint.color = 0xff3c4e64.toInt()
            paint.textSize = minOf(18f, rect.width() / max(3, item.name.length))
            canvas.drawText(item.name, rect.left + 2f, rect.centerY(), paint)
        }
        if (video) {
            val radius = minOf(rect.width(), rect.height()) * .13f
            val x = rect.centerX()
            val y = rect.centerY()
            paint.color = 0x99000000.toInt()
            canvas.drawCircle(x, y, radius, paint)
            paint.color = Color.WHITE
            val triangle = Path().apply {
                moveTo(x - radius * .28f, y - radius * .48f)
                lineTo(x + radius * .54f, y)
                lineTo(x - radius * .28f, y + radius * .48f)
                close()
            }
            canvas.drawPath(triangle, paint)
        }
    }

    private fun formula(canvas: Canvas, item: BoardObject, paper: Int?) {
        val drawing = formulas.get(item.id)?.takeIf { it.first === item }?.second
            ?: FormulaDrawing(item.text, item.textSize, item.color).also { formulas.put(item.id, item to it) }
        drawing.draw(canvas, item.rect.rectF(), paper = paper)
    }

    private fun text(canvas: Canvas, item: BoardObject) {
        val layout = layouts.get(item.id)?.takeIf { it.first === item }?.second ?: makeLayout(item).also {
            layouts.put(item.id, item to it)
        }
        canvas.clipRect(item.rect.rectF())
        canvas.translate(item.rect.left, item.rect.top)
        layout.draw(canvas)
    }

    private fun makeLayout(item: BoardObject): StaticLayout {
        val extras = item.attributes?.let { JSONObject(it) }
        val title = extras?.text("Title").orEmpty()
        val author = listOfNotNull(extras?.text("Dynasty"), extras?.text("Author"))
            .filter { it.isNotBlank() }.joinToString(" ")
        val content = listOf(title, author, item.text).filter { it.isNotBlank() }.joinToString("\n")
        val style = TextPaint(Paint.ANTI_ALIAS_FLAG).apply {
            color = item.color
            textSize = item.textSize
        }
        val alignment = when (extras?.text("Align")?.lowercase()) {
            "center" -> Layout.Alignment.ALIGN_CENTER
            "right" -> Layout.Alignment.ALIGN_OPPOSITE
            else -> Layout.Alignment.ALIGN_NORMAL
        }
        return StaticLayout.Builder.obtain(content, 0, content.length, style,
            item.rect.width.roundToInt().coerceIn(1, 20_000))
            .setAlignment(alignment)
            .setIncludePad(false)
            .setLineSpacing(0f, extras?.numeric("LineHeight", 1.35f)?.coerceIn(.8f, 3f) ?: 1.35f)
            .build()
    }

    private fun color(paper: BoardBackground): Int = when (paper) {
        BoardBackground.BLACK -> 0xff17191d.toInt()
        BoardBackground.GREEN -> 0xff153f36.toInt()
        BoardBackground.CREAM -> 0xfffff6dc.toInt()
        else -> Color.WHITE
    }

    private fun pattern(canvas: Canvas, page: BoardPage, viewport: Box, scale: Float) {
        val paper = page.paper
        if (paper != BoardBackground.GRID && paper != BoardBackground.RULED &&
            paper != BoardBackground.DOTS && paper != BoardBackground.COORDINATE) return
        var step = page.spacing
        while (step * scale < 12f || viewport.width / step > 400f || viewport.height / step > 400f) step *= 2
        val x0 = floor(viewport.left / step) * step
        val y0 = floor(viewport.top / step) * step
        val nx = ((viewport.right - x0) / step).toInt().coerceIn(0, 402)
        val ny = ((viewport.bottom - y0) / step).toInt().coerceIn(0, 402)
        paint.color = 0xffdae5f0.toInt()
        paint.strokeWidth = 1f / scale
        paint.style = Paint.Style.STROKE
        if (paper == BoardBackground.DOTS) {
            paint.strokeWidth = 2.7f / scale
            paint.strokeCap = Paint.Cap.ROUND
            paint.color = 0xffa9bfd6.toInt()
            val row = FloatArray(2 * (nx + 1))
            for (i in 0..nx) row[i * 2] = x0 + i * step
            for (j in 0..ny) {
                for (i in 0..nx) row[i * 2 + 1] = y0 + j * step
                canvas.drawPoints(row, paint)
            }
            paint.strokeCap = Paint.Cap.BUTT
            return
        }
        if (paper != BoardBackground.RULED) for (i in 0..nx) {
            val x = x0 + i * step
            canvas.drawLine(x, viewport.top, x, viewport.bottom, paint)
        }
        for (i in 0..ny) {
            val y = y0 + i * step
            canvas.drawLine(viewport.left, y, viewport.right, y, paint)
        }
        if (paper == BoardBackground.COORDINATE) {
            val center = (page.slide?.size ?: page.viewport) * .5f
            paint.strokeWidth = 2f / scale
            paint.color = 0xff52677e.toInt()
            canvas.drawLine(center.x, viewport.top, center.x, viewport.bottom, paint)
            canvas.drawLine(viewport.left, center.y, viewport.right, center.y, paint)
        }
    }
}
