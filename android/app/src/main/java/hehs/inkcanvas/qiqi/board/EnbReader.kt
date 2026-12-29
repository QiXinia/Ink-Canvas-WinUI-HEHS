package hehs.inkcanvas.qiqi.board

import java.io.File
import java.util.zip.ZipEntry

internal const val ENB_MIME = "application/vnd.inkcanvas.enb"
private val slidePath = Regex("slides/slide_([0-9]+)[.]xml")

internal fun readEnb(file: File): BoardSnapshot {
    require(file.length() in 1L..ENB_MAX_ARCHIVE.toLong()) { "Invalid ENB archive size" }
    EnbArchive(file).use { archive ->
        val slides = sortedMapOf<Int, ZipEntry>()
        for ((name, entry) in archive.entries) {
            val number = slidePath.matchEntire(name)?.groupValues?.get(1) ?: continue
            if (entry.isDirectory) continue
            val index = requireNotNull(number.toIntOrNull()) { "Invalid ENB slide index" }
            require(slides.put(index, entry) == null) { "Duplicate ENB slide index" }
        }
        require(slides.size in 1..MAX_PAGES) { "Invalid ENB page count" }
        var fallbackIds = emptyList<String>()
        archive.entries["board.xml"]?.let { entry ->
            readEnbPackage(archive.read(entry, ENB_MAX_XML), "Board", data = { fields ->
                fallbackIds = fields["Slides"].orEmpty().split(';', limit = MAX_PAGES + 1)
            })
        }
        val decoder = EnbPages(archive)
        val pages = slides.values.mapIndexed { index, entry ->
            decoder.page(archive.read(entry, ENB_MAX_XML), fallbackIds.getOrNull(index).orEmpty())
        }
        return BoardSnapshot(BoardFile(main = Deck(pages)), 0L, Vec(1920f, 1080f))
    }
}

private class EnbPages(private val archive: EnbArchive) {
    private data class Image(val name: String, val bytes: ByteArray, val mime: String)
    private val images = HashMap<String, Image>()
    private val usedIds = HashSet<String>()
    private var remainingPoints = MAX_POINTS
    private var remainingElements = MAX_ELEMENTS
    private var remainingMedia = MAX_MEDIA
    private var remainingPackages = MAX_ELEMENTS

    fun page(xml: ByteArray, fallbackId: String): BoardPage {
        var size = Vec(1920f, 1080f)
        var paper = BoardBackground.WHITE
        var id: String? = null
        val elements = ArrayList<Element>()
        var order = 0L
        fun add(item: Element) {
            require(--remainingElements >= 0) { "Too many ENB elements" }
            elements += item
        }
        readEnbPackage(xml, "Slide", data = { fields ->
            val candidate = enbSlideId(fields["Id"].orEmpty()) ?: enbSlideId(fallbackId)
            id = candidate?.takeIf(usedIds::add) ?: newId().also { usedIds.add(it) }
            size = Vec(enbDimension(fields["Width"], 1920f), enbDimension(fields["Height"], 1080f))
            if (fields["BackgroundType"].equals("ImageBrush", true)) {
                picture(fields["Res_BackgroundImage"], size, Affine.IDENTITY, order, pageBackground = true)?.let(::add)
            } else paper = enbPaper(enbColor(fields["BackgroundValue"]))
        }, element = { type, fields ->
            if (Thread.currentThread().isInterrupted) throw InterruptedException()
            require(--remainingPackages >= 0) { "Too many ENB packages" }
            order++
            if (type == "Picture") {
                val extent = Vec(enbDimension(fields["BitmapWidth"], 0f), enbDimension(fields["BitmapHeight"], 0f))
                picture(fields["Res_SourcePath"], extent, enbMatrix(fields["Transform"]), order)?.let(::add)
            } else if (type == "Ink") {
                val style = fields.inkStyle()
                val samples = enbSamples(fields["Points"], style.width, remainingPoints, true)
                if (samples.isNotEmpty()) {
                    remainingPoints -= samples.size
                    add(Stroke(samples, style, order = order))
                }
            } else if (type in enbShapeTypes) {
                val style = fields.inkStyle().copy(highlighter = false)
                val paths = enbShapePaths(type, fields, style.width, remainingPoints, remainingElements)
                val group = if (paths.isEmpty()) null else newId()
                for (path in paths) {
                    require(path.size <= remainingPoints && path.all(Vec::valid)) { "Invalid ENB shape points" }
                    remainingPoints -= path.size
                    add(Stroke(shapeSamples(path, style.width), style, shape = true, order = order,
                        source = ShapeSource(checkNotNull(group), "enb-shape", type)))
                }
            }
        })
        val page = BoardPage(elements, paper = paper, slide = BoardSlide(checkNotNull(id), size))
        val paperFrame = page.frame(size)
        val extent = page.outputFrame(size)
        val view = if (extent == paperFrame) Affine.IDENTITY else Affine.fit(extent, paperFrame)
        return page.copy(view = view.takeIf(Affine::valid) ?: Affine.IDENTITY)
    }

