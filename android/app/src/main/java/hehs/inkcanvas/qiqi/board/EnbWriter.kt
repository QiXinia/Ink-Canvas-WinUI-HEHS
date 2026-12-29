package hehs.inkcanvas.qiqi.board

import org.xmlpull.v1.XmlSerializer
import java.io.OutputStream
import java.security.MessageDigest
import java.time.LocalDateTime
import java.time.format.DateTimeFormatter
import java.util.IdentityHashMap
import java.util.Locale

private const val CONTENT_TYPES_NAMESPACE = "http://schemas.openxmlformats.org/package/2006/content-types"
private val ENB_TIMESTAMP = DateTimeFormatter.ofPattern("yyyy-MM-dd'T'HH:mm:ss", Locale.ROOT)

internal fun BoardSnapshot.enbHasUnsupportedContent(): Boolean =
    document.side?.pages?.any { it.elements.isNotEmpty() || it.layers > 1 } == true ||
        document.main.pages.any { page ->
            val background = page.enbBackground(page.withViewport(Vec(1920f, 1080f)))
            page.layers > 1 || page.paper !in setOf(BoardBackground.WHITE, BoardBackground.BLACK,
                BoardBackground.GREEN, BoardBackground.CREAM) ||
                page.elements.any { element ->
                    when (element) {
                        is Stroke -> element.shape || element.style.effectiveTaper != InkTaper.NONE ||
                            element.style.elliptical || element.samples.any { it.tiltX != 0f || it.tiltY != 0f }
                        is BoardObject -> element.enbImageExtension() == null || element.opacity != 1f ||
                            element.metadata != null || element.locked && element !== background || element.group != null
                    }
                }
        }

internal fun writeEnb(document: BoardFile, fallback: Vec, output: OutputStream, stored: Boolean) {
    val pages = document.main.pages
    require(pages.size in 1..MAX_PAGES && document.withinLimits()) { "ENB board exceeds its size limit" }
    val ids = HashSet<String>()
    val slideIds = pages.map { page ->
        page.enbId?.let(::enbSlideId)?.takeIf(ids::add) ?: newId().also { ids.add(it) }
    }
    val types = sortedSetOf("xml")
    val resources = HashSet<String>()
    val cachedNames = IdentityHashMap<ByteArray, String>()
    EnbArchiveWriter(output, stored).use { archive ->
        fun resource(image: BoardObject, extension: String): String {
            val bytes = checkNotNull(image.data)
            val name = cachedNames.getOrPut(bytes) {
                val hash = MessageDigest.getInstance("SHA-256").digest(bytes)
                "Image_" + hash.joinToString("") { "%02x".format(Locale.ROOT, it.toInt() and 255) } + ".$extension"
            }
            if (resources.add(name)) {
                archive.entry("Resources/$name", bytes, store = true)
                types.add(extension)
            }
            return name
        }

        for ((index, page) in pages.withIndex()) {
            if (Thread.currentThread().isInterrupted) throw InterruptedException()
            val size = page.withViewport(fallback)
            require(size.x in 1f..100_000f && size.y in 1f..100_000f) { "ENB page dimensions out of range" }
            val background = page.enbBackground(size)
            val backgroundName = background?.let { resource(it, checkNotNull(it.enbImageExtension())) }
            val strokes = page.ordered.filterIsInstance<Stroke>().filter { it.samples.isNotEmpty() }
            val names = page.ordered.filterIsInstance<BoardObject>().mapNotNull { item ->
                if (item === background) null else item.enbImageExtension()?.let { item.id to resource(item, it) }
            }.toMap()
            archive.xml("Slides/Slide_$index.xml") { destination ->
                writeEnbXml(destination) {
                    enbPackage("Slide", {
                        enbField("Id", slideIds[index])
                        enbField("ElementCount", (strokes.size + names.size).toString())
                        enbField("Width", size.x.toString())
                        enbField("Height", size.y.toString())
                        if (backgroundName != null) {
                            enbField("BackgroundType", "ImageBrush")
                            enbField("Res_BackgroundImage", backgroundName)
                        } else {
                            enbField("BackgroundType", "SolidColorBrush")
                            enbField("BackgroundValue", page.paper.enbColor())
                        }
                    }) {
                        if (strokes.isNotEmpty() || names.isNotEmpty()) enbTag("Packages") {
                            for (item in page.ordered) {
                                if (Thread.currentThread().isInterrupted) throw InterruptedException()
                                when (item) {
                                    is Stroke -> if (item.samples.isNotEmpty()) enbInk(item)
                                    is BoardObject -> names[item.id]?.let { enbPicture(item, it) }
                                }
                            }
                        }
                    }
                }
            }
        }
        archive.xml("Board.xml") { destination ->
            writeEnbXml(destination) {
                enbPackage("Board", {
                    enbField("SlideCount", slideIds.size.toString())
                    enbField("Slides", slideIds.joinToString(separator = ";", postfix = ";"))
                })
            }
        }
        archive.xml("Config.xml") { writeEnbXml(it) { enbPackage(null, {}) } }
        archive.xml("Document.xml") { destination ->
            val timestamp = LocalDateTime.now().format(ENB_TIMESTAMP)
            writeEnbXml(destination) {
                enbPackage("DocumentInfo", {
                    enbField("Creator", "InkCanvas")
                    enbField("LastModifiedBy", "InkCanvas")
                    enbField("CreatedDateTime", timestamp)
                    enbField("ModifiedDateTime", timestamp)
                    enbField("CreatedDocumentVersion", "1.0.0.00")
                    enbField("DocumentVersion", "1.0.0.00")
                    enbField("CreatedAppVersion", "3.0.4.00")
                })
            }
        }
        archive.xml("[Content_Types].xml") { destination ->
            writeEnbXml(destination) {
                setPrefix("", CONTENT_TYPES_NAMESPACE)
                startTag(CONTENT_TYPES_NAMESPACE, "Types")
                for (extension in types) {
                    startTag(CONTENT_TYPES_NAMESPACE, "Default")
                    attribute(null, "Extension", extension)
                    attribute(null, "ContentType", "")
                    endTag(CONTENT_TYPES_NAMESPACE, "Default")
                }
                endTag(CONTENT_TYPES_NAMESPACE, "Types")
            }
        }
    }
}

