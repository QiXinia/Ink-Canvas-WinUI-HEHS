package hehs.inkcanvas.qiqi.assistant

import org.json.JSONArray
import org.json.JSONObject
import java.net.URI
import java.net.URLEncoder

internal enum class AssistantProtocol(val label: String) {
    Gateway("Ink Canvas"), Chat("OpenAI Chat"), Responses("OpenAI Responses"),
    Anthropic("Anthropic Messages"), Google("Google Gemini")
}

/** One-turn image tasks use the same wire mode names as the HarmonyOS assistant. */
internal enum class AssistantMode(val wire: String, val instruction: String) {
    CHAT("chat", ""),
    FORMULA("formula", "\n转写附件中的手写或印刷公式，每个表达式单独放在 \\[ 与 \\] 之间。无法辨认时请指出，不要猜测。"),
    SOLVE("solve", "\n求解附件中的题目，先给结论，再分步说明推导。每一步的公式单独放在 \\[ 与 \\] 之间。"),
    SHAPE("shape", "\n识别附件中的几何图形，分别说明已知条件与可以推导的性质。");

    val label get() = "controls.assistant.mode.$wire"
}

internal data class ModelProfile(
    val id: String,
    val name: String,
    val endpoint: String,
    val model: String,
    val protocol: AssistantProtocol
) {
    init {
        require(id.matches(Regex("[A-Za-z0-9_-]{1,80}")))
        require(name.isNotBlank() && name.length <= 96 && name.none(Char::isISOControl))
        require(model.isNotBlank() && model.length <= 256 && model.none(Char::isISOControl))
        require(endpoint.length in 1..2048 && endpoint.none { it.isISOControl() || it == '\\' })
        val uri = URI(endpoint)
        require(uri.scheme.equals("https", ignoreCase = true) && !uri.host.isNullOrBlank() && uri.rawUserInfo == null)
        require(uri.port == -1 || uri.port in 1..65535)
        require(uri.rawFragment == null && uri.rawQuery == null && uri.normalize() == uri)
        require(uri.rawAuthority.none { it == '%' } && !uri.rawAuthority.endsWith(':'))
        require(uri.path.split('/').none { it == "." || it == ".." })
        require(uri.path.none { it.isISOControl() || it == '\\' })
    }

    val scope: String get() = listOf(id, protocol.name, endpoint).joinToString("\n")
    fun target(): String {
        if (protocol == AssistantProtocol.Gateway) return endpoint
        val base = endpoint.trimEnd('/').replace(Regex("/(chat/completions|messages|responses)$", RegexOption.IGNORE_CASE), "")
        return when (protocol) {
            AssistantProtocol.Chat -> "$base/chat/completions"
            AssistantProtocol.Responses -> "$base/responses"
            AssistantProtocol.Anthropic -> "$base/messages"
            AssistantProtocol.Google -> {
                val root = base.replace(Regex("/models/[^/]+:(?:streamGenerateContent|generateContent)$", RegexOption.IGNORE_CASE), "")
                val id = model.removePrefix("models/")
                require(id.isNotBlank())
                val encoded = URLEncoder.encode(id, "UTF-8").replace("+", "%20")
                "$root/models/$encoded:streamGenerateContent?alt=sse"
            }
            else -> endpoint
        }
    }

    fun headers(key: String): Map<String, String> {
        validateKey(key)
        return buildMap {
            put("Content-Type", "application/json")
            put("Accept", "text/event-stream")
            if (protocol == AssistantProtocol.Anthropic) put("anthropic-version", "2023-06-01")
            if (key.isNotEmpty()) when (protocol) {
                AssistantProtocol.Anthropic -> put("x-api-key", key)
                AssistantProtocol.Google -> put("x-goog-api-key", key)
                else -> put("Authorization", "Bearer $key")
            }
        }
    }
}

internal fun validateKey(key: String) {
    require(key.length <= 4096 && key.all { it.code in 33..126 })
}

internal data class Turn(val user: Boolean, val text: String, val formulas: List<IntRange> = emptyList())
internal data class Attachment(
    val name: String, val text: String = "", val image: String = "",
    // Small local JPEG for the attachment row. Not part of a provider payload or a saved conversation.
    val thumbnail: ByteArray? = null
) {
    init {
        require(name.isNotBlank() && name.length <= 256 && name.none(Char::isISOControl))
        require(text.isNotBlank() || image.isNotEmpty())
        require(text.length <= 100_000 && image.length <= 4 * 1024 * 1024)
        require(thumbnail == null || (image.isNotEmpty() && thumbnail.size in 1..192 * 1024))
    }
}

