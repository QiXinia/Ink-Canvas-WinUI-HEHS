package hehs.inkcanvas.qiqi.assistant

import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test
import java.io.ByteArrayOutputStream
import java.io.File
import java.io.InterruptedIOException
import java.io.StringReader
import java.net.URL
import java.security.cert.Certificate
import javax.net.ssl.HttpsURLConnection

class AssistantWireTest {
    private val endpoint = "https://test.example/v1"
    private fun profile(protocol: AssistantProtocol = AssistantProtocol.Chat) =
        ModelProfile("one", "Test", endpoint, "demo", protocol)
    private val request = AssistantRequest("local", listOf(Turn(true, "上文"), Turn(false, "解题"), Turn(true, "提问")),
        listOf(Attachment("a.txt", "附加正文"), Attachment("p.jpg", image = "YWJjZA==")))

    private fun decode(protocol: AssistantProtocol, text: String): String {
        val result = StringBuilder()
        val input = object : StringReader(text) {
            override fun read(cbuf: CharArray, off: Int, len: Int) = super.read(cbuf, off, 1)
        }
        AssistantStream(protocol) { result.append(it) }.read(input)
        return result.toString()
    }

    @Test fun sharedMobileFixturesSupportDirectProviders() {
        val file = listOf(File("shared/assistant/providers.json"), File("../../shared/assistant/providers.json"))
            .first { it.isFile }
        val cases = JSONArray(file.readText())
        assertEquals(4, cases.length())
        repeat(cases.length()) { i ->
            val item = cases.getJSONObject(i)
            val config = profile(AssistantProtocol.valueOf(item.getString("protocol")))
            assertEquals(endpoint + item.getString("suffix"), config.target())
            assertTrue(config.headers("dummy").getValue(item.getString("header")).endsWith("dummy"))
            val body = request.payload(config)
            val turns = body.optJSONArray("messages") ?: body.optJSONArray("input") ?: body.getJSONArray("contents")
            val last = turns.getJSONObject(turns.length() - 1)
            assertTrue(last.toString().contains("附加正文"))
            assertTrue(last.toString().contains("YWJjZA=="))
            assertFalse(turns.getJSONObject(turns.length() - 2).toString().contains("附加正文"))
            if (config.protocol == AssistantProtocol.Responses) assertFalse(body.getBoolean("store"))
            assertEquals("正文", decode(config.protocol, "\uFEFF: ping\r\ndata: " + item.getJSONObject("frame") +
                "\r\n\r\ndata: [DONE]\r\n\r\ndata: {\"error\":1}\n\n"))
        }
    }

    @Test fun plainJsonAndSseFramesAreSeparatedFromPrivateAndExternalActions() {
        assertEquals("解答", decode(AssistantProtocol.Chat, """{"choices":[{"message":{"content":"解答"}}]}"""))
        assertEquals("text", decode(AssistantProtocol.Responses,
            """{"output":[{"type":"message","content":[{"type":"output_text","text":"text"}]}]}"""))
        assertEquals("only", decode(AssistantProtocol.Anthropic,
            """{"type":"message","content":[{"type":"thinking","text":"secret"},{"type":"text","text":"only"}]}"""))
        assertEquals("αβ", decode(AssistantProtocol.Gateway, "event: token\ndata: α\n\ndata: β"))
        assertEquals("one\ntwo", decode(AssistantProtocol.Gateway, "data: one\ndata: two"))
        assertEquals("x²", decode(AssistantProtocol.Gateway, "event: formula\ndata: {\"latex\":\"x²\"}\n\n"))
        assertThrows(UnsupportedAssistantAction::class.java) {
            decode(AssistantProtocol.Gateway, "data: {\"type\":\"tool_call\",\"name\":\"write\"}\n\n")
        }
        val packet = request.payload(profile(AssistantProtocol.Gateway))
        assertEquals(2, packet.getJSONArray("attachments").length())
        assertEquals("YWJjZA==", packet.getJSONArray("attachments").getJSONObject(1).getString("ImageBase64"))
    }

