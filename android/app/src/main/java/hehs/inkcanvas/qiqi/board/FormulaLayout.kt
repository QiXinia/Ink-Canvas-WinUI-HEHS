package hehs.inkcanvas.qiqi.board

import kotlin.math.max

internal data class FormulaMetrics(val width: Float, val ascent: Float, val descent: Float)
internal fun interface FormulaMeasure {
    fun measure(text: String, size: Float, italic: Boolean): FormulaMetrics
}

/** A measured display list, relative to the top left of the formula. No Android dependencies. */
internal sealed interface FormulaMark {
    data class Glyph(val text: String, val size: Float, val italic: Boolean,
                     val x: Float, val baseline: Float) : FormulaMark
    data class Line(val x: Float, val y: Float, val endX: Float, val endY: Float, val width: Float) : FormulaMark
}

internal data class FormulaBox(
    val width: Float, val height: Float, val baseline: Float, val marks: List<FormulaMark>
) {
    val descent get() = height - baseline
}

internal class FormulaLayout private constructor(
    val source: String, val mode: Mode, val box: FormulaBox?, val features: Set<String>
) {
    enum class Mode { LAYOUT, FALLBACK, LITERAL }

    companion object {
        fun create(source: String, size: Float, measure: FormulaMeasure): FormulaLayout {
            require(size.isFinite() && size > 0f)
            val node = try { FormulaParser(source).parse() }
            catch (_: FormulaParser.Invalid) { return FormulaLayout(source, Mode.FALLBACK, null, emptySet()) }
            catch (_: FormulaParser.Literal) { return FormulaLayout(source, Mode.LITERAL, null, emptySet()) }
            val engine = FormulaTypesetter(measure)
            val box = engine.layout(node, size.coerceIn(8f, 400f))
            if (box.marks.isEmpty() || box.width <= 0f || box.height <= 0f ||
                !box.width.isFinite() || !box.height.isFinite()) {
                return FormulaLayout(source, Mode.FALLBACK, null, emptySet())
            }
            return FormulaLayout(source, Mode.LAYOUT, box, engine.features)
        }
    }
}

private class FormulaTypesetter(private val metrics: FormulaMeasure) {
    val features = mutableSetOf<String>()

    private class Drawing {
        val marks = mutableListOf<FormulaMark>()
        fun place(box: FormulaBox?, x: Float, y: Float) {
            if (box == null) return
            for (mark in box.marks) marks += when (mark) {
                is FormulaMark.Glyph -> mark.copy(x = x + mark.x, baseline = y + mark.baseline)
                is FormulaMark.Line -> mark.copy(x = x + mark.x, y = y + mark.y,
                    endX = x + mark.endX, endY = y + mark.endY)
            }
        }
        fun line(x: Float, y: Float, endX: Float, endY: Float, width: Float) {
            marks.add(FormulaMark.Line(x, y, endX, endY, width))
        }
    }

    private inline fun draw(width: Float, height: Float, baseline: Float, render: Drawing.() -> Unit) =
        FormulaBox(width, height, baseline, Drawing().apply(render).marks)

    private fun atom(text: String, size: Float, italic: Boolean = false): FormulaBox {
        val m = metrics.measure(text, size, italic)
        val padding = when {
            italic -> size * .07f
            text in OPERATORS -> size * .095f
            else -> 0f
        }
        return FormulaBox(m.width + padding * 2, m.ascent + m.descent, m.ascent,
            listOf(FormulaMark.Glyph(text, size, italic, padding, m.ascent)))
    }

    fun layout(node: FormulaNode, em: Float): FormulaBox = when (node) {
        is FormulaNode.Atom -> {
            val large = node.text in LARGE
            atom(node.text, if (large) em * 1.28f else em, node.variable)
        }
        is FormulaNode.Space -> FormulaBox(em * node.em, 0f, 0f, emptyList())
        is FormulaNode.Row -> row(node.items.map { layout(it, em) }, .025f * em)
        is FormulaNode.Fraction -> fraction(node, em)
        is FormulaNode.Root -> root(node, em)
        is FormulaNode.Scripts -> scripts(node, em)
        is FormulaNode.Fence -> fence(node, em)
        is FormulaNode.Matrix -> matrix(node, em)
        is FormulaNode.Accent -> accent(node, em)
    }

    private fun row(items: List<FormulaBox>, gap: Float): FormulaBox {
        val axis = items.maxOf { it.baseline }
        val width = items.fold(0f) { sum, box -> sum + box.width } + gap * (items.size - 1)
        return draw(width, axis + items.maxOf { it.descent }, axis) {
            var x = 0f
            for (item in items) {
                place(item, x, axis - item.baseline)
                x += item.width + gap
            }
        }
    }

    private fun fraction(node: FormulaNode.Fraction, em: Float): FormulaBox {
        val size = max(6f, em * .88f)
        val top = layout(node.top, size)
        val bottom = layout(node.bottom, size)
        val width = max(top.width, bottom.width) + .28f * em
        val bar = top.height + em * .11f
        val bottomY = bar + em * .12f
        if (node.bar) features.add("fraction")
        return draw(width, bottomY + bottom.height, bar + em * .26f) {
            place(top, (width - top.width) / 2, 0f)
            if (node.bar) line(0f, bar, width, bar, em * .054f)
            place(bottom, (width - bottom.width) / 2, bottomY)
        }
    }

