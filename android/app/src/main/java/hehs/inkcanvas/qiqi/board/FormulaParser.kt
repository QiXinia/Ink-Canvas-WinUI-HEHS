package hehs.inkcanvas.qiqi.board

/** Display-only math. There is no macro expansion, file lookup, URL handling or script execution. */
internal sealed interface FormulaNode {
    data class Atom(val text: String, val variable: Boolean = false) : FormulaNode
    data class Row(val items: List<FormulaNode>) : FormulaNode
    data class Space(val em: Float) : FormulaNode
    data class Fraction(val top: FormulaNode, val bottom: FormulaNode, val bar: Boolean = true) : FormulaNode
    data class Root(val index: FormulaNode?, val body: FormulaNode) : FormulaNode
    data class Scripts(val base: FormulaNode, val upper: FormulaNode?, val lower: FormulaNode?,
                       val limits: Boolean) : FormulaNode
    data class Fence(val left: String, val body: FormulaNode, val right: String) : FormulaNode
    data class Matrix(val rows: List<List<FormulaNode>>, val alignments: String) : FormulaNode
    data class Accent(val mark: String, val body: FormulaNode) : FormulaNode
}

/** A failed parse never rewrites the editable source. Unknown commands keep their spelling. */
internal class FormulaParser(private val source: String) {
    class Invalid : Exception()
    class Literal : Exception()

    private var position = 0
    private var nodes = 0
    private val here: Char? get() = source.getOrNull(position)

    fun parse(): FormulaNode {
        if (source.length > FormulaSymbols.MAX_LENGTH) throw Invalid()
        spaces()
        val close = when {
            take("$$") -> "$$"
            take("$") -> "$"
            take("\\(") -> "\\)"
            take("\\[") -> "\\]"
            else -> ""
        }
        val body = row(0) { close.isNotEmpty() && at(close) }
        if (close.isNotEmpty()) expect(close)
        spaces()
        if (here != null) throw Invalid()
        return body
    }

    private fun at(token: String) = source.startsWith(token, position)
    private fun take(token: String): Boolean {
        if (!at(token)) return false
        position += token.length
        return true
    }
    private fun atControl(token: String): Boolean {
        if (!at(token)) return false
        val next = source.getOrNull(position + token.length) ?: return true
        return next !in 'a'..'z' && next !in 'A'..'Z'
    }
    private fun expect(token: String) {
        if (!take(token)) throw Invalid()
    }
    private fun spaces() {
        while (here?.isWhitespace() == true) position++
    }
    private fun count(depth: Int) {
        if (depth > FormulaSymbols.MAX_DEPTH || ++nodes > FormulaSymbols.MAX_NODES) throw Invalid()
    }

    private fun row(depth: Int, stop: () -> Boolean): FormulaNode {
        val items = mutableListOf<FormulaNode>()
        while (true) {
            spaces()
            if (here == null || stop()) break
            val base = atom(depth)
            spaces()
            val limits = when {
                atControl("\\limits") -> { position += "\\limits".length; true }
                atControl("\\nolimits") -> { position += "\\nolimits".length; false }
                else -> base is FormulaNode.Atom && base.text in LIMITS
            }
            var upper: FormulaNode? = null
            var lower: FormulaNode? = null
            spaces()
            while (here == '^' || here == '_') {
                val sup = source[position++] == '^'
                if (if (sup) upper != null else lower != null) throw Invalid()
                val argument = argument(depth)
                if (sup) upper = argument else lower = argument
                spaces()
            }
            if (upper == null && lower == null) items.add(base) else {
                count(depth)
                items.add(FormulaNode.Scripts(base, upper, lower, limits))
            }
        }
        if (items.isEmpty()) throw Invalid()
        if (items.size == 1) return items.single()
        count(depth)
        return FormulaNode.Row(items)
    }

    private fun argument(depth: Int): FormulaNode {
        spaces()
        // A braced argument enters the next level through row().
        return atom(if (here == '{') depth else depth + 1)
    }

    private fun atom(depth: Int): FormulaNode {
        count(depth)
        val c = here ?: throw Invalid()
        position++
        return when (c) {
            '{' -> row(depth + 1) { here == '}' }.also { expect("}") }
            '}', '&', '_', '^', '$' -> throw Invalid()
            '~' -> FormulaNode.Space(.33f)
            '\\' -> command(depth)
            '\'' -> FormulaNode.Atom("′")
            '<', '>', '!' -> FormulaNode.Atom(if (!take("=")) c.toString() else when (c) {
                '<' -> "≤"
                '>' -> "≥"
                else -> "≠"
            })
            else -> {
                val start = position - 1
                if (c.isHighSurrogate() && here?.isLowSurrogate() == true) position++
                FormulaNode.Atom(if (c == '-') "−" else source.substring(start, position),
                    c in 'a'..'z' || c in 'A'..'Z')
            }
        }
    }

    private fun name(): String {
        val start = position
        if (here == null) throw Invalid()
        while (here?.let { it in 'a'..'z' || it in 'A'..'Z' } == true) position++
        if (position == start) position++
        return source.substring(start, position)
    }

