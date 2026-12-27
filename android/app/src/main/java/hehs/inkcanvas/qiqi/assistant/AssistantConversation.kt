package hehs.inkcanvas.qiqi.assistant

import org.json.JSONArray
import org.json.JSONObject
import java.util.UUID

internal val ModelProfile?.conversationScope: String
    get() = if (this == null) "offline" else scope + "\n" + model

internal data class Conversation(val id: String, val scope: String, val turns: List<Turn>) {
    init {
        require(id.length in 1..80 && scope.length in 1..2500)
        require(turns.size in 2..64 && turns.size % 2 == 0)
        require(turns.indices.all { turns[it].user == (it % 2 == 0) && turns[it].text.isNotBlank() })
        require(turns.sumOf { it.text.length.toLong() } <= 160_000)
    }
    val title get() = turns.first().text.lineSequence().first().take(80)

    fun encode(): JSONObject {
        val messages = JSONArray()
        val indices = JSONArray()
        turns.forEachIndexed { at, turn ->
            messages.put(turn.text)
            if (!turn.user) for (range in turn.formulas) {
                indices.put(JSONArray().put(at).put(range.first).put(range.last))
            }
        }
        return obj("id" to id, "scope" to scope, "messages" to messages).apply {
            if (indices.length() > 0) put("formulas", indices)
        }
    }

    companion object {
        fun decode(record: JSONObject): Conversation {
            val texts = record.getJSONArray("messages")
            require(texts.length() <= 64)
            val ranges = Array(texts.length()) { mutableListOf<IntRange>() }
            record.optJSONArray("formulas")?.let { indices ->
                for (i in 0 until minOf(indices.length(), texts.length() * AssistantFormulas.MAX_COUNT)) {
                    val entry = indices.optJSONArray(i) ?: continue
                    val at = entry.optInt(0, -1)
                    if (at !in ranges.indices || at % 2 == 0 || ranges[at].size >= AssistantFormulas.MAX_COUNT) continue
                    val start = entry.optInt(1, -1)
                    val end = entry.optInt(2, -1)
                    if (start >= 0 && end in start until texts.getString(at).length) ranges[at].add(start..end)
                }
            }
            return Conversation(record.getString("id"), record.getString("scope"),
                List(texts.length()) { Turn(it % 2 == 0, texts.getString(it), ranges[it]) })
        }
    }
}

/** Keep drafts and attachments in memory. Only an explicit save writes the visible text. */
internal class AssistantDraft {
    var id: String = UUID.randomUUID().toString()
        private set
    private var destination: String? = null
    fun boundTo(profile: ModelProfile?) = destination == profile.conversationScope
    fun bind(profile: ModelProfile?) {
        if (destination != null && !boundTo(profile)) reset()
        destination = profile.conversationScope
    }

    var input = ""
    val files = mutableListOf<Attachment>()
    val hasImage get() = files.any { it.image.isNotEmpty() }
    var mode = AssistantMode.CHAT
    val messages = mutableListOf<Turn>()
    val hasContext get() = messages.isNotEmpty() || input.isNotBlank() || files.isNotEmpty()

    fun add(file: Attachment) {
        require(files.size < 4 && files.sumOf { it.text.length } + file.text.length <= 100_000)
        require(files.sumOf { it.image.length } + file.image.length <= 8 * 1024 * 1024)
        files.add(file)
    }

    fun removeFile(index: Int) {
        files.removeAt(index)
        if (!hasImage) mode = AssistantMode.CHAT
    }

    private fun recent(limit: Int, maxTurns: Int): List<Turn> {
        var at = messages.size
        var available = limit
        while (at >= 2 && messages.size - at < maxTurns) {
            available -= messages[at - 1].text.length + messages[at - 2].text.length
            if (available < 0) break
            at -= 2
        }
        return messages.drop(at)
    }

    fun request(prompt: String): AssistantRequest {
        require(prompt.isNotBlank() && prompt.length <= 12_000)
        return AssistantRequest(id, recent(160_000 - prompt.length, 64) + Turn(true, prompt), files.toList(),
            if (hasImage) mode else AssistantMode.CHAT)
    }

    fun finish(request: AssistantRequest, reply: String, formulas: List<IntRange> = emptyList()) {
        require(request.sessionId == id && reply.isNotBlank() && reply.length <= AssistantStream.MAX_ANSWER)
        messages += request.history.last()
        val ranges = if (request.mode == AssistantMode.FORMULA && formulas.isEmpty() &&
            AssistantFormulas.simpleExpression(reply)) listOf(reply.indices) else formulas
        messages += Turn(false, reply, ranges)
        val current = recent(160_000, 64)
        messages.clear()
        messages.addAll(current)
        files.clear()
        mode = AssistantMode.CHAT
        input = ""
    }

    fun archive(profile: ModelProfile?) = Conversation(id, profile.conversationScope, messages.toList())

    fun reset() {
        id = UUID.randomUUID().toString()
        input = ""
        mode = AssistantMode.CHAT
        files.clear()
        messages.clear()
    }

    fun restore(record: Conversation, profile: ModelProfile?) {
        require(record.scope == profile.conversationScope)
        reset()
        destination = record.scope
        id = record.id
        messages.addAll(record.turns)
    }
}

internal class AssistantArchive(private val settings: AssistantSettings) {
    private val records = ArrayList<Conversation>()
    init {
        runCatching {
            val array = JSONArray(settings.read().ifBlank { "[]" })
            require(array.length() <= 12)
            for (i in 0 until array.length()) records += Conversation.decode(array.getJSONObject(i))
        }.onFailure { records.clear() }
    }
    fun entries(profile: ModelProfile?) = records.filter { it.scope == profile.conversationScope }

    private fun update(next: List<Conversation>) {
        val array = JSONArray()
        next.forEach { array.put(it.encode()) }
        settings.save(array.toString())
        records.clear()
        records.addAll(next)
    }

    fun save(entry: Conversation) {
        update((listOf(entry) + records.filterNot { it.id == entry.id }).take(12))
    }

    fun remove(id: String) = update(records.filterNot { it.id == id })
    fun others(profile: ModelProfile?) = records.filterNot { it.scope == profile.conversationScope }
}