    private fun scripts(node: FormulaNode.Scripts, em: Float): FormulaBox {
        val base = layout(node.base, em)
        val size = max(6f, .68f * em)
        val sup = node.upper?.let { features.add("superscript"); layout(it, size) }
        val sub = node.lower?.let { features.add("subscript"); layout(it, size) }
        val side = max(sup?.width ?: 0f, sub?.width ?: 0f)
        if (node.limits) {
            val width = max(side, base.width)
            val top = sup?.height ?: 0f
            return draw(width, top + base.height + (sub?.height ?: 0f), top + base.baseline) {
                if (sup != null) place(sup, (width - sup.width) / 2, 0f)
                place(base, (width - base.width) / 2, top)
                if (sub != null) place(sub, (width - sub.width) / 2, top + base.height)
            }
        }
        val above = max(.58f * em, base.baseline - .36f * em)
        val below = max(.32f * em, base.descent)
        val axis = max(base.baseline, sup?.let { above + it.baseline } ?: 0f)
        val topBottom = sup?.let { axis - above + it.descent } ?: 0f
        val low = max(axis + below, topBottom + (sub?.baseline ?: 0f) + em * .04f)
        val height = maxOf(axis + base.descent, topBottom, sub?.let { low + it.descent } ?: 0f)
        val x = base.width + em * .03f
        return draw(x + side, height, axis) {
            place(base, 0f, axis - base.baseline)
            if (sup != null) place(sup, x, axis - above - sup.baseline)
            if (sub != null) place(sub, x, low - sub.baseline)
        }
    }

    private fun root(node: FormulaNode.Root, em: Float): FormulaBox {
        features.add("root")
        val body = layout(node.body, em)
        val degree = node.index?.let { layout(it, max(6f, .58f * em)) }
        val pad = .13f * em
        val start = max(0f, (degree?.width ?: 0f) - .31f * em)
        val x = start + .79f * em
        val top = max(pad, (degree?.height ?: 0f) - body.height * .34f)
        val bar = top - .08f * em
        val width = x + body.width + .08f * em
        val h = top + max(body.height, em)
        val t = em * .055f
        return draw(width, h, top + body.baseline) {
            place(degree, 0f, 0f)
            place(body, x, top)
            val middle = h - .48f * em
            line(start, middle + .06f * em, start + .17f * em, middle, t)
            line(start + .17f * em, middle, start + .36f * em, h - t, t * 1.4f)
            line(start + .36f * em, h - t, start + .69f * em, bar, t)
            line(start + .69f * em, bar, width, bar, t)
        }
    }

    private fun fence(node: FormulaNode.Fence, em: Float): FormulaBox {
        features.add("fence")
        val body = layout(node.body, em)
        val size = max(em, body.height * .93f).coerceAtMost(512f)
        val left = node.left.takeIf { it.isNotEmpty() }?.let { atom(it, size) }
        val right = node.right.takeIf { it.isNotEmpty() }?.let { atom(it, size) }
        val h = maxOf(left?.height ?: 0f, right?.height ?: 0f, body.height)
        val x = left?.width ?: 0f
        val y = (h - body.height) / 2
        return draw(x + body.width + (right?.width ?: 0f), h, y + body.baseline) {
            if (left != null) place(left, 0f, (h - left.height) / 2)
            place(body, x, y)
            if (right != null) place(right, x + body.width, (h - right.height) / 2)
        }
    }

    private fun matrix(node: FormulaNode.Matrix, em: Float): FormulaBox {
        features.add("matrix")
        val rows = node.rows.map { row -> row.map { layout(it, em) } }
        val cols = FloatArray(rows.maxOf { it.size })
        val baselines = FloatArray(rows.size)
        val tails = FloatArray(rows.size)
        for ((r, row) in rows.withIndex()) for ((c, cell) in row.withIndex()) {
            cols[c] = max(cols[c], cell.width)
            baselines[r] = max(baselines[r], cell.baseline)
            tails[r] = max(tails[r], cell.descent)
        }
        val h = baselines.sum() + tails.sum() + (rows.size - 1) * .15f * em
        val w = cols.sum() + (cols.size - 1) * .55f * em
        return draw(w, h, h / 2 + .26f * em) {
            var y = 0f
            for ((r, row) in rows.withIndex()) {
                var x = 0f
                for ((c, cell) in row.withIndex()) {
                    val free = cols[c] - cell.width
                    val dx = when (node.alignments.getOrNull(c)) {
                        'l' -> 0f
                        'r' -> free
                        else -> free / 2
                    }
                    place(cell, x + dx, y + baselines[r] - cell.baseline)
                    x += cols[c] + .55f * em
                }
                y += baselines[r] + tails[r] + .15f * em
            }
        }
    }

    private fun accent(node: FormulaNode.Accent, em: Float): FormulaBox {
        val item = layout(node.body, em)
        val w = item.width
        val t = em * .055f
        val dy = if (node.mark == "underline") 0f else em * .22f
        return draw(w, item.height + .22f * em, item.baseline + dy) {
            place(item, 0f, dy)
            when (node.mark) {
                "underline" -> line(0f, item.height, w, item.height, t)
                "hat" -> {
                    line(0f, 3 * t, w / 2, t, t)
                    line(w / 2, t, w, 3 * t, t)
                }
                "dot", "ddot" -> {
                    val dx = if (node.mark == "dot") 0f else em * .1f
                    for (x in listOf(w / 2 - dx, w / 2 + dx)) line(x, t, x, t * 1.2f, t * 2)
                }
                else -> {
                    line(0f, 2 * t, w, 2 * t, t)
                    if (node.mark == "vec") {
                        line(w - .14f * em, 0f, w, 2 * t, t)
                        line(w - .14f * em, 4 * t, w, 2 * t, t)
                    }
                }
            }
        }
    }

    companion object {
        private val LARGE = setOf("∑", "∏", "∫", "∬", "∭", "∮")
        private val OPERATORS = setOf("=", "≠", "≈", "+", "−", "±", "×", "÷", "<", ">", "≤", "≥",
            "→", "↔", "⇒", "⇔", "∈", "∉", "⊂", "⊆", "∪", "∩")
    }
}
