package hehs.inkcanvas.qiqi.board

import java.util.TreeMap
import kotlin.math.abs

internal enum class HandwritingScript { LATIN, CJK, PUNCTUATION }

internal class SmartGlyph(first: SmartScriptStroke) {
    val strokes = mutableListOf(first)
    var bounds = first.bounds
    val body = !first.micro
    var script = if (body) HandwritingScript.LATIN else HandwritingScript.PUNCTUATION
    var baseline = bounds.bottom
    var centroid = bounds.center.y
    var axisRatio = 0f
    var flat = false
    var narrow = false
    var narrowStem = false
    var ascender = false
    var descender = false
    val center get() = .6f * bounds.center.y + .4f * centroid

    fun add(stroke: SmartScriptStroke) {
        strokes += stroke
        bounds = bounds.union(stroke.bounds)
    }

    fun metrics() {
        bounds = strokes.map(SmartScriptStroke::bounds).reduce(Box::union)
        val heights = ArrayList<Float>()
        var total = 0f
        var weightedY = 0f
        for (stroke in strokes) {
            if (stroke.micro && body) continue
            val points = stroke.points
            for (point in points) heights += point.y
            for (i in 1 until points.size) {
                val distance = points[i - 1].distance(points[i])
                total += distance
                weightedY += (points[i - 1].y + points[i].y) * .5f * distance
            }
        }
        centroid = if (total > 1e-4f) weightedY / total else bounds.center.y
        baseline = if (heights.isEmpty()) bounds.bottom else {
            heights.sort()
            heights[((heights.size - 1) * .92f).toInt()]
        }
    }

    fun classifyShape(cell: Float) {
        flat = bounds.height < .45f * cell && bounds.width > 1.5f * bounds.height
        narrow = bounds.width < .30f * cell && bounds.height >= .65f * cell
    }

    fun apply(by: Affine) {
        for (stroke in strokes) stroke.transform(by)
        metrics()
    }
}

internal class SmartLine(first: SmartScriptStroke, val sequence: Int) {
    val strokes = mutableListOf(first)
    var center = first.bounds.center.y
    var coreCount = if (flatStroke(first.bounds)) 0 else 1
    var cell = 28f
    var medianHeight = cell
    var cjk = false
    var mixedCjk = false
    var xHeight = 0f
    var baseline = 0f
    var glyphs = emptyList<SmartGlyph>()
    var body = emptyList<SmartGlyph>()
    var spacingGlyphs = emptyList<SmartGlyph>()
    var bounds = first.bounds

    fun measure(optimizeCjk: Boolean) {
        val bodyStrokes = strokes.filter { !it.micro && it.bounds.height > 2f }
        val taller = bodyStrokes.filterNot { flatStroke(it.bounds) }.ifEmpty { bodyStrokes }
        cell = maxOf(12f, taller.map { it.bounds.height }.smartMedian(28f))
        medianHeight = cell
        cjk = optimizeCjk && SmartScriptClusters.cjkLine(strokes, cell)
        glyphs = SmartScriptClusters.glyphs(strokes, cell, cjk, optimizeCjk)
        body = glyphs.filter(SmartGlyph::body)
        spacingGlyphs = glyphs.filter { it.body || it.script == HandwritingScript.PUNCTUATION }
        val count = body.count { it.script == HandwritingScript.CJK }
        mixedCjk = count > 0
        cjk = body.isNotEmpty() && count * 2 >= body.size
        refreshBounds()
    }

    fun refreshBounds() { if (glyphs.isNotEmpty()) bounds = glyphs.map(SmartGlyph::bounds).reduce(Box::union) }

    fun translate(dx: Float, dy: Float) {
        val by = Affine.translate(Vec(dx, dy))
        for (glyph in glyphs) glyph.apply(by)
        refreshBounds()
    }
}

