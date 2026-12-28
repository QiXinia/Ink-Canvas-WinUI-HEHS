package hehs.inkcanvas.qiqi.board

import kotlin.math.abs
import kotlin.math.floor

internal object SmartScriptSpacing {
    fun characters(line: SmartLine, spacing: Float, opticalWeight: Float, adjustmentWeight: Float, manual: Boolean) {
        val glyphs = line.spacingGlyphs.sortedBy { it.bounds.left }
        val original = glyphs.map(SmartGlyph::bounds)
        val cell = line.cell
        val latin = maxOf(if (manual && line.xHeight <= 0f) .72f * cell else line.xHeight, .70f * cell)
        var shift = 0f
        for (i in 1 until glyphs.size) {
            val gap = original[i].left - original[i - 1].right
            if (gap > 3.2f * cell) { shift = 0f; continue }
            val safe = maxOf(1.5f, cell * if (glyphs[i - 1].script == HandwritingScript.LATIN &&
                glyphs[i].script == HandwritingScript.LATIN) .045f else .06f)
            val minimumStep = .12f * cell
            val blended = if (manual) {
                val base = maxOf(minimumStep, gap)
                val correction = (1f - abs(spacing - 1f) / .15f).coerceAtLeast(0f)
                val delta = if (correction > 0f) {
                    val optical = pairGap(glyphs[i - 1], glyphs[i], gap, cell, latin, 1f, safe)
                    correction * (optical - base).coerceIn(-.1f * base, .1f * base)
                } else 0f
                maxOf(1.5f, base * spacing + delta)
            } else {
                val optical = pairGap(glyphs[i - 1], glyphs[i], gap, cell, latin, 1f, safe)
                val baseline = gap + (optical - gap) * opticalWeight
                baseline + (spacing - 1f) * maxOf(baseline, minimumStep) * adjustmentWeight
            }
            val next = if (!manual && spacing >= .95f) maxOf(blended, safe) else blended
            shift += next - gap
            if (abs(shift) >= .35f) glyphs[i].apply(Affine.translate(Vec(shift, 0f)))
        }
        line.refreshBounds()
    }

    private fun pairGap(previous: SmartGlyph, next: SmartGlyph, raw: Float, cell: Float,
                        latin: Float, spacing: Float, safe: Float): Float {
        if (next.script == HandwritingScript.PUNCTUATION) return maxOf(safe, .08f * cell * spacing)
        if (previous.script == HandwritingScript.PUNCTUATION) return maxOf(safe * 2f, .26f * cell * spacing)
        val bothCjk = previous.script == HandwritingScript.CJK && next.script == HandwritingScript.CJK
        val bothLatin = previous.script == HandwritingScript.LATIN && next.script == HandwritingScript.LATIN
        val wordSpace = if (bothLatin) latin * .55f else cell * .85f
        if (raw > wordSpace) return if (bothLatin) maxOf(cell * .30f, latin * .52f) * spacing else cell * .62f * spacing
        val inset = opticalInset(previous, next, cell, bothCjk)
        return when {
            bothCjk -> maxOf(safe, .08f * cell * spacing, (.24f * cell - inset * .42f) * spacing)
            bothLatin -> maxOf(safe, (.15f * latin - inset * .35f) * spacing)
            else -> maxOf(.18f * cell * spacing, (.27f * cell - inset * .18f) * spacing)
        }
    }

    private fun opticalInset(previous: SmartGlyph, next: SmartGlyph, cell: Float, cjk: Boolean): Float {
        val top = minOf(previous.bounds.top, next.bounds.top)
        val height = maxOf(previous.bounds.bottom, next.bounds.bottom) - top
        if (height < 1f) return 0f
        val bands = 12
        val bandHeight = height / bands
        val rightEdge = FloatArray(bands) { Float.NEGATIVE_INFINITY }
        val leftEdge = FloatArray(bands) { Float.POSITIVE_INFINITY }
        accumulate(previous, top, bandHeight, rightEdge, right = true)
        accumulate(next, top, bandHeight, leftEdge, right = false)
        val limit = cell * .38f
        var depth = 0f
        var shared = 0
        for (i in rightEdge.indices) {
            if (!rightEdge[i].isFinite() || !leftEdge[i].isFinite()) continue
            val a = maxOf(0f, previous.bounds.right - rightEdge[i])
            val b = maxOf(0f, leftEdge[i] - next.bounds.left)
            depth += minOf(a + b, limit)
            shared++
        }
        if (cjk) {
            val missing = maxOf(0f, .72f * bands - shared)
            return (depth + missing * limit) / maxOf(1f, shared + missing)
        }
        return if (shared > 0) depth / shared else 0f
    }

