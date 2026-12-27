package hehs.inkcanvas.qiqi.features

import org.json.JSONArray
import java.io.IOException
import java.util.Base64

internal interface OfficeTransport {
    fun call(method: String, vararg args: Any): Any
    fun request(method: String, vararg args: Any, maxChars: Int = OfficeContract.MAX_FRAME): Any
}

internal data class OfficePage(
    val jpeg: ByteArray,
    val notes: String,
    val steps: Int,
    val transition: SlideTransition? = null,
    val media: List<SlideMedia> = emptyList()
)
internal data class OfficeView(val index: Int, val count: Int, val page: OfficePage)
internal data class OfficeMatch(val page: Int, val excerpt: String)
internal data class Paragraphs(val total: Int, val rows: List<String>)

internal class OfficeSizeException : IOException()

/** A two-phase open preserves the previous document on a bad file. All methods run on the session worker. */
internal class OfficeSession(private val renderer: OfficeTransport) {
    private var count = 0
    val pageCount get() = count

    private fun decoded(data: String): ByteArray {
        val bytes = Base64.getDecoder().decode(data)
        require(bytes.size > 3 && bytes[0] == 0xff.toByte() && bytes[1] == 0xd8.toByte() && bytes[2] == 0xff.toByte())
        return bytes
    }

    private fun parse(frame: JSONArray) = OfficePage(decoded(frame.getString(0)),
        frame.optString(1).take(32000), frame.optInt(5).coerceAtLeast(0),
        SlideTransition.read(frame), SlideMedia.read(frame.optJSONArray(6)))

    private fun view(data: JSONArray): OfficeView {
        val total = data.getInt(0)
        val current = data.getInt(1)
        require(total in 1..OfficeContract.MAX_PAGES && current in 0 until total)
        return OfficeView(current, total, parse(data.getJSONArray(2)))
    }

    fun open(kind: String, validate: (OfficeView) -> Unit = {}): OfficeView {
        require(kind in OfficeContract.types)
        return try {
            val result = view(renderer.request("open", kind, 0) as JSONArray)
            validate(result)
            renderer.call("commit")
            count = result.count
            result
        } catch (error: Exception) {
            runCatching { renderer.call("discard") }
            throw error
        }
    }

    fun page(index: Int, stage: Int = 0): OfficeView {
        require(index in 0 until count && stage >= 0)
        val frame = renderer.request("page", index, stage) as JSONArray
        return OfficeView(index, count, parse(frame))
    }

    fun thumbnail(index: Int, edge: Int): OfficeView {
        require(index in 0 until count && edge in 64..512)
        val frame = renderer.request("page", index, Int.MAX_VALUE, edge) as JSONArray
        return OfficeView(index, count, parse(frame))
    }

    fun media(view: OfficeView, item: SlideMedia, cancelled: () -> Boolean): SlideMediaData {
        require(view.index in 0 until count && item in view.page.media)
        return SlideMediaData.receive(renderer, view.index, item, cancelled)
    }

    fun text(index: Int): String {
        require(index in 0 until count)
        val lines = renderer.request("textPage", index) as JSONArray
        return (0 until lines.length()).joinToString("\n") { lines.getString(it) }.take(160000)
    }

    fun search(query: String, progress: (Int) -> Unit): List<OfficeMatch> {
        require(query.isNotBlank() && query.length <= 512 && count > 0)
        val matches = mutableListOf<OfficeMatch>()
        for (start in 0 until count step 16) {
            if (Thread.currentThread().isInterrupted) throw InterruptedException()
            val amount = minOf(16, count - start)
            val rows = renderer.request("findText", query, start, amount, maxChars = 48_000) as JSONArray
            require(rows.length() <= amount)
            for (i in 0 until rows.length()) {
                val item = rows.getJSONArray(i)
                val page = item.getInt(0)
                val excerpt = item.getString(1)
                require(page in start until (start + amount) && page > (matches.lastOrNull()?.page ?: -1))
                require(excerpt.length <= 220)
                matches += OfficeMatch(page, excerpt)
            }
            progress(start + amount)
        }
        return matches
    }

    fun paragraphs(offset: Int): Paragraphs {
        require(offset >= 0)
        val result = renderer.request("paragraphs", offset) as JSONArray
        val items = result.getJSONArray(1)
        return Paragraphs(result.getInt(0), (0 until items.length()).map { items.getString(it) })
    }

    fun replaceParagraph(number: Int, value: String, index: Int): OfficeView {
        require(number >= 0 && value.length <= 24000 && index in 0 until count)
        require(value.none { it.code < 32 })
        val view = view(renderer.request("replaceParagraph", number, value, index) as JSONArray)
        count = view.count
        return view
    }

    fun wordFile(): ByteArray {
        val data = renderer.request("wordFile", maxChars = OfficeContract.MAX_DOCUMENT * 4 / 3 + 2) as String
        return Base64.getDecoder().decode(data).also {
            require(it.size in 4..OfficeContract.MAX_DOCUMENT && it[0] == 80.toByte() && it[1] == 75.toByte())
        }
    }

    /** Background images always use the fully revealed slide. Commit to the board only after the entire batch succeeds. */
    fun images(indices: List<Int>, capacity: Int, budget: Int, progress: (Int) -> Unit): List<ByteArray> {
        require(indices.isNotEmpty() && indices.size <= capacity && indices.all { it in 0 until count })
        var remaining = budget
        return indices.mapIndexed { number, index ->
            if (Thread.currentThread().isInterrupted) throw InterruptedException()
            val bytes = page(index, Int.MAX_VALUE).page.jpeg
            if (bytes.size > remaining) throw OfficeSizeException()
            remaining -= bytes.size
            progress(number + 1)
            bytes
        }
    }
}
