package hehs.inkcanvas.qiqi.board

import java.io.File
import java.io.InputStream
import java.io.OutputStream
import java.util.Base64
import java.util.IdentityHashMap
import hehs.inkcanvas.qiqi.lab.LabBridgeProtocol
import org.json.JSONArray
import org.json.JSONObject
import org.json.JSONTokener

internal object BoardCodec {
    private const val FORMAT = "inkcanvas-board"

    fun read(input: InputStream, storage: BoardPdfStorage? = null, verifyPdf: ((File) -> Boolean)? = null): BoardFile {
        return BoardArchive.read(input, storage.takeIf { verifyPdf != null }).use { content ->
            val entries = content.entries
            val zipped = "" !in entries
            val bytes = entries.getValue(if (zipped) "board.json" else "")
            val checked = HashMap<BoardPdfReference, BoardPdfSource?>()
            readManifest(parseManifest(bytes), entries, zipped) { reference ->
                if (storage == null || verifyPdf == null) null else {
                    if (!checked.containsKey(reference)) checked[reference] = content.pdf[reference.sha256]?.let {
                        storage.validate(it, reference, verifyPdf)
                    }
                    checked[reference]
                }
            }
        }
    }

    internal fun readManifest(root: JSONObject, entries: Map<String, ByteArray> = emptyMap(),
                              zipped: Boolean = false, pdf: (BoardPdfReference) -> BoardPdfSource? = { null }): BoardFile {
        if (!zipped && !root.has("Format") && root.optJSONArray("Strokes") != null) {
            return BoardFile(main = Deck(listOf(Reader(entries).page(root, false, 0, BoardBackground.WHITE, 40f))))
        }
        val version = root.numeric("Version", 0f)
        require(root.text("Format") == FORMAT && version % 1f == 0f &&
            version in (if (zipped) 2f else 1f)..4f) { "Unsupported board format or version" }
        val parser = Reader(entries, pdf)
        parser.indexBlobs(root.optJSONArray("Blobs"))
        val paper = BoardBackground.parse(root.text("Background"), BoardBackground.BLACK)
        val spacing = root.numeric("GridSpacing", 40f).let { if (it > 0) it.coerceIn(12f, 160f) else 40f }
        val main = if (!zipped && root.optJSONArray("Pages")?.length() == 0) {
            Deck(listOf(BoardPage(paper = paper, spacing = spacing)))
        } else parser.deck(root, false, paper, spacing)
        val side = root.optJSONObject("SideBoard")?.let {
            require(it.optInt("Version", 1) == 1) { "Unsupported side board" }
            parser.deck(it, true, paper, spacing)
        }
        parser.finish()
        return BoardFile(main, side, side != null && root.optBoolean("AndroidSideActive"),
            entries.filterKeys(BoardArchive::retain))
    }

    fun write(file: BoardFile, output: OutputStream) {
        val writer = Writer()
        writer.entries["board.json"] = manifest(file, writer).toString().toByteArray()
        for ((key, bytes) in file.extensions) {
            if (!BoardArchive.retain(key)) continue
            writer.entries[key] = if (key != "archive.json") bytes else runCatching {
                parseManifest(bytes).put("PageCount", file.main.pages.size).toString().toByteArray()
            }.getOrDefault(bytes)
        }
        BoardArchive.write(output, writer.entries, writer.pdf.values)
    }

    fun fitsManifest(file: BoardFile): Boolean = runCatching {
        manifest(file, Writer()).toString().toByteArray().size <= BoardArchive.MAX_MANIFEST
    }.getOrDefault(false)

    private fun manifest(file: BoardFile, writer: Writer): JSONObject {
        val manifest = JSONObject().put("Format", FORMAT).put("Version", 4)
            .put("Background", file.main.current.paper.wireName).put("GridSpacing", file.main.current.spacing)
            .put("AndroidPageIndex", file.main.index).put("Pages", writer.pages(file.main, false))
        file.side?.let { side ->
            manifest.put("SideBoard", JSONObject().put("Version", 1).put("PageIndex", side.index)
                .put("Pages", writer.pages(side, true)))
            manifest.put("AndroidSideActive", file.inSide)
        }
        return manifest.put("Blobs", writer.blobs)
    }