    @Test fun malformedOversizeAndProviderFailuresAreNotEchoed() {
        for (packet in listOf("event: error\ndata: request-credential", "data: {invalid",
            "data: {\"error\":{\"message\":\"request-credential\"}}", "data: [DONE]",
            "data: " + "a".repeat(64_001), "data: " + "b".repeat(524_290))) {
            val failure = assertThrows(AssistantResponseException::class.java) {
                decode(AssistantProtocol.Gateway, packet)
            }
            assertNull(failure.message)
        }
    }

    @Test fun profileScopeRejectsUntrustedUrlsAndInvalidHeaders() {
        listOf("http://test.example", "https://test.example#secret", "https://test.example?auth=x",
            "https://user:pass@test.example", "https://test.example/../../", "https://test.example/%2e%2e/v1",
            "https://test.example:/v1", "https://test.example:65537/v1",
            "https://test.example\\@evil.example").forEach { url ->
            assertTrue(url, runCatching { profile().copy(endpoint = url) }.isFailure)
        }
        assertFalse(profile().headers("").containsKey("Authorization"))
        assertThrows(IllegalArgumentException::class.java) { profile().headers("key\r\nOther: value") }
        assertEquals(endpoint + "/messages", profile(AssistantProtocol.Anthropic)
            .copy(endpoint = endpoint + "/chat/completions").target())
        assertTrue(profile(AssistantProtocol.Google).copy(model = "models/two units/x").target()
            .endsWith("/models/two%20units%2Fx:streamGenerateContent?alt=sse"))
    }

    @Test fun profilesNeverCarrySavedKeysToAnotherHostOrProtocol() {
        val settings = object : AssistantSettings {
            var data = ""
            override fun read() = data
            override fun save(value: String) { data = value }
        }
        val secrets = object : ProfileSecrets {
            val bindings = mutableMapOf<String, String>()
            override fun seal(scope: String, key: String): String { bindings[scope] = key; return "sealed" }
            override fun unseal(scope: String, record: String) = bindings.getValue(scope)
        }
        val store = AssistantProfiles(settings, secrets)
        val entry = profile()
        store.upsert(entry, "demo-secret")
        assertFalse(settings.data.contains("demo-secret"))
        store.upsert(entry.copy(name = "changed"), null)
        val loaded = AssistantProfiles(settings, secrets)
        assertEquals("demo-secret", loaded.key(requireNotNull(loaded.active)))
        for (other in listOf(entry.copy(endpoint = "https://other.example"),
            entry.copy(protocol = AssistantProtocol.Anthropic))) {
            assertThrows(IllegalArgumentException::class.java) { loaded.upsert(other, null) }
            assertFalse(loaded.hasKey(other))
        }
        loaded.upsert(entry, "")
        assertFalse(loaded.hasKey(entry))
        loaded.select(null)
        assertNull(AssistantProfiles(settings, secrets).active)
        loaded.delete(entry.id)
        assertTrue(AssistantProfiles(settings, secrets).all.isEmpty())
    }

    @Test fun archivesContainOnlyTheVisibleTurnsAndStayWithTheirOriginalProfile() {
        val store = object : AssistantSettings {
            var data = ""
            override fun read() = data
            override fun save(value: String) { data = value }
        }
        val draft = AssistantDraft()
        val model = profile()
        draft.bind(model)
        draft.input = "Document question"
        draft.add(Attachment("first.jpg", image = "image-token"))
        draft.add(Attachment("private.txt", text = "private-reference"))
        val copy = draft.request(draft.input)
        assertEquals(2, copy.attachments.size)
        draft.finish(copy, "Visible answer")
        assertEquals(0, draft.files.size)
        val archive = AssistantArchive(store)
        archive.save(draft.archive(model))
        assertFalse(store.data.contains("image-token") || store.data.contains("private-reference"))
        val entry = AssistantArchive(store).entries(model).single()
        assertEquals(2, entry.turns.size)
        assertTrue(archive.entries(model.copy(model = "other")).isEmpty())
        assertThrows(IllegalArgumentException::class.java) { draft.restore(entry, null) }
        draft.bind(null)
        assertFalse(draft.hasContext)
        draft.restore(entry, model)
        assertEquals("Visible answer", draft.messages.last().text)
        archive.remove(entry.id)
        assertTrue(AssistantArchive(store).entries(model).isEmpty())
    }

