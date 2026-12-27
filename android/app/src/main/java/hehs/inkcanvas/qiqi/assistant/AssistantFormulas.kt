package hehs.inkcanvas.qiqi.assistant

import hehs.inkcanvas.qiqi.board.FormulaSource

/** Read-only candidates for an explicit paste. Never interpret an answer as a tool invocation. */
internal object AssistantFormulas {
    const val MAX_COUNT = 12

    /** A transcription can legitimately be a single letter or number, with no TeX markers. */
    fun simpleExpression(answer: String): Boolean {
        if (answer.length > FormulaSource.MAX_EDITABLE) return false
        val text = answer.trim()
        if (text.length == 1 && text.first().isLetterOrDigit()) return true
        return text.any(Char::isDigit) && text.all { it.isDigit() || it in " +-−*/÷×.,()%" }
    }

    fun candidates(text: String, ranges: List<IntRange> = emptyList()): List<String> {
        val values = linkedSetOf<String>()
        fun add(start: Int, end: Int) {
            if (start !in text.indices || end !in start + 1..text.length || end - start > FormulaSource.MAX_EDITABLE) return
            val latex = text.substring(start, end)
            if (latex.isNotBlank()) values.add(latex)
        }
        for (range in ranges.take(MAX_COUNT)) add(range.first, range.last + 1)
        if (values.isNotEmpty()) return values.toList()

        // Scan each span once. Ignore code samples unless they are explicitly tagged as math.
        var pos = 0
        while (pos < text.length && values.size < MAX_COUNT) {
            if (text.startsWith("```", pos)) {
                val newline = text.indexOf('\n', pos + 3)
                if (newline < 0) break
                val end = text.indexOf("```", newline + 1)
                if (end < 0) break
                val tag = text.substring(pos + 3, newline).trim().lowercase()
                if (tag in listOf("tex", "latex", "math")) {
                    var until = end
                    if (text.getOrNull(until - 1) == '\n') until--
                    if (text.getOrNull(until - 1) == '\r') until--
                    add(newline + 1, until)
                }
                pos = end + 3
                continue
            }
            val close = when {
                text.startsWith("`", pos) -> "`"
                text.startsWith("\\(", pos) -> "\\)"
                text.startsWith("\\[", pos) -> "\\]"
                text.startsWith("$$", pos) -> "$$"
                text[pos] == '$' -> "$"
                text[pos] == '\\' -> { pos += 2; continue }
                else -> { pos++; continue }
            }
            val start = pos + close.length
            pos = start
            while (pos < text.length && !text.startsWith(close, pos)) {
                pos += if (text[pos] == '\\') 2 else 1
            }
            if (pos >= text.length) break
            if (close != "`" && (close != "$" || plausibleInline(text, start, pos))) add(start, pos)
            pos += close.length
        }
        if (values.isEmpty() && text.length <= FormulaSource.MAX_EDITABLE) {
            val trimmed = text.trim()
            val marker = trimmed.any { it in "^_²³=∫∑√≤≥" } || trimmed.startsWith('\\')
            if (marker && !trimmed.startsWith("\\(") && !trimmed.startsWith("\\[") &&
                trimmed.none { it in "$`:@。！？\r\n" || it.code in 0x3400..0x9fff } &&
                (trimmed.startsWith('\\') || !prose.containsMatchIn(trimmed))) {
                add(0, text.length)
            }
        }
        return values.toList()
    }

    private val prose = Regex("""(?:^|\s)[a-zA-Z]{3,}(?:\s|$)""")

    private fun plausibleInline(text: String, start: Int, end: Int) =
        start < end && !text[start].isWhitespace() && !text[end - 1].isWhitespace() &&
            (start until end).none { text[it] in "\r\n" }
}