    private fun parseManifest(bytes: ByteArray): JSONObject {
        val text = bytes.decodeToString(throwOnInvalidSequence = true).removePrefix("\uFEFF")
        // JSONObject is recursive. Reject excessive nesting before asking it to allocate a tree.
        var depth = 0
        var quoted = false
        var escaped = false
        for (ch in text) {
            if (escaped) escaped = false
            else if (quoted && ch == '\\') escaped = true
            else if (ch == '"') quoted = !quoted
            else if (!quoted) when (ch) {
                '{', '[' -> require(++depth <= 48) { "Board nesting limit exceeded" }
                '}', ']' -> require(--depth >= 0) { "Unbalanced board manifest" }
                '/', '\'', '#' -> error("Board JSON contains non-standard syntax")
            }
        }
        require(!quoted && depth == 0) { "Truncated board manifest" }
        val tokener = JSONTokener(text)
        val obj = tokener.nextValue()
        require(obj is JSONObject && tokener.nextClean() == '\u0000') { "Invalid board manifest" }
        return obj
    }

    private data class BlobKey(val side: Boolean, val page: Int, val index: Int, val kind: String)

    private class Reader(private val entries: Map<String, ByteArray>,
                         private val pdf: (BoardPdfReference) -> BoardPdfSource? = { null }) {
        private var mediaBytes = 0L
        private var elements = 0
        private var points = 0
        private val blobs = HashMap<BlobKey, ByteArray>()

        fun indexBlobs(refs: JSONArray?) {
            if (refs == null) return
            for (index in 0 until refs.length()) {
                val ref = refs.getJSONObject(index)
                val scope = ref.text("Scope")
                val kind = ref.text("Kind")
                val entry = ref.text("Entry")
                require(scope == "" || scope == "main" || scope == "side") { "Unknown board scope" }
                require(kind == "image" || kind == "video" || kind == "poster") { "Unknown media kind" }
                val bytes = entries[entry]
                require(entry.startsWith("media/") && bytes != null && bytes.isNotEmpty() &&
                    bytes.size == ref.getInt("Length")) { "Missing or damaged board media" }
                val key = BlobKey(scope == "side", ref.getInt("Page"), ref.getInt("Index"), kind)
                require(blobs.put(key, bytes) == null) { "Repeated media reference" }
            }
        }

        fun finish() {
            require(blobs.isEmpty()) { "Board media points outside of a page" }
        }

        fun deck(root: JSONObject, side: Boolean, paper: BoardBackground, spacing: Float): Deck {
            val data = root.getJSONArray("Pages")
            require(data.length() in 1..MAX_PAGES) { "Invalid board page count" }
            val pages = List(data.length()) { i -> page(data.getJSONObject(i), side, i, paper, spacing) }
            return Deck(pages, root.optInt(if (side) "PageIndex" else "AndroidPageIndex").coerceIn(pages.indices))
        }

        fun page(data: JSONObject, side: Boolean, index: Int, paper: BoardBackground, spacing: Float): BoardPage {
            val items = ArrayList<Element>()
            val ids = HashSet<String>()
            val background = BoardBackground.parse(data.text("Background"), paper)
            val viewportData = data.optJSONArray("Viewport")
            val viewport = viewportData?.let { Vec(it.number(0), it.number(1)) }
                ?.takeIf(Vec::validSlideSize) ?: Vec(0f, 0f)
            val legacyId = (data.opt("AndroidEnbId") as? String)?.let(::enbSlideId)
            val size = when (val value = data.opt("SlideSize")) {
                is JSONArray -> if (value.length() == 2) {
                    Vec(value.number(0), value.number(1)).takeIf(Vec::validSlideSize)
                } else null
                null, JSONObject.NULL -> viewport.takeIf {
                    legacyId != null && viewportData?.length() == 2 && it.validSlideSize()
                }
                else -> null
            }
            val slide = size?.let {
                val id = (data.opt("SlideId") as? String)?.let(::enbSlideId) ?: legacyId ?: newId()
                BoardSlide(id, it)
            }
            val hasSlideFields = data.has("SlideSize") || data.has("SlideId") || data.has("AndroidEnbId")
            var foundBackground = false
            var layers = data.optInt("InkLayerCount", 1).coerceIn(1, MAX_LAYERS)
            for (kind in listOf("Strokes", "Images", "Media", "TextObjects", "FormulaObjects")) {
                val values = data.optJSONArray(kind) ?: continue
                elements += values.length()
                require(elements <= MAX_ELEMENTS) { "Too many board elements" }
                for (slot in 0 until values.length()) {
                    val obj = values.getJSONObject(slot)
                    val value = if (kind == "Strokes") {
                        points += obj.getJSONArray("Points").length()
                        require(points <= MAX_POINTS) { "Too many board points" }
                        val stroke = StrokeJson.read(obj)
                        layers = maxOf(layers, stroke.layer + 1)
                        stroke
                    } else {
                        val item = readObject(obj, kind, side, index, slot, background)
                        if (kind != "Images" || !hasSlideFields && !obj.has("IsPageBackground")) {
                            item
                        } else {
                            val marked = if (obj.has("IsPageBackground")) obj.opt("IsPageBackground") == true
                            else legacyId != null && obj.opt("AndroidBackground") == true
                            val accepted = marked && !foundBackground && slide != null &&
                                item.coversSlide(slide.size) && obj.hasExplicitBackgroundGeometry()
                            if (accepted) foundBackground = true
                            item.copy(locked = accepted, isPageBackground = accepted)
                        }
                    }
                    // Older side-board copies can share IDs. Preserve every item, and keep each
                    // independently selectable when the file is reopened on a different platform.
                    val unique = if (ids.add(value.id)) value else when (value) {
                        is Stroke -> value.copy(id = newId())
                        is BoardObject -> value.copy(id = newId())
                    }.also { ids.add(it.id) }
                    if (unique is BoardObject && unique.isPageBackground) items.add(0, unique)
                    else items.add(unique)
                }
            }
            return BoardPage(items, layers, data.optInt("AndroidLayer").coerceIn(0, layers - 1),
                if (background == BoardBackground.GRID && data.optBoolean("AndroidDotted")) BoardBackground.DOTS
                else background, data.numeric("GridSpacing", spacing).coerceIn(12f, 160f),
                data.text("Name"), viewport, data.optJSONArray("ViewTransform")?.affine() ?: Affine.IDENTITY, slide)
        }

        private fun JSONObject.hasExplicitBackgroundGeometry(): Boolean {
            if ((opt("Left") as? Number)?.toDouble() != 0.0 || (opt("Top") as? Number)?.toDouble() != 0.0 ||
                (opt("LayerOrder") as? Number)?.toDouble() != 0.0) return false
            if (has("Opacity") && (opt("Opacity") as? Number)?.toDouble() != 1.0) return false
            if (has("ContentType") && opt("ContentType") !is String) return false
            if (isNull("Transform")) return true
            val matrix = optJSONArray("Transform") ?: return false
            return matrix.length() == 6 && (0..5).all { index ->
                (matrix.opt(index) as? Number)?.toDouble() == if (index == 0 || index == 3) 1.0 else 0.0
            }
        }

        private fun readObject(obj: JSONObject, type: String, side: Boolean, page: Int, slot: Int,
                               background: BoardBackground): BoardObject {
            val kind = when (type) {
                "Images" -> ObjectKind.IMAGE
                "Media" -> ObjectKind.VIDEO
                "TextObjects" -> ObjectKind.TEXT
                else -> ObjectKind.FORMULA
            }
            val formula = kind == ObjectKind.FORMULA
            val isText = kind == ObjectKind.TEXT || formula
            val video = kind == ObjectKind.VIDEO
            val left = obj.numeric("Left", 0f)
            val top = obj.numeric("Top", 0f)
            val width = obj.numeric("Width", if (formula) 200f else if (isText || video) 360f else 0f)
            val height = obj.numeric("Height", if (formula) 80f else if (isText || video) 240f else 0f)
            val rect = Box(left, top, left + width, top + height)
            require(width > 0 && height > 0 && rect.corners().all(Vec::valid)) { "Invalid object dimensions" }
            val data = if (isText) null else {
                val key = BlobKey(side, page, slot, if (video) "video" else "image")
                requireNotNull(payload(key, obj.text("Data"))) { "Missing board object data" }
            }
            val poster = if (video) payload(BlobKey(side, page, slot, "poster"), obj.text("PosterData")) else null
            val contentType = obj.text("ContentType", if (video) "video/mp4" else "image/png")
            if (video) require(contentType.startsWith("video/", true)) { "Invalid video format" }
            val color = obj.text("Color").removePrefix("#")
            val dark = background == BoardBackground.BLACK || background == BoardBackground.GREEN
            val packed = color.toLongOrNull(16)?.toInt() ?: if (formula && dark) -1 else 0xff101828.toInt()
            val extras = if (isText || video) {
                obj.remove("Data")
                obj.remove("PosterData")
                obj.toString()
            } else null
            val metadata = obj.opt("Metadata") as? String
            val id = if (kind == ObjectKind.IMAGE) LabBridgeProtocol.importedId(obj.text("Id"), metadata) else null
            val source = if (kind == ObjectKind.IMAGE) BoardPdfReference.parse(metadata)?.let(pdf) else null
            return BoardObject(kind, rect, obj.optJSONArray("Transform")?.affine() ?: Affine.IDENTITY,
                data, poster, contentType, obj.text("Name"), obj.numeric("Opacity", 1f).coerceIn(0f, 1f),
                obj.optBoolean("AndroidBackground"), obj.text(if (kind == ObjectKind.FORMULA) "Latex" else "Content"),
                obj.numeric("FontSize", if (formula) 30f else 24f).coerceIn(8f, 400f),
                if (color.length == 6) packed or 0xff000000.toInt() else packed,
                metadata, extras, obj.order(), id ?: obj.guid(), obj.text("GroupId").ifBlank { null }, pdfSource = source)
        }

        private fun payload(key: BlobKey, encoded: String): ByteArray? {
            val bytes = blobs.remove(key) ?: if (encoded.isNotEmpty()) Base64.getDecoder().decode(encoded) else null
            if (bytes == null || bytes.isEmpty()) return null
            mediaBytes += bytes.size
            require(mediaBytes <= MAX_MEDIA) { "Board media limit exceeded" }
            return bytes
        }
    }