    private fun command(depth: Int): FormulaNode {
        val key = name()
        FormulaSymbols.glyphs[key]?.let { return FormulaNode.Atom(it) }
        return when (key) {
            "frac", "dfrac", "tfrac" -> FormulaNode.Fraction(argument(depth), argument(depth))
            "binom" -> {
                count(depth)
                FormulaNode.Fence("(", FormulaNode.Fraction(argument(depth), argument(depth), false), ")")
            }
            "sqrt" -> {
                spaces()
                val index = if (take("[")) row(depth + 1) { here == ']' }.also { expect("]") } else null
                FormulaNode.Root(index, argument(depth))
            }
            "left" -> {
                val left = delimiter()
                val body = row(depth + 1) { atControl("\\right") }
                expect("\\right")
                FormulaNode.Fence(left, body, delimiter())
            }
            "begin" -> matrix(depth)
            "end", "right" -> throw Invalid()
            "text", "textrm", "mbox", "operatorname" -> FormulaNode.Atom(bracedText(depth))
            "mathrm", "mathbf", "mathit", "mathsf", "displaystyle", "textstyle",
            "boldsymbol", "mathcal", "mathbb" -> argument(depth)
            "overline", "bar", "underline", "vec", "hat", "dot", "ddot" ->
                FormulaNode.Accent(key, argument(depth))
            "quad" -> FormulaNode.Space(1f)
            "qquad" -> FormulaNode.Space(2f)
            ",", ":" -> FormulaNode.Space(.17f)
            ";", " " -> FormulaNode.Space(.3f)
            "!" -> FormulaNode.Space(0f)
            "|" -> FormulaNode.Atom("‖")
            "{", "}", "$", "%", "_", "#", "&" -> FormulaNode.Atom(key)
            else -> throw Literal()
        }
    }

    private fun delimiter(): String {
        spaces()
        val escaped = take("\\")
        val token = if (escaped) name() else here?.toString()?.also { position++ } ?: throw Invalid()
        return when (token) {
            "." -> ""
            "(", ")", "[", "]", "{", "}" -> token
            "|" -> if (escaped) "‖" else token
            "lbrace" -> "{"
            "rbrace" -> "}"
            "langle", "<" -> "⟨"
            "rangle", ">" -> "⟩"
            "vert" -> "|"
            "Vert" -> "‖"
            else -> throw Literal()
        }
    }

    /** Text and environment names are read iteratively, including escaped braces in text. */
    private fun bracedText(depth: Int): String {
        spaces()
        expect("{")
        var nested = 1
        val result = StringBuilder()
        while (here != null) {
            if (depth + nested > FormulaSymbols.MAX_DEPTH) throw Invalid()
            val c = source[position++]
            if (c == '\\' && here in ESCAPED) {
                result.append(source[position++])
                continue
            }
            if (c == '{') nested++
            if (c == '}' && --nested == 0) return result.toString()
            result.append(c)
        }
        throw Invalid()
    }

    private fun matrix(depth: Int): FormulaNode {
        val environment = bracedText(depth).trim()
        val sides = when (environment) {
            "matrix", "aligned", "align", "gathered", "array", "smallmatrix" -> null
            "pmatrix" -> "(" to ")"
            "bmatrix" -> "[" to "]"
            "Bmatrix" -> "{" to "}"
            "vmatrix" -> "|" to "|"
            "Vmatrix" -> "‖" to "‖"
            "cases" -> "{" to ""
            else -> throw Literal()
        }
        spaces()
        val spec = if (environment == "array" && here == '{') {
            bracedText(depth).filterNot(Char::isWhitespace).also { column ->
                if (column.any { it !in "lcr" }) throw Literal()
            }
        } else ""
        val rows = mutableListOf<List<FormulaNode>>()
        do {
            val cells = mutableListOf<FormulaNode>()
            do {
                spaces()
                fun boundary() = here == '&' || at("\\\\") || atControl("\\end")
                if (boundary()) {
                    count(depth + 1)
                    cells.add(FormulaNode.Space(.4f))
                } else cells.add(row(depth + 1, ::boundary))
            } while (take("&"))
            rows.add(cells)
        } while (take("\\\\"))
        expect("\\end")
        if (bracedText(depth).trim() != environment) throw Invalid()
        val columns = rows.maxOf { it.size }
        val alignment = when (environment) {
            "cases" -> "l".repeat(columns)
            "align", "aligned" -> "rl".repeat((columns + 1) / 2)
            else -> spec
        }
        val matrix = FormulaNode.Matrix(rows, alignment)
        if (sides == null) return matrix
        count(depth)
        return FormulaNode.Fence(sides.first, matrix, sides.second)
    }

    companion object {
        private val ESCAPED = setOf('{', '}', '$', '&', '%', '_', '#', '\\')
        private val LIMITS = setOf("∑", "∏", "lim", "max", "min", "sup", "inf")
    }
}