    private fun accumulate(glyph: SmartGlyph, top: Float, height: Float, edge: FloatArray, right: Boolean) {
        fun band(y: Float) = floor((y - top) / height).toInt().coerceIn(edge.indices)
        for (stroke in glyph.strokes) {
            val points = stroke.points
            val radius = maxOf(.5f, stroke.source.style.width * .5f)
            if (points.size == 1) {
                val p = points.first()
                val i = band(p.y)
                edge[i] = if (right) maxOf(edge[i], p.x + radius) else minOf(edge[i], p.x - radius)
                continue
            }
            for (j in 1 until points.size) {
                val a = points[j - 1]
                val b = points[j]
                val diffY = b.y - a.y
                val first = band(minOf(a.y, b.y) - radius)
                val last = band(maxOf(a.y, b.y) + radius)
                for (i in first..last) {
                    val horizontal = abs(diffY) < 1e-4f
                    val x0 = if (horizontal) a.x else a.x + (b.x - a.x) *
                        ((top + i * height - radius - a.y) / diffY).coerceIn(0f, 1f)
                    val x1 = if (horizontal) b.x else a.x + (b.x - a.x) *
                        ((top + (i + 1) * height + radius - a.y) / diffY).coerceIn(0f, 1f)
                    edge[i] = if (right) maxOf(edge[i], maxOf(x0, x1) + radius) else minOf(edge[i], minOf(x0, x1) - radius)
                }
            }
        }
    }

    fun paragraphs(lines: List<SmartLine>, spacing: Float, strength: Float, realign: Boolean, manual: Boolean) {
        for (paragraph in groupParagraphs(lines)) {
            if (paragraph.size < 2) continue
            val height = paragraph.map { maxOf(it.cell, it.bounds.height) }.smartMedian(28f)
            val pitches = paragraph.zipWithNext { a, b -> b.bounds.center.y - a.bounds.center.y }
                .filter { it > if (manual) 0f else .5f * height }
            val standard = height * 1.45f
            val medianPitch = pitches.smartMedian(standard)
            val target = when {
                !manual -> maxOf(standard, medianPitch) * spacing
                abs(spacing - 1f) < .005f -> standard
                else -> maxOf(height * 1.05f, medianPitch * spacing)
            }
            val weight = when {
                manual -> 1f
                abs(spacing - 1f) > .01f -> maxOf(.85f, strength)
                else -> .50f * strength
            }
            val anchor = paragraph.first().bounds.center.y
            for (i in 1 until paragraph.size) {
                val line = paragraph[i]
                val offset = (anchor + target * i - line.bounds.center.y) * weight
                if (abs(offset) >= .4f) line.translate(0f, offset)
            }
            if (realign) {
                val left = paragraph.map { it.bounds.left }.sorted()
                if (left.last() - left.first() <= height * .85f) {
                    val anchorX = left[left.size / 2]
                    for (line in paragraph) {
                        val offset = (anchorX - line.bounds.left) * .5f * strength
                        if (abs(offset) >= .4f) line.translate(offset, 0f)
                    }
                }
            }
        }
    }

    private fun groupParagraphs(lines: List<SmartLine>): List<List<SmartLine>> {
        val paragraphs = ArrayList<MutableList<SmartLine>>()
        for (line in lines.sortedBy { it.bounds.center.y }) {
            val previous = paragraphs.lastOrNull { group ->
                val last = group.last()
                val refHeight = maxOf(line.cell, line.bounds.height, last.cell, last.bounds.height)
                val dy = line.bounds.center.y - last.bounds.center.y
                val overlap = line.bounds.left <= last.bounds.right + refHeight * 2f &&
                    last.bounds.left <= line.bounds.right + refHeight * 2f
                dy > 0f && dy <= 3.5f * refHeight && overlap
            }
            if (previous == null) paragraphs += mutableListOf(line) else previous += line
        }
        return paragraphs
    }
}