    /** The packaged UInk renderer receives inline bytes, never application or picker paths. */
    fun exchangeManifest(file: BoardFile): JSONObject {
        val writer = Writer(inlineMedia = true)
        return JSONObject().put("Format", FORMAT).put("Version", 4)
            .put("Background", file.main.current.paper.wireName).put("GridSpacing", file.main.current.spacing)
            .put("Pages", writer.pages(file.main, false))
    }

    private class Writer(private val inlineMedia: Boolean = false) {
        val entries = LinkedHashMap<String, ByteArray>()
        val pdf = LinkedHashMap<BoardPdfReference, BoardPdfSource>()
        val blobs = JSONArray()
        private val names = IdentityHashMap<ByteArray, String>()
        private var points = 0
        private var elements = 0
        private var mediaBytes = 0L

        fun pages(deck: Deck, side: Boolean): JSONArray {
            val result = JSONArray()
            for ((index, page) in deck.pages.withIndex()) {
                elements += page.elements.size
                require(elements <= MAX_ELEMENTS) { "Too many board elements" }
                val data = JSONObject().put("Name", page.name).put("InkLayerCount", page.layers)
                    .put("Background", page.paper.wireName).put("GridSpacing", page.spacing)
                    .put("ViewTransform", page.view.array()).put("AndroidLayer", page.layer)
                page.slide?.let {
                    data.put("SlideId", it.id).put("SlideSize", JSONArray().put(it.size.x).put(it.size.y))
                }
                if (page.paper == BoardBackground.DOTS) data.put("AndroidDotted", true)
                if (page.viewport.x > 0 && page.viewport.y > 0) {
                    data.put("Viewport", JSONArray().put(page.viewport.x).put(page.viewport.y))
                }
                val strokes = JSONArray()
                val images = JSONArray()
                val media = JSONArray()
                val texts = JSONArray()
                val formulas = JSONArray()
                val pageBackground = page.pageBackground
                for (item in page.elements) when (item) {
                    is Stroke -> {
                        points += item.samples.size
                        require(points <= MAX_POINTS) { "Too many board points" }
                        strokes.put(StrokeJson.write(item))
                    }
                    is BoardObject -> {
                        val list = when (item.kind) {
                            ObjectKind.IMAGE -> images
                            ObjectKind.VIDEO -> media
                            ObjectKind.TEXT -> texts
                            ObjectKind.FORMULA -> formulas
                        }
                        list.put(writeObject(item, side, index, list.length(), item === pageBackground))
                    }
                }
                data.put("Strokes", strokes).put("Images", images).put("Media", media)
                if (texts.length() > 0) data.put("TextObjects", texts)
                if (formulas.length() > 0) data.put("FormulaObjects", formulas)
                result.put(data)
            }
            return result
        }