    private fun picture(rawPath: String?, size: Vec, transform: Affine, order: Long, pageBackground: Boolean = false): BoardObject? {
        if (rawPath.isNullOrBlank() || size.x <= 0f || size.y <= 0f) return null
        val path = enbPath(rawPath.trim()) ?: error("Invalid ENB image path")
        val resource = if (path.startsWith("resources/")) path else "resources/$path"
        val entry = archive.entries[resource] ?: archive.entries[path] ?: return null
        val mime = enbImageMime(path.substringAfterLast('.', "")) ?: return null
        val key = enbPath(entry.name) ?: error("Invalid ENB image entry")
        require(entry.size <= remainingMedia) { "Too much ENB image data" }
        val image = images.getOrPut(key) {
            val bytes = archive.read(entry, ENB_MAX_IMAGE)
            require(enbImageSignature(bytes, mime)) { "Invalid ENB bitmap" }
            BoardImages.inspect(bytes)
            Image(entry.name.substringAfterLast('/').substringAfterLast('\\'), bytes, mime)
        }
        remainingMedia -= image.bytes.size
        val rect = Box(0f, 0f, size.x, size.y)
        require(rect.corners().all { transform(it).valid() }) { "Invalid ENB image placement" }
        return BoardObject(ObjectKind.IMAGE, rect, transform, data = image.bytes, contentType = image.mime,
            name = image.name, locked = pageBackground, order = order, isPageBackground = pageBackground)
    }
}

/** Read one point record at a time. A long points field need not allocate a list of substrings. */
internal fun enbSamples(raw: String?, width: Float, limit: Int, pressure: Boolean): List<Sample> {
    if (raw.isNullOrBlank()) return emptyList()
    val points = ArrayList<Sample>()
    var start = 0
    while (start < raw.length) {
        val end = raw.indexOf(';', start).takeIf { it >= 0 } ?: raw.length
        if (end - start in 3..160) {
            val sample = enbPoint(raw.substring(start, end), width, pressure)
            if (sample != null) {
                require(points.size < limit) { "Too many ENB ink points" }
                points.add(sample.copy(time = points.size.toLong()))
            }
        }
        start = end + 1
    }
    return points
}

internal fun enbPoint(raw: String?, width: Float, pressure: Boolean): Sample? {
    if (raw.isNullOrBlank() || raw.length > 160) return null
    val parts = raw.split(',', limit = 4)
    val x = parts.getOrNull(0)?.trim()?.toFloatOrNull() ?: return null
    val y = parts.getOrNull(1)?.trim()?.toFloatOrNull() ?: return null
    val pos = Vec(x, y)
    if (!pos.valid()) return null
    val force = if (pressure) parts.getOrNull(2)?.trim()?.toFloatOrNull()?.takeIf(Float::isFinite) else null
    return Sample(pos, force?.coerceIn(0f, 1f) ?: .5f, width, hasPressure = pressure)
}

private fun enbDimension(value: String?, fallback: Float): Float =
    value?.trim()?.toFloatOrNull()?.takeIf { it in 1f..100_000f } ?: fallback

internal fun enbMatrix(raw: String?): Affine {
    if (raw.isNullOrBlank()) return Affine.IDENTITY
    val parts = raw.split(',', limit = 7)
    if (parts.size != 6) return Affine.IDENTITY
    val values = parts.map { it.trim().toFloatOrNull()?.takeIf(Float::isFinite) ?: return Affine.IDENTITY }
    return Affine(values[0], values[1], values[2], values[3], values[4], values[5])
        .takeIf(Affine::valid) ?: Affine.IDENTITY
}

private fun Map<String, String>.inkStyle(): InkStyle {
    val thickness = get("Thickness")?.trim()?.toFloatOrNull()?.takeIf { it.isFinite() && it > 0f } ?: 3f
    val color = enbColor(get("ForegroundColor"))
    val marker = get("InkType").equals("MarkPenStroke", true)
    val alpha = color ushr 24
    return InkStyle(color, width = thickness.coerceIn(.01f, 10_000f), taper = InkTaper.NONE,
        highlighter = marker, highlighterAlpha = if (marker && alpha == 255) 128 else alpha)
}

private fun enbColor(raw: String?): Int {
    val value = raw?.trim().orEmpty()
    val number = if (value.startsWith('#')) value.drop(1).toLongOrNull(16) else null
    if (number == null || number < 0L) return 0xff000000.toInt()
    return when (value.length) {
        7 -> 0xff000000.toInt() or number.toInt()
        9 -> number.toInt()
        else -> 0xff000000.toInt()
    }
}

private fun enbPaper(argb: Int): BoardBackground {
    val red = (argb ushr 16) and 255
    val green = (argb ushr 8) and 255
    val blue = argb and 255
    return when {
        green > red * 1.15f && green > blue * 1.15f -> BoardBackground.GREEN
        red > 220 && green > 210 && blue in 170..235 && red - blue >= 15 -> BoardBackground.CREAM
        red + green + blue < 384 -> BoardBackground.BLACK
        else -> BoardBackground.WHITE
    }
}

internal fun enbImageMime(extension: String): String? = when (extension) {
    "png" -> "image/png"
    "jpg", "jpeg" -> "image/jpeg"
    "gif" -> "image/gif"
    "bmp" -> "image/bmp"
    "webp" -> "image/webp"
    else -> null
}

internal fun enbImageSignature(bytes: ByteArray, mime: String): Boolean {
    fun matches(offset: Int, vararg expected: Int): Boolean = bytes.size >= offset + expected.size &&
        expected.indices.all { (bytes[offset + it].toInt() and 255) == expected[it] }
    return when (mime) {
        "image/png" -> matches(0, 137, 80, 78, 71, 13, 10, 26, 10)
        "image/jpeg" -> matches(0, 255, 216, 255)
        "image/gif" -> matches(0, 71, 73, 70, 56, 55, 97) || matches(0, 71, 73, 70, 56, 57, 97)
        "image/bmp" -> matches(0, 66, 77)
        "image/webp" -> matches(0, 82, 73, 70, 70) && matches(8, 87, 69, 66, 80)
        else -> false
    }
}