    @Test fun contextPruningAlwaysRetainsCompletePairsAndRejectsStaleReplies() {
        val draft = AssistantDraft()
        repeat(40) { i -> draft.finish(draft.request("question $i"), "answer $i" + "x".repeat(6000)) }
        val request = draft.request("continue")
        assertEquals(1, request.history.size % 2)
        assertTrue(request.history.size <= 65)
        assertTrue(request.history.sumOf { it.text.length } <= 160000)
        request.history.forEachIndexed { index, turn -> assertEquals(index % 2 == 0, turn.user) }
        assertTrue(request.history.first().text.startsWith("question "))
        draft.reset()
        assertThrows(IllegalArgumentException::class.java) { draft.finish(request, "late answer") }
        assertTrue(draft.messages.isEmpty())
    }

    @Test fun attachmentDecodeRejectsBinaryInvalidUtf8EmptyAndOversizeInput() {
        assertEquals("hello", AssistantFiles.text("\uFEFFhello".toByteArray()))
        for (data in listOf(byteArrayOf(0, 1), byteArrayOf(-1), ByteArray(0), byteArrayOf(32),
            ByteArray(100001) { 65 }, ByteArray(128 * 1024 + 1) { 65 })) {
            assertTrue(runCatching { AssistantFiles.text(data) }.isFailure)
        }
        val draft = AssistantDraft()
        draft.add(Attachment("a", text = "x".repeat(60_000)))
        assertThrows(IllegalArgumentException::class.java) { draft.add(Attachment("b", text = "b".repeat(40_001))) }
        assertEquals(1, draft.files.size)
    }

    private class Replay(url: URL, val status: Int, val body: String) : HttpsURLConnection(url) {
        val bytes = ByteArrayOutputStream()
        var closed = false
        override fun getOutputStream() = bytes
        override fun getInputStream() = body.byteInputStream()
        override fun getResponseCode() = status
        override fun connect() = Unit
        override fun disconnect() { closed = true }
        override fun usingProxy() = false
        override fun getCipherSuite() = ""
        override fun getLocalCertificates(): Array<Certificate>? = null
        override fun getServerCertificates(): Array<Certificate> = emptyArray()
    }

    @Test fun transportDisablesRedirectsAndClosesAfterSuccessErrorAndCancel() {
        for (status in listOf(200, 307, 401, 503)) {
            val connection = Replay(URL(endpoint), status, "data: 答案\n\ndata: [DONE]\n\n")
            val call = AssistantCall { connection }
            val answer = StringBuilder()
            val result = runCatching {
                call.execute(profile(AssistantProtocol.Gateway), "secret", request) { answer.append(it) }
            }
            if (status == 200) assertEquals("答案", answer.toString())
            else {
                assertEquals("", answer.toString())
                assertEquals(status, (result.exceptionOrNull() as AssistantHttpException).status)
            }
            assertEquals("POST", connection.requestMethod)
            assertFalse(connection.instanceFollowRedirects)
            assertFalse(connection.useCaches)
            assertEquals("Bearer secret", connection.getRequestProperty("Authorization"))
            assertFalse(connection.bytes.toString("UTF-8").contains("secret"))
            assertTrue(connection.closed)
        }
        val replay = Replay(URL(endpoint), 200, "data: A\n\ndata: B\n\n")
        val call = AssistantCall { replay }
        val output = StringBuilder()
        assertThrows(InterruptedIOException::class.java) {
            call.execute(profile(AssistantProtocol.Gateway), "", request) { output.append(it); call.cancel() }
        }
        assertEquals("A", output.toString())
        assertTrue(replay.closed)
        val beforeSend = AssistantCall { throw AssertionError() }
        beforeSend.cancel()
        assertThrows(InterruptedIOException::class.java) { beforeSend.execute(profile(), "", request) {} }
    }
}