internal object SmartScriptClusters {
    fun lines(work: List<SmartScriptStroke>, cjk: Boolean): List<SmartLine> {
        val tall = work.filter { !it.micro && it.bounds.height > 2f }
        val model = if (cjk) tall.filterNot { flatStroke(it.bounds) }.ifEmpty { tall } else tall
        val medianHeight = model.map { it.bounds.height }.smartMedian(28f)
        val band = maxOf(18f, medianHeight * .72f)
        val sorted = work.sortedWith(compareBy<SmartScriptStroke> { flatStroke(it.bounds) }
            .thenBy { it.bounds.center.y }.thenBy { it.bounds.left })
        val lines = ArrayList<SmartLine>()
        val byCenter = TreeMap<Float, MutableList<SmartLine>>()
        for (stroke in sorted) {
            val center = stroke.bounds.center.y
            val lower = byCenter.floorEntry(center)?.value?.maxByOrNull(SmartLine::sequence)
            val upper = byCenter.ceilingEntry(center)?.value?.maxByOrNull(SmartLine::sequence)
            val byDistance = compareBy<SmartLine> { abs(center - it.center) }.thenByDescending { it.sequence }
            val closestLine = listOfNotNull(lower, upper).minWithOrNull(byDistance)?.takeIf { abs(center - it.center) <= band }
            val barReach = medianHeight * 1.25f
            val nearest = closestLine ?: if (flatStroke(stroke.bounds))
                byCenter.subMap(center - barReach, false, center + barReach, false).values.asSequence().flatten()
                    .filter { line -> line.strokes.any { joinsBar(it, stroke) } }.minWithOrNull(byDistance)
            else null
            if (nearest == null) {
                val line = SmartLine(stroke, lines.size)
                byCenter.getOrPut(center) { mutableListOf() }.add(line)
                lines += line
            } else {
                nearest.strokes += stroke
                if (flatStroke(stroke.bounds)) continue
                val previous = requireNotNull(byCenter[nearest.center])
                previous.remove(nearest)
                if (previous.isEmpty()) byCenter.remove(nearest.center)
                val count = ++nearest.coreCount
                nearest.center = nearest.center * ((count - 1f) / count) + center / count
                byCenter.getOrPut(nearest.center) { mutableListOf() }.add(nearest)
            }
        }
        for (line in lines) line.strokes.sortBy { it.bounds.left }
        return lines.sortedBy { line -> line.strokes.map { it.bounds.center.y }.average() }
    }

    fun cjkLine(strokes: List<SmartScriptStroke>, cell: Float): Boolean {
        val body = strokes.filterNot(SmartScriptStroke::micro)
        if (body.size < 2) return false
        var neighbors = 0
        var overlaps = 0
        for (i in body.indices) {
            val box = body[i].bounds
            for (j in i + 1..minOf(body.lastIndex, i + 256)) {
                val other = body[j].bounds
                if (other.left > box.right + .25f * cell) break
                neighbors++
                if (minOf(box.right, other.right) > maxOf(box.left, other.left)) overlaps++
            }
        }
        val axisRatio = axisRatio(body)
        if (neighbors > 0 && overlaps.toFloat() / neighbors >= .25f || axisRatio >= .72f) return true
        if (axisRatio < .55f) return false
        var start = 0
        while (start < body.size) {
            var box = body[start].bounds
            var end = start + 1
            while (end < body.size) {
                val next = body[end].bounds
                if (next.left > box.right + .12f * cell || maxOf(box.right, next.right) - box.left > 1.25f * cell) break
                box = box.union(next)
                end++
            }
            if (end - start >= 2 && box.height > 4 && box.width / box.height in .45f..1.85f) return true
            start = end
        }
        return false
    }