        private fun writeObject(obj: BoardObject, side: Boolean, page: Int, slot: Int, pageBackground: Boolean): JSONObject {
            val json = obj.attributes?.let { JSONObject(it) } ?: JSONObject()
            val rect = obj.rect
            json.put("Id", obj.id).put("Left", rect.left).put("Top", rect.top)
                .put("Width", rect.width).put("Height", rect.height).put("LayerOrder", obj.order ?: JSONObject.NULL)
                .put("Transform", obj.transform.array())
            if (obj.kind == ObjectKind.IMAGE || obj.kind == ObjectKind.VIDEO) {
                val video = obj.kind == ObjectKind.VIDEO
                if (inlineMedia) {
                    json.put("Data", Base64.getEncoder().encodeToString(checkNotNull(obj.data)))
                    obj.poster?.let { json.put("PosterData", Base64.getEncoder().encodeToString(it)) }
                } else {
                    blob(checkNotNull(obj.data), BlobKey(side, page, slot, if (video) "video" else "image"))
                    obj.poster?.let { blob(it, BlobKey(side, page, slot, "poster")) }
                }
                json.put("ContentType", obj.contentType).put("Name", obj.name)
                if (!video) json.put("Opacity", obj.opacity)
                if (pageBackground) json.put("IsPageBackground", true)
                else if (obj.locked && !obj.isPageBackground) json.put("AndroidBackground", true)
                val source = obj.pdfSource?.takeIf { !inlineMedia && !video }
                if (source != null) {
                    pdf.putIfAbsent(source.reference, source)
                    json.put("Metadata", source.reference.metadata)
                } else if (obj.metadata?.startsWith(BoardPdfReference.PREFIX) == true) json.remove("Metadata")
                else obj.metadata?.let { json.put("Metadata", it) }
            } else {
                json.put(if (obj.kind == ObjectKind.FORMULA) "Latex" else "Content", obj.text)
                    .put("Color", "#%08X".format(obj.color)).put("FontSize", obj.textSize)
                if (obj.group != null) json.put("GroupId", obj.group)
                if (obj.attributes == null && obj.kind == ObjectKind.TEXT) {
                    json.put("Type", "text").put("Align", "left").put("LineHeight", 1.35).put("Columns", 1)
                }
            }
            return json
        }

        private fun blob(bytes: ByteArray, key: BlobKey) {
            mediaBytes += bytes.size
            require(bytes.isNotEmpty() && mediaBytes <= MAX_MEDIA) { "Board media limit exceeded" }
            val entry = names.getOrPut(bytes) { "media/android-" + names.size + ".bin" }
            entries[entry] = bytes
            val ref = JSONObject().put("Entry", entry).put("Length", bytes.size)
                .put("Page", key.page).put("Index", key.index).put("Kind", key.kind)
            if (key.side) ref.put("Scope", "side")
            blobs.put(ref)
        }
    }
}
