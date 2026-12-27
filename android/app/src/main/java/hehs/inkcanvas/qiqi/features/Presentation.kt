package hehs.inkcanvas.qiqi.features

import org.json.JSONArray
import java.io.IOException
import java.util.Base64
import java.util.concurrent.TimeUnit
import java.util.concurrent.TimeoutException

/** One click reveals one entrance group. The final slide can still have unrevealed content. */
internal data class SlideTarget(val page: Int, val step: Int)

internal fun OfficeView.advance(stage: Int): SlideTarget? = when {
    stage < page.steps -> SlideTarget(index, stage + 1)
    index < count - 1 -> SlideTarget(index + 1, 0)
    else -> null
}

internal data class SlideTransition(val horizontal: Float, val vertical: Float, val duration: Long) {
    companion object {
        fun read(frame: JSONArray): SlideTransition? {
            val effect = frame.optString(2)
            if (effect.isBlank() || effect == "cut") return null
            val move = effect == "push" || effect == "wipe" || effect == "cover"
            val direction = if (move) frame.optString(3) else ""
            val dx = when (direction) { "l" -> .18f; "r" -> -.18f; else -> 0f }
            val dy = when (direction) { "u" -> .18f; "d" -> -.18f; else -> 0f }
            return SlideTransition(dx, dy, frame.optLong(4, 450L).coerceIn(100, 3000))
        }
    }
}

internal data class SlideMedia(val choice: Int, val label: String, val extension: String, val audio: Boolean) {
    companion object {
        private val audioTypes = setOf("mp3", "m4a", "wav", "aac")
        private val videoTypes = setOf("mp4", "m4v", "mov", "webm")
        private val controls = Regex("[\\x00-\\x1f\\x7f-\\x9f\\u202a-\\u202e\\u2066-\\u2069]")

        /** Keep the source choice index even if earlier malformed descriptors were ignored. */
        fun read(rows: JSONArray?): List<SlideMedia> = buildList {
            if (rows == null) return@buildList
            for (i in 0 until minOf(rows.length(), 256)) {
                val row = rows.optJSONArray(i) ?: continue
                val label = row.opt(0) as? String ?: continue
                val extension = row.opt(1) as? String ?: continue
                val audio = row.opt(2) as? Boolean ?: continue
                if (extension !in (if (audio) audioTypes else videoTypes)) continue
                val title = label.substringAfterLast('/').substringAfterLast('\\')
                    .replace(controls, " ").trim().takeLast(120).ifBlank { extension }
                add(SlideMedia(i, title, extension, audio))
            }
        }
    }
}

/** Seekable local chunks, with no file names, URLs or JS-provided commands passed to the decoder. */
internal class SlideMediaData private constructor(
    private val chunks: List<ByteArray>,
    val length: Int
) {
    fun copy(position: Long, destination: ByteArray, offset: Int, count: Int): Int {
        require(position >= 0 && offset >= 0 && count >= 0 && offset <= destination.size - count)
        if (count == 0) return 0
        if (position >= length) return -1
        var start = position.toInt()
        val size = minOf(count, length - start)
        var copied = 0
        while (copied < size) {
            val chunk = chunks[start / BLOCK]
            val index = start % BLOCK
            val amount = minOf(size - copied, chunk.size - index)
            chunk.copyInto(destination, offset + copied, index, index + amount)
            copied += amount
            start += amount
        }
        return size
    }

    private fun supported(extension: String): Boolean {
        val bytes = chunks.first()
        fun at(index: Int, text: String) = index + text.length <= bytes.size &&
            text.indices.all { bytes[index + it].toInt() == text[it].code }
        fun octet(index: Int) = bytes[index].toInt() and 255
        if (bytes.size < 4) return false
        return when (extension) {
            "wav" -> (at(0, "RIFF") || at(0, "RF64")) && at(8, "WAVE")
            "webm" -> octet(0) == 0x1a && octet(1) == 0x45 && octet(2) == 0xdf && octet(3) == 0xa3
            "mp3", "aac" -> at(0, "ID3") || (octet(0) == 0xff && octet(1) and 0xe0 == 0xe0)
            "mp4", "m4v", "m4a", "mov" -> at(4, "ftyp") || at(4, "moov") || at(4, "mdat") || at(4, "wide")
            else -> false
        }
    }

    companion object {
        private const val MAX_BYTES = 32 * 1024 * 1024
        private const val BLOCK = OfficeContract.CHUNK / 4 * 3

        /** The renderer returns a JSON string containing plain base64. Skip the opening quote so
         * every non-final bridge frame contains full quartets. Holding a second 43 MiB JSON string
         * and a third copy for the decoder can exhaust a phone's heap. */
        fun receive(renderer: OfficeTransport, page: Int, item: SlideMedia, cancelled: () -> Boolean): SlideMediaData {
            val deadline = System.nanoTime() + TimeUnit.SECONDS.toNanos(90)
            fun checkActive() {
                if (cancelled() || Thread.currentThread().isInterrupted) throw InterruptedException()
                if (System.nanoTime() - deadline >= 0) throw TimeoutException()
            }
            checkActive()
            val id = (renderer.call("media", page, item.choice) as? Number)?.toLong() ?: throw IOException()
            var ready = false
            try {
                while (!ready) {
                    checkActive()
                    when (renderer.call("status", id)) {
                        "ok" -> ready = true
                        "" -> Thread.sleep(35)
                        else -> throw IOException()
                    }
                }
                require(renderer.call("take", id, 0, 1) == "\"")
                val blocks = mutableListOf<ByteArray>()
                var position = 1
                var length = 0
                while (true) {
                    checkActive()
                    val chunk = renderer.call("take", id, position, OfficeContract.CHUNK) as? String ?: throw IOException()
                    val end = chunk.endsWith('"')
                    require(chunk.length in 1..OfficeContract.CHUNK && (end || chunk.length == OfficeContract.CHUNK))
                    val data = if (end) chunk.dropLast(1) else chunk
                    if (data.isNotEmpty()) {
                        require(data.length % 4 == 0 && (blocks.isEmpty() || blocks.last().size == BLOCK))
                        val decoded = Base64.getDecoder().decode(data)
                        if (decoded.size > MAX_BYTES - length) throw IOException()
                        blocks.add(decoded)
                        length += decoded.size
                    }
                    if (end) break
                    position += chunk.length
                }
                require(length > 0)
                return SlideMediaData(blocks, length).also { require(it.supported(item.extension)) }
            } finally {
                runCatching { renderer.call(if (ready) "clearResult" else "discard") }
            }
        }
    }
}