    fun glyphs(strokes: List<SmartScriptStroke>, cell: Float, cjkLine: Boolean, optimizeCjk: Boolean): List<SmartGlyph> {
        val groups = ArrayList<SmartGlyph>()
        val dots = ArrayList<SmartScriptStroke>()
        var farRight = Float.NEGATIVE_INFINITY
        for (stroke in strokes) {
            if (stroke.micro) { dots += stroke; continue }
            val bounds = stroke.bounds
            var match = -1
            if (bounds.left <= farRight + .08f * cell) for (i in groups.indices.reversed()) {
                val group = groups[i]
                val other = group.bounds
                val minWidth = minOf(bounds.width, other.width)
                val horizontalOverlap = minOf(bounds.right, other.right) - maxOf(bounds.left, other.left)
                val verticalGap = maxOf(0f, bounds.top - other.bottom, other.top - bounds.bottom)
                val overlap = minWidth > 0f && horizontalOverlap >= .25f * minWidth && verticalGap <= .75f * cell
                val tight = bounds.left - other.right <= .08f * cell && (!cjkLine ||
                    (other.union(bounds).width <= 1.15f * cell && verticalGap <= .65f * cell))
                if (overlap || tight) { match = i; break }
            }
            if (match < 0) groups += SmartGlyph(stroke) else {
                val glyph = groups[match]
                glyph.add(stroke)
                if (stroke.bounds.width <= .40f * stroke.bounds.height) for (i in match - 1 downTo 0) {
                    val bar = groups[i].strokes.singleOrNull() ?: continue
                    if (!joinsBar(stroke, bar)) continue
                    glyph.add(bar)
                    groups.removeAt(i)
                }
            }
            farRight = maxOf(farRight, bounds.right)
        }

        if (cjkLine && optimizeCjk) SmartScriptCrossbars.merge(groups)

        val body = groups.toList()
        val middle = body.map { it.bounds.center.y }.smartMedian(0f)
        for (dot in dots) {
            val x = dot.bounds.center.x
            val nearest = body.minByOrNull { maxOf(0f, it.bounds.left - x, x - it.bounds.right) }
            val distance = nearest?.let { maxOf(0f, it.bounds.left - x, x - it.bounds.right) } ?: Float.POSITIVE_INFINITY
            if (nearest != null && (distance <= .14f * cell || distance <= .24f * cell && dot.bounds.center.y < middle))
                nearest.add(dot)
            else groups += SmartGlyph(dot)
        }
        groups.sortBy { it.bounds.left }
        for (group in groups) if (group.body) group.axisRatio = axisRatio(group.strokes)
        if (optimizeCjk) mergeRadicals(groups, cell, cjkLine)
        for (group in groups) {
            group.metrics()
            group.classifyShape(cell)
        }
        classifyScripts(groups, cell, cjkLine, optimizeCjk)
        return groups
    }

    private fun joinsBar(stem: SmartScriptStroke, bar: SmartScriptStroke): Boolean {
        val a = stem.bounds
        val b = bar.bounds
        if (stem.micro || bar.micro || a.width > .40f * a.height || b.height > .35f * b.width ||
            b.width < .35f * a.height || b.width > 1.25f * a.height || stem.source.layer != bar.source.layer ||
            stem.source.style.displayColor != bar.source.style.displayColor) return false
        fun touches(endpoint: Vec) = endpoint.x in b.left..b.right &&
            abs(endpoint.y - b.center.y) <= .5f * (b.height + stem.source.style.width)
        return touches(stem.points.first()) || touches(stem.points.last())
    }

    private fun axisRatio(strokes: List<SmartScriptStroke>): Float {
        var total = 0f
        var axial = 0f
        // tan(15 degrees). Compare slopes directly so sample count does not require trigonometry per segment.
        val tolerance = .2679492f
        for (stroke in strokes) {
            if (stroke.micro) continue
            for (i in 1 until stroke.points.size) {
                val delta = stroke.points[i] - stroke.points[i - 1]
                val length = delta.length()
                if (length < 1f) continue
                total += length
                if (minOf(abs(delta.x), abs(delta.y)) <= maxOf(abs(delta.x), abs(delta.y)) * tolerance) axial += length
            }
        }
        return if (total > 0f) axial / total else 0f
    }

    private fun mergeRadicals(groups: MutableList<SmartGlyph>, cell: Float, cjkLine: Boolean) {
        var i = 0
        while (i < groups.lastIndex) {
            val a = groups[i]
            val b = groups[i + 1]
            if (!canMerge(a, b, cell, cjkLine)) { i++; continue }
            val c = groups.getOrNull(i + 2)
            if (c != null && canMerge(b, c, cell, cjkLine)) {
                val gapAB = b.bounds.left - a.bounds.right
                val gapBC = c.bounds.left - b.bounds.right
                if (gapBC + .04f * cell < gapAB && b.bounds.union(c.bounds).width <= a.bounds.union(b.bounds).width + .12f * cell) {
                    i++
                    continue
                }
            }
            for (stroke in b.strokes) a.add(stroke)
            a.axisRatio = axisRatio(a.strokes)
            groups.removeAt(i + 1)
        }
    }