private fun BoardObject.enbImageExtension(): String? {
    val bytes = data ?: return null
    if (kind != ObjectKind.IMAGE || bytes.size !in 1..ENB_MAX_IMAGE ||
        rect.width !in 1f..100_000f || rect.height !in 1f..100_000f || !enbImageSignature(bytes, contentType)) return null
    return when (contentType) {
        "image/png" -> "png"
        "image/jpeg" -> "jpg"
        "image/gif" -> "gif"
        "image/bmp" -> "bmp"
        "image/webp" -> "webp"
        else -> null
    }
}

private fun BoardPage.enbBackground(size: Vec): BoardObject? = (ordered.firstOrNull() as? BoardObject)?.takeIf {
    it.locked && it.transform == Affine.IDENTITY && it.rect == Box(0f, 0f, size.x, size.y) &&
        it.opacity == 1f && it.enbImageExtension() != null
}

private fun BoardBackground.enbColor(): String = when (this) {
    BoardBackground.BLACK -> "#FF000000"
    BoardBackground.GREEN -> "#FF173F31"
    BoardBackground.CREAM -> "#FFFAF5E0"
    else -> "#FFFFFFFF"
}

private fun XmlSerializer.enbInk(stroke: Stroke) = enbPackage("Ink", {
    val style = stroke.style
    val samples = buildString {
        stroke.samples.forEach { point ->
            require(point.pos.valid()) { "Invalid ENB ink coordinates" }
            val pressure = point.pressure.takeIf(Float::isFinite)?.coerceIn(0f, 1f) ?: .5f
            append(point.pos.x).append(',').append(point.pos.y).append(',').append(pressure).append(';')
        }
    }
    enbField("Thickness", style.width.coerceIn(.01f, 10_000f).toString())
    enbField("ForegroundColor", "#%08X".format(Locale.ROOT, style.displayColor))
    enbField("Points", samples)
    enbField("InkType", if (style.highlighter) "MarkPenStroke" else "HardPenStroke")
    enbField("StylusTipTransform", "1.0,0.0,0.0,1.0,0.0,0.0")
})

private fun XmlSerializer.enbPicture(image: BoardObject, name: String) = enbPackage("Picture", {
    val transform = Affine.translate(Vec(image.rect.left, image.rect.top)).then(image.transform)
    require(transform.valid() && image.rect.corners().all { image.transform(it).valid() }) {
        "Invalid ENB picture placement"
    }
    enbField("Res_SourcePath", name)
    enbField("Transform", listOf(transform.a, transform.b, transform.c, transform.d, transform.x, transform.y).joinToString(","))
    enbField("BitmapWidth", image.rect.width.toString())
    enbField("BitmapHeight", image.rect.height.toString())
    enbField("BitmapBright", "0")
    enbField("BitmapContrast", "0")
})
