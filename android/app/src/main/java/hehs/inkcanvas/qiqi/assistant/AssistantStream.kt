package hehs.inkcanvas.qiqi.assistant

import org.json.JSONArray
import org.json.JSONObject
import java.io.IOException
import java.io.InterruptedIOException
import java.io.Reader

internal class AssistantResponseException : IOException()
internal class UnsupportedAssistantAction : IOException()

/** A bounded decoder for server-sent events and plain JSON. Only model text reaches the conversation. */
internal class AssistantStream(
    private val protocol: AssistantProtocol, private val token: (String) -> Unit
) {
    private val line = StringBuilder()
    private val data = StringBuilder()
    private var event = ""
    private var seenCr = false
    private var done = false
    private var emitted = 0
    private var received = 0
    private var json: Boolean? = null
    private val ranges = mutableListOf<IntRange>()
    val formulas: List<IntRange> get() = ranges.toList()

    fun read(reader: Reader) {
        val buffer = CharArray(4096)
        while (!done) {
            if (Thread.currentThread().isInterrupted) throw InterruptedIOException()
            val count = reader.read(buffer)
            if (count < 0) break
            for (i in 0 until count) {
                val c = buffer[i]
                if (++received > 4 * 1024 * 1024) throw AssistantResponseException()
                if (received == 1 && c == '\uFEFF') continue
                if (json == null && !c.isWhitespace()) json = c == '{' || c == '['
                if (json == true) {
                    data.append(c)
                    continue
                }
                when {
                    c == '\r' -> { finishLine(); seenCr = true }
                    c == '\n' && seenCr -> seenCr = false
                    c == '\n' -> finishLine()
                    else -> {
                        seenCr = false
                        if (line.length >= MAX_EVENT) throw AssistantResponseException()
                        line.append(c)
                    }
                }
                if (done) break
            }
        }
        if (!done) {
            if (line.isNotEmpty()) finishLine()
            if (data.isNotEmpty()) dispatch()
        }
        if (emitted == 0) throw AssistantResponseException()
    }

    private fun finishLine() {
        val value = line.toString()
        line.setLength(0)
        if (value.isEmpty()) {
            dispatch()
        } else if (value[0] != ':') {
            val key = value.substringBefore(':')
            val part = value.substringAfter(':', "").removePrefix(" ")
            when (key) {
                "event" -> event = part.trim()
                "data" -> {
                    if (data.length + part.length >= MAX_EVENT) throw AssistantResponseException()
                    if (data.isNotEmpty()) data.append('\n')
                    data.append(part)
                }
            }
        }
    }

    private fun dispatch() {
        val kind = event
        val raw = data.toString()
        event = ""
        data.setLength(0)
        if (raw.trim() == "[DONE]" || kind == "done") { done = true; return }
        if (kind == "error") throw AssistantResponseException()
        if (raw.isBlank()) return
        // A TeX group or interval can also start with a brace or bracket.
        if (protocol == AssistantProtocol.Gateway && kind == "formula" && !OBJECT_FRAME.containsMatchIn(raw)) {
            emit(raw, raw.indices)
        } else if (raw.trimStart().startsWith("[")) {
            val batch = parse { JSONArray(raw) }
            for (i in 0 until batch.length()) {
                if (done) break
                frame(kind, batch.optJSONObject(i) ?: throw AssistantResponseException())
            }
        } else if (raw.trimStart().startsWith("{")) {
            frame(kind, parse { JSONObject(raw) })
        } else if (protocol == AssistantProtocol.Gateway && kind in listOf("", "message", "token")) {
            emit(raw)
        } else throw AssistantResponseException()
    }

    private fun <T> parse(decode: () -> T): T = try { decode() }
        catch (_: Exception) { throw AssistantResponseException() }

    private fun emit(text: String, formula: IntRange? = null) {
        if (text.isEmpty()) return
        if (emitted + text.length > MAX_ANSWER) throw AssistantResponseException()
        if (formula != null && !formula.isEmpty() && ranges.size < AssistantFormulas.MAX_COUNT) {
            ranges.add((emitted + formula.first)..(emitted + formula.last))
        }
        emitted += text.length
        token(text)
    }

    private fun chat(frame: JSONObject) {
        val choice = frame.optJSONArray("choices")?.optJSONObject(0) ?: return
        emit(choice.optJSONObject("delta")?.value("content")
            ?: choice.optJSONObject("message")?.value("content") ?: choice.value("text").orEmpty())
        if (!choice.isNull("finish_reason") && choice.value("finish_reason") == "stop") done = true
    }

    private fun frame(event: String, frame: JSONObject) {
        val kind = frame.value("type") ?: event
        if (!frame.isNull("error") || kind in listOf("error", "response.failed", "response.incomplete")) {
            throw AssistantResponseException()
        }
        when (protocol) {
            AssistantProtocol.Chat -> chat(frame)
            AssistantProtocol.Responses -> when (kind) {
                "response.output_text.delta" -> emit(frame.value("delta").orEmpty())
                "response.completed" -> done = true
                "response", "" -> {
                    val direct = frame.value("output_text")
                    if (direct != null) emit(direct)
                    else frame.optJSONArray("output")?.forObjects { item ->
                        if (item.value("type") == "message") item.optJSONArray("content")?.forObjects { part ->
                            if (part.value("type") == "output_text") emit(part.value("text").orEmpty())
                        }
                    }
                }
            }
            AssistantProtocol.Anthropic -> when (kind) {
                "message_stop" -> done = true
                "content_block_delta" -> frame.optJSONObject("delta")?.let { delta ->
                    if (delta.value("type") == "text_delta") emit(delta.value("text").orEmpty())
                }
                "message", "" -> frame.optJSONArray("content")?.forObjects { part ->
                    if (part.value("type") == "text") emit(part.value("text").orEmpty())
                }
            }
            AssistantProtocol.Google -> {
                val choice = frame.optJSONArray("candidates")?.optJSONObject(0)
                choice?.optJSONObject("content")?.optJSONArray("parts")?.forObjects { part ->
                    if (!part.optBoolean("thought")) emit(part.value("text").orEmpty())
                }
                if (choice?.value("finishReason") == "STOP") done = true
            }
            AssistantProtocol.Gateway -> when (kind) {
                "tool_call" -> throw UnsupportedAssistantAction()
                "token", "message", "" -> if (frame.has("choices")) chat(frame) else emit(frame.value("text").orEmpty())
                "step" -> {
                    val latex = frame.value("latex")
                    val line = listOfNotNull(frame.value("text"), latex).joinToString(" ", postfix = "\n")
                    emit(line, latex?.let { (line.lastIndex - it.length) until line.lastIndex })
                }
                "formula" -> frame.value("latex")?.let { emit(it, it.indices) }
                "done" -> done = true
            }
        }
    }

    private fun JSONObject.value(key: String) = opt(key) as? String
    private fun JSONArray.forObjects(step: (JSONObject) -> Unit) {
        for (i in 0 until length()) optJSONObject(i)?.let(step)
    }

    companion object {
        const val MAX_ANSWER = 64_000
        private const val MAX_EVENT = 512 * 1024
        private val OBJECT_FRAME = Regex("""^\s*(?:\[\s*)?\{\s*["']""")
    }
}