    private fun canMerge(a: SmartGlyph, b: SmartGlyph, cell: Float, cjkLine: Boolean): Boolean {
        if (!a.body || !b.body) return false
        if (cjkLine && (detachedBranch(a, b, cell) || detachedBranch(b, a, cell))) return true
        val x = a.bounds
        val y = b.bounds
        val gap = y.left - x.right
        if (gap >= .36f * cell || x.union(y).width > 1.28f * cell) return false
        val bothWide = x.width >= .58f * cell && y.width >= .58f * cell
        val thirdNarrow = a.strokes.size >= 2 && x.width < .85f * cell && y.width < .45f * cell && gap < .28f * cell
        if (bothWide && !thirdNarrow) return false
        if (x.height < .30f * cell && x.width > .50f * cell || y.height < .30f * cell && y.width > .50f * cell) return false
        if (a.axisRatio < .68f && a.strokes.size < 2 || b.axisRatio < .68f && b.strokes.size < 2) return false
        val overlap = minOf(x.bottom, y.bottom) - maxOf(x.top, y.top)
        val height = minOf(x.height, y.height)
        return height > 0f && overlap >= .35f * height || abs(x.center.y - y.center.y) <= .35f * cell
    }

    /** A detached falling stroke can still point into a taller, multi-stroke CJK character. */
    private fun detachedBranch(branch: SmartGlyph, core: SmartGlyph, cell: Float): Boolean {
        if (branch.axisRatio >= .68f || core.strokes.size < 2) return false
        if (branch.strokes.size > 3) return false
        val part = branch.bounds
        val main = core.bounds
        val bodySize = maxOf(cell, main.height)
        val overlap = minOf(part.bottom, main.bottom) - maxOf(part.top, main.top)
        if (part.width / bodySize !in .18f..0.62f || part.height / bodySize !in .25f..0.85f ||
            overlap < .65f * part.height || main.union(part).width > 1.30f * bodySize) return false
        if (core.strokes.none { it.bounds.height >= .68f * bodySize && it.bounds.width <= .45f * it.bounds.height }) return false
        val facesRight = part.center.x < main.center.x
        val radius = .18f * bodySize
        return branch.strokes.all { stroke ->
            val points = stroke.points
            var verticalTravel = 0f
            for (i in 1 until points.size) verticalTravel += abs(points[i].y - points[i - 1].y)
            if (abs(points.last().y - points.first().y) < .70f * verticalTravel) return@all false
            val tip = if (facesRight) points.maxBy(Vec::x) else points.minBy(Vec::x)
            core.strokes.any { other -> other.points.any { (it - tip).lengthSquared() <= radius * radius } }
        }
    }

    private fun classifyScripts(groups: List<SmartGlyph>, cell: Float, cjkLine: Boolean, optimizeCjk: Boolean) {
        if (!optimizeCjk) return
        for (group in groups) {
            if (!group.body) continue
            val aspect = if (group.bounds.height > 4f) group.bounds.width / group.bounds.height else 0f
            val axis = group.axisRatio
            val chinese = group.strokes.size >= 2 && (axis >= .48f || aspect in .52f..1.85f && axis >= .35f) ||
                axis >= .65f && (group.bounds.width >= .42f * cell || group.flat) || cjkLine && group.flat
            if (chinese) group.script = HandwritingScript.CJK
        }
        val body = groups.filter(SmartGlyph::body)
        val scripts = body.map(SmartGlyph::script)
        for (i in 1 until body.lastIndex) {
            if (scripts[i - 1] != scripts[i + 1]) continue
            val left = body[i].bounds.left - body[i - 1].bounds.right
            val right = body[i + 1].bounds.left - body[i].bounds.right
            val neighbor = scripts[i - 1]
            if (neighbor == HandwritingScript.CJK && maxOf(left, right) < .65f * cell ||
                neighbor == HandwritingScript.LATIN && body[i].bounds.width < .45f * cell && maxOf(left, right) < .48f * cell)
                body[i].script = neighbor
        }
    }
}

internal fun flatStroke(box: Box) = box.width >= 18f && box.height < .35f * box.width
internal fun List<Float>.smartMedian(fallback: Float): Float = if (isEmpty()) fallback else sorted()[size / 2]
