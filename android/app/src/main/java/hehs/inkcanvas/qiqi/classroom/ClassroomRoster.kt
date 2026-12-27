package hehs.inkcanvas.qiqi.classroom

import java.io.ByteArrayOutputStream
import java.io.InputStream
import java.nio.ByteBuffer
import java.nio.charset.CharacterCodingException
import java.nio.charset.Charset

/** One name per line or a comma/tab table, with the same heading and escaping rules as ClassroomRoster.ts. */
internal object ClassroomRoster {
    const val MAX_BYTES = 8 * 1024 * 1024
    const val MAX_NAMES = 10_000
    const val MAX_EDITOR = 128 * 1024
    const val MAX_RULES = 16 * 1024
    private val headings = setOf("姓名", "名字", "name", "student name")

    fun read(input: InputStream): List<String> {
        val out = ByteArrayOutputStream()
        val buffer = ByteArray(16 * 1024)
        while (true) {
            val count = input.read(buffer)
            if (count < 0) break
            require(count > 0 && count <= MAX_BYTES - out.size())
            out.write(buffer, 0, count)
        }
        val bytes = out.toByteArray()
        val text = when {
            bytes.size >= 2 && ((bytes[0] == 0xff.toByte() && bytes[1] == 0xfe.toByte()) ||
                (bytes[0] == 0xfe.toByte() && bytes[1] == 0xff.toByte())) -> decode(bytes, Charsets.UTF_16)
            else -> try {
                decode(bytes, Charsets.UTF_8)
            } catch (_: CharacterCodingException) {
                decode(bytes, Charset.forName("GB18030"))
            }
        }
        return parse(text)
    }

    private fun decode(bytes: ByteArray, encoding: Charset): String =
        encoding.newDecoder().decode(ByteBuffer.wrap(bytes)).toString()

    fun parse(text: String): List<String> {
        require('\u0000' !in text)
        val rows = text.trimStart('\uFEFF').lineSequence().filter(String::isNotBlank).iterator()
        if (!rows.hasNext()) return emptyList()
        val first = rows.next()
        val delimiter = if ('\t' in first) '\t' else ','
        val header = fields(first, delimiter)
        val nameColumn = header.indexOfFirst { it.trim().lowercase() in headings }
        val names = mutableListOf<String>()
        var characters = 0
        fun add(row: List<String>) {
            val name = row.getOrNull(maxOf(0, nameColumn))?.trim().orEmpty()
            if (name.isEmpty()) return
            characters += name.length + 1
            require(name.length <= 128 && characters <= MAX_EDITOR && names.size < MAX_NAMES)
            names += name
        }
        if (nameColumn < 0) add(header)
        while (rows.hasNext()) add(fields(rows.next(), delimiter))
        return names
    }

    /** Keep imported quoted commas and a first participant literally named "Name" across re-editing. */
    fun editable(names: List<String>): String {
        val heading = if (names.firstOrNull()?.lowercase() in headings) "Name\n" else ""
        return heading + names.joinToString("\n") { name ->
            if (name.any { it == ',' || it == '\t' || it == '"' }) "\"${name.replace("\"", "\"\"")}\"" else name
        }
    }

    fun fields(row: String, delimiter: Char): List<String> {
        require(row.length <= 65536)
        val output = mutableListOf<String>()
        val field = StringBuilder()
        var quoted = false
        var offset = 0
        while (offset < row.length) {
            val value = row[offset++]
            if (value == '"') {
                if (quoted && row.getOrNull(offset) == '"') {
                    field.append('"')
                    offset++
                } else quoted = !quoted
            } else if (!quoted && value == delimiter) {
                require(output.size < 511)
                output += field.toString()
                field.clear()
            } else field.append(value)
        }
        output += field.toString()
        return output
    }

    fun applyRules(names: List<String>, rules: String): List<String> {
        require(rules.length <= MAX_RULES)
        // Work backwards so an ordered A-->B, B-->C chain costs one lookup per pupil.
        val replacements = mutableMapOf<String, String>()
        for (line in rules.lines().asReversed()) {
            val rule = line.trim()
            val split = rule.indexOf("-->")
            if (split < 0) continue
            val replacement = rule.substring(split + 3)
            require(replacement.length <= 128)
            replacements[rule.substring(0, split)] = replacements[replacement] ?: replacement
        }
        return names.map { replacements[it] ?: it }.filter(String::isNotBlank)
    }
}