internal data class AssistantRequest(
    val sessionId: String,
    val history: List<Turn>,
    val attachments: List<Attachment> = emptyList(),
    val mode: AssistantMode = AssistantMode.CHAT
) {
    init {
        require(history.isNotEmpty() && history.last().user && history.size <= 65)
        require(history.sumOf { it.text.length.toLong() } <= 160_000L)
        require(attachments.size <= 4 && attachments.sumOf { it.text.length } <= 100_000)
        require(attachments.sumOf { it.image.length } <= 8 * 1024 * 1024)
        require(mode == AssistantMode.CHAT || attachments.any { it.image.isNotEmpty() })
    }

    private fun imagePart(protocol: AssistantProtocol, image: String): JSONObject {
        val url = "data:image/jpeg;base64,$image"
        return when (protocol) {
            AssistantProtocol.Anthropic -> obj("type" to "image", "source" to
                obj("type" to "base64", "media_type" to "image/jpeg", "data" to image))
            AssistantProtocol.Google -> obj("inlineData" to obj("mimeType" to "image/jpeg", "data" to image))
            AssistantProtocol.Responses -> obj("type" to "input_image", "image_url" to url)
            else -> obj("type" to "image_url", "image_url" to obj("url" to url))
        }
    }

    fun payload(profile: ModelProfile, system: String = SYSTEM + mode.instruction): JSONObject {
        val protocol = profile.protocol
        val messages = JSONArray()
        if (protocol == AssistantProtocol.Chat || protocol == AssistantProtocol.Gateway) {
            messages.put(obj("role" to "system", "content" to system))
        }
        if (protocol == AssistantProtocol.Gateway) {
            for (turn in history) messages.put(obj("role" to (if (turn.user) "user" else "assistant"), "content" to turn.text))
            val files = JSONArray()
            // The gateway expects the image to recognize at the top level. Send its bytes only once.
            val primary = if (mode == AssistantMode.CHAT) -1 else attachments.indexOfFirst { it.image.isNotEmpty() }
            for ((index, file) in attachments.withIndex()) {
                if (index == primary && file.text.isBlank()) continue
                val part = obj("Name" to file.name, "Text" to file.text)
                if (index != primary && file.image.isNotEmpty()) part.put("ImageBase64", file.image)
                files.put(part)
            }
            return obj("model" to profile.model, "mode" to mode.wire, "sessionId" to sessionId, "messages" to messages,
                "attachments" to files, "imageBase64" to attachments.getOrNull(primary)?.image.orEmpty(),
                "inkStrokes" to JSONArray(), "viewport" to JSONObject())
        }

        for ((index, turn) in history.withIndex()) {
            val current = index == history.lastIndex
            val text = buildString {
                append(turn.text)
                if (current) for (file in attachments) if (file.text.isNotBlank()) {
                    append("\n\n[").append(file.name).append("]\n").append(file.text)
                }
            }
            val images = if (current) attachments.filter { it.image.isNotEmpty() } else emptyList()
            val part = obj("text" to text)
            if (protocol != AssistantProtocol.Google) part.put("type",
                if (protocol == AssistantProtocol.Responses) "input_text" else "text")
            val parts = JSONArray().put(part)
            for (file in images) parts.put(imagePart(protocol, file.image))
            if (protocol == AssistantProtocol.Google) {
                messages.put(obj("role" to (if (turn.user) "user" else "model"), "parts" to parts))
            } else {
                val content: Any = if (images.isEmpty()) text else parts
                messages.put(obj("role" to (if (turn.user) "user" else "assistant"), "content" to content))
            }
        }
        if (protocol == AssistantProtocol.Google) {
            val instructions = obj("parts" to JSONArray().put(obj("text" to system)))
            return obj("systemInstruction" to instructions, "contents" to messages)
        }
        val payload = obj("model" to profile.model, "stream" to true)
        if (protocol == AssistantProtocol.Responses) {
            payload.put("instructions", system).put("input", messages).put("store", false)
        } else {
            payload.put("messages", messages)
            if (protocol == AssistantProtocol.Anthropic) payload.put("system", system).put("max_tokens", 4096)
        }
        return payload
    }

    companion object {
        const val SYSTEM = "你是课堂白板 AI 助教，使用用户提问的语言回答，公式使用 LaTeX（行内 \$...\$，块级 \$\$...\$\$）。"
    }
}

internal fun obj(vararg values: Pair<String, Any>) = JSONObject().apply {
    for ((key, value) in values) put(key, value)
}
