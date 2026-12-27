package hehs.inkcanvas.qiqi.assistant

import org.json.JSONArray
import org.junit.Assert.*
import org.junit.Test

class AssistantFormulaTest {
    @Test fun imageModesUseTheSelectedProviderExactlyOnceAndResetAfterRemovalOrSuccess() {
        val draft = AssistantDraft()
        draft.add(Attachment("note", text = "attachment-text"))
        draft.add(Attachment("formula.jpg", image = "aW1hZ2VfMQ=="))
        draft.add(Attachment("another.jpg", image = "aW1hZ2VfMg=="))
        for (mode in AssistantMode.entries) {
            draft.mode = mode
            val request = draft.request("进行转写")
            for (protocol in AssistantProtocol.entries) {
                val payload = request.payload(ModelProfile("one", "Test", "https://test.example/v1", "model", protocol))
                val serialized = payload.toString()
                for (value in listOf("attachment-text", "aW1hZ2VfMQ==", "aW1hZ2VfMg==")) {
                    assertEquals("$mode $protocol $value", 1, serialized.split(value).size - 1)
                }
                if (mode == AssistantMode.FORMULA) assertTrue(serialized.contains("转写附件"))
                if (protocol == AssistantProtocol.Gateway) {
                    assertEquals(mode.wire, payload.getString("mode"))
                    assertEquals(if (mode == AssistantMode.CHAT) "" else "aW1hZ2VfMQ==", payload.getString("imageBase64"))
                } else assertFalse(payload.has("mode"))
            }
        }
        draft.removeFile(1)
        assertEquals(AssistantMode.SHAPE, draft.mode)
        draft.removeFile(1)
        assertEquals(AssistantMode.CHAT, draft.mode)
        draft.add(Attachment("example.png", image = "abcd"))
        draft.mode = AssistantMode.FORMULA
        draft.finish(draft.request("识别"), "Ω")
        assertEquals(listOf(0..0), draft.messages.last().formulas)
        assertEquals(AssistantMode.CHAT, draft.request("再来一个").mode)
        assertFalse(draft.hasImage)
        draft.finish(draft.request("普通问答"), "Ω")
        assertTrue(draft.messages.last().formulas.isEmpty())
        assertFalse(AssistantFormulas.simpleExpression("无法读取图片"))
        assertTrue(AssistantFormulas.simpleExpression(" 3 / 4 "))
    }

    @Test fun taggedGatewayRangesMatchVisibleTextAfterArchiveWithoutRewritingHistory() {
        val response = buildString {
            append("event: token\ndata: 字母\n\n")
            append("event: formula\ndata: {\"latex\":\"Ω\"}\n\n")
            append("data: {\"type\":\"step\",\"text\":\"求解\",\"latex\":\"x^2\"}\n\n")
            append("event: formula\ndata: +42\n\n")
        }
        val answer = StringBuilder()
        val decoder = AssistantStream(AssistantProtocol.Gateway) { answer.append(it) }
        decoder.read(response.reader())
        assertEquals("字母Ω求解 x^2\n+42", answer.toString())
        val draft = AssistantDraft()
        draft.finish(draft.request("问题"), answer.toString(), decoder.formulas)
        val record = draft.archive(null).encode()
        val copy = Conversation.decode(record)
        assertEquals(draft.messages, copy.turns)
        val turn = copy.turns.last()
        assertEquals(listOf("Ω", "x^2", "+42"), AssistantFormulas.candidates(turn.text, turn.formulas))
        val profile = ModelProfile("one", "Test", "https://test.example/v1", "demo", AssistantProtocol.Chat)
        val payload = draft.request("继续").payload(profile)
        assertFalse(payload.toString().contains("formulas"))
        assertTrue(payload.getJSONArray("messages").toString().contains("字母Ω求解 x^2"))
        record.put("formulas", JSONArray("[[0,0,1],[1,-5,2],[1,0,100000],null]"))
        assertTrue(Conversation.decode(record).turns.all { it.formulas.isEmpty() })
        record.remove("formulas")
        assertEquals(turn.text, Conversation.decode(record).turns.last().text)
    }

    @Test fun markdownTexAndBareNotationStayDistinctFromCodeOrMoney() {
        val answer = "结果 \\(x^2\\) 和 \\[y_1\\]，\u0024\u0024z=1\u0024\u0024，\u0024k\u0024。```latex\r\n\\frac{1}{2}\r\n```"
        assertEquals(listOf("x^2", "y_1", "z=1", "k", "\\frac{1}{2}"), AssistantFormulas.candidates(answer))
        for (source in listOf("x = 1", "\\frac{a}{b}", "  \\int_0^1 x \\, dx", "x²", "πr^2")) {
            assertEquals(listOf(source), AssistantFormulas.candidates(source))
        }
        for (nonMath in listOf("`x_1`", "```kotlin\nval s = \"\\(a\\)\"\n```", "$10 and $20", "说明 x=1。",
                "The answer is a=1", "https://example.net?p=1", "简短说明", "\\(unterminated", "$$")) {
            assertTrue(nonMath, AssistantFormulas.candidates(nonMath).isEmpty())
        }
    }

    @Test fun gatewayKeepsRawTexGroupsDistinctFromJsonFrames() {
        val source = "event: formula\ndata: {x}^2\n\nevent: formula\ndata: [0,1]\n\n" +
            "event: formula\ndata: { \"latex\" : \"x+1\" }\n\n"
        val answer = StringBuilder()
        val stream = AssistantStream(AssistantProtocol.Gateway) { answer.append(it) }
        stream.read(source.reader())
        assertEquals(listOf("{x}^2", "[0,1]", "x+1"), AssistantFormulas.candidates(answer.toString(), stream.formulas))
        assertThrows(UnsupportedAssistantAction::class.java) {
            val call = "event: formula\ndata: { \"type\":\"tool_call\" }\n\n"
            AssistantStream(AssistantProtocol.Gateway) {}.read(call.reader())
        }
    }

    @Test fun boundedSuggestionsHandleUntrustedRepliesAndMalformedRanges() {
        val answer = (1..2000).joinToString { "\\(x_$it\\)" }
        val broken = listOf(Int.MAX_VALUE..Int.MAX_VALUE, -5..2, 2..Int.MAX_VALUE)
        assertEquals(AssistantFormulas.MAX_COUNT, AssistantFormulas.candidates(answer, broken).size)
        assertTrue(AssistantFormulas.candidates("\\[" + "t".repeat(60000) + "\\]").isEmpty())
        assertTrue(AssistantFormulas.candidates("`".repeat(60000)).isEmpty())
    }
}
