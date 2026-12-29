package hehs.inkcanvas.qiqi.board

import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.atan
import kotlin.math.atan2
import kotlin.math.pow
import kotlin.math.tan

internal object SmartScriptLayout {
    private val baselineLimit = (15 * PI / 180).toFloat()
    private val slantLimit = (32 * PI / 180).toFloat()
    private val slantCorrection = (12 * PI / 180).toFloat()

    fun refine(work: List<SmartScriptStroke>, options: SmartScriptOptions, owners: MutableMap<String, String>?) {
        val lines = SmartScriptClusters.lines(work, options.optimizeCjk)
        for (line in lines) harmonize(line, options, owners)
        if (options.levelBaseline || abs(options.lineSpacing - 1f) > .01f)
            SmartScriptSpacing.paragraphs(lines.filter { it.body.isNotEmpty() }, options.lineSpacing,
                options.strength, realign = options.levelBaseline, manual = false)
    }

    fun adjustSpacing(work: List<SmartScriptStroke>, characterSpacing: Float?, lineSpacing: Float?, cjk: Boolean,
                      owners: MutableMap<String, String>?) {
        val lines = SmartScriptClusters.lines(work, cjk)
        for (line in lines) {
            line.measure(cjk)
            recordOwners(line, owners)
            if (characterSpacing != null) SmartScriptSpacing.characters(line, characterSpacing,
                opticalWeight = 0f, adjustmentWeight = 1f, manual = true)
        }
        if (lineSpacing != null) SmartScriptSpacing.paragraphs(lines, lineSpacing, 1f, realign = false, manual = true)
    }

    private fun recordOwners(line: SmartLine, owners: MutableMap<String, String>?) {
        if (owners == null) return
        for (glyph in line.glyphs) {
            val owner = glyph.strokes.first().source.id
            for (stroke in glyph.strokes) owners[stroke.source.id] = owner
        }
    }

    private fun harmonize(line: SmartLine, options: SmartScriptOptions, owners: MutableMap<String, String>?) {
        if (line.strokes.size < 2) return
        line.measure(options.optimizeCjk)
        recordOwners(line, owners)
        if (line.body.isEmpty()) return
        if (line.cjk) {
            val squareHeights = line.body.filter { !it.flat && !it.narrow && it.bounds.height > 4f }.map { it.bounds.height }
            if (squareHeights.isNotEmpty()) {
                line.cell = maxOf(line.cell, squareHeights.smartMedian(line.cell))
                line.body.forEach { it.classifyShape(line.cell) }
            }
        }

        val profile = SmartScriptStyles.profile(options.style)
        if (options.stylized) {
            line.body.forEach { SmartScriptStyles.refineCjk(it, line.cell, options, profile) }
            line.refreshBounds()
        }
        val latin = line.body.filter { it.script == HandwritingScript.LATIN }
        analyzeLatin(line, latin)
        if (options.levelBaseline && (line.body.size >= 3 || line.bounds.width > line.cell * 2.2f)) {
            val samples = line.body.map { glyph ->
                val anchor = when {
                    line.cjk && glyph.script == HandwritingScript.CJK -> glyph.center
                    glyph.descender -> glyph.bounds.top + line.xHeight
                    else -> glyph.baseline
                }
                Vec(glyph.bounds.center.x, anchor)
            }
            val angle = leastSquares(samples)?.let { atan(it.x) }
            if (angle != null && abs(angle) > .008f && abs(angle) <= baselineLimit) {
                val rotate = Affine.about(line.bounds.center, Affine.rotate(-angle * options.strength))
                line.glyphs.forEach { it.apply(rotate) }
                line.refreshBounds()
                analyzeLatin(line, latin)
            }
        }
        if (options.harmonizeSlant) harmonizeSlant(line, latin, options.strength, profile.targetLatinSlant)
        alignGlyphs(line, latin, options, profile)
        val spacing = (options.characterSpacing * profile.spacing).coerceIn(.6f, 1.8f)
        val explicitSpacing = abs(spacing - 1f) > .01f
        if (options.harmonizeSpacing || explicitSpacing) SmartScriptSpacing.characters(line, spacing,
            opticalWeight = if (options.harmonizeSpacing) .60f * options.strength else 0f,
            adjustmentWeight = maxOf(.82f, options.strength), manual = false)
        line.refreshBounds()
    }

    private fun analyzeLatin(line: SmartLine, latin: List<SmartGlyph>) {
        if (latin.isEmpty()) {
            line.xHeight = maxOf(8f, line.cell * .72f)
            line.baseline = line.bounds.bottom
            return
        }
        val taller = latin.filter { it.bounds.height > 4f }
        val heights = taller.filter { it.bounds.width >= .33f * it.bounds.height }.ifEmpty { taller }
            .map { it.bounds.height }.sorted()
        val xHeight = maxOf(8f, when {
            heights.size >= 4 -> heights[(heights.size * .4f).toInt()]
            heights.isNotEmpty() -> heights[heights.size / 2]
            else -> line.cell * .72f
        })
        val median = latin.map(SmartGlyph::baseline).smartMedian(line.bounds.bottom)
        fun descends(glyph: SmartGlyph, base: Float) = glyph.bounds.bottom > base + .25f * xHeight &&
            glyph.bounds.height > 1.15f * xHeight && glyph.bounds.top >= base - 1.25f * xHeight
        val baseline = latin.filterNot { descends(it, median) }.map(SmartGlyph::baseline).smartMedian(median)
        line.xHeight = xHeight
        line.baseline = baseline
        for (glyph in latin) {
            glyph.narrowStem = glyph.bounds.height > 4f && glyph.bounds.width < .33f * glyph.bounds.height
            glyph.descender = descends(glyph, baseline)
            glyph.ascender = !glyph.descender && glyph.bounds.height > 1.32f * xHeight &&
                abs(glyph.baseline - baseline) <= .35f * xHeight
        }
    }

    private fun alignGlyphs(line: SmartLine, latin: List<SmartGlyph>, options: SmartScriptOptions,
                            profile: SmartScriptStyleProfile) {
        val cell = line.cell
        val cjkAnchors = line.body.filter { it.script == HandwritingScript.CJK && !it.flat }.map(SmartGlyph::center)
        val center = cjkAnchors.ifEmpty {
            line.body.filterNot(SmartGlyph::flat).ifEmpty { line.body }.map { if (line.cjk) it.center else it.baseline }
        }.smartMedian(line.bounds.center.y)
        val latinBaseline = when {
            latin.size >= 2 -> {
                val median = latin.filterNot(SmartGlyph::descender).map(SmartGlyph::baseline).smartMedian(line.baseline)
                if (line.mixedCjk) median.coerceIn(center + .18f * cell, center + .48f * cell) else median
            }
            latin.size == 1 && !line.mixedCjk -> latin[0].baseline
            else -> center + .32f * cell
        }
        for (glyph in line.spacingGlyphs) {
            val box = glyph.bounds
            val strength = options.strength
            var dy = 0f
            var scale = 1f
            val pivot = when (glyph.script) {
                HandwritingScript.PUNCTUATION -> {
                    val target = if (line.cjk) center + .28f * cell else latinBaseline
                    if (options.levelBaseline && (box.bottom < target - .15f * cell || box.bottom > target + .35f * cell)) {
                        val offset = target - box.bottom
                        if (abs(offset) <= cell * .85f) dy = offset * .55f * strength
                    }
                    box.bottom
                }
                HandwritingScript.CJK -> {
                    if (options.levelBaseline) dy = offset(center - glyph.center, cell, strength, profile.baselineGain)
                    if (options.harmonizeHeight && !glyph.flat && !glyph.narrow && line.body.size >= 3 && box.height > 4f)
                        scale = heightScale(box.height / cell, .75f, 1.25f, strength, profile.heightGain)
                    glyph.center
                }
                HandwritingScript.LATIN -> {
                    if (options.levelBaseline) dy = offset(if (glyph.descender) latinBaseline - line.xHeight - box.top
                        else latinBaseline - glyph.baseline, cell, strength, profile.baselineGain)
                    val protected = glyph.descender || glyph.ascender || glyph.narrowStem
                    if (options.harmonizeHeight && !protected && latin.size >= 3 && box.height > 4f)
                        scale = heightScale(box.height / line.xHeight, .72f, 1.30f, strength, profile.heightGain)
                    glyph.baseline
                }
            }
            if (dy != 0f || scale != 1f) glyph.apply(Affine.about(Vec(box.center.x, pivot), Affine.scale(scale))
                .then(Affine.translate(Vec(0f, dy))))
        }
    }

    private fun offset(delta: Float, cell: Float, strength: Float, gain: Float) =
        if (abs(delta) > .5f && abs(delta) <= .65f * cell) delta * gain * strength else 0f

    private fun heightScale(ratio: Float, min: Float, max: Float, strength: Float, gain: Float): Float {
        if (ratio in min..max) return 1f
        val scale = (1f / ratio).pow(gain * strength).coerceIn(.82f, 1.22f)
        return if (abs(scale - 1f) > .03f) scale else 1f
    }

    private fun harmonizeSlant(line: SmartLine, latin: List<SmartGlyph>, strength: Float, styleSlant: Float?) {
        val angles = latin.mapNotNull { glyph -> slope(glyph)?.let { glyph to it } }.toMap()
        if (angles.size < 2) return
        val global = weightedMedian(angles.values)
        val wordGap = maxOf(line.xHeight, .7f * line.cell) * .55f
        var start = 0
        while (start < line.body.size) {
            if (line.body[start].script != HandwritingScript.LATIN) { start++; continue }
            var end = start + 1
            while (end < line.body.size && line.body[end].script == HandwritingScript.LATIN &&
                line.body[end].bounds.left - line.body[end - 1].bounds.right <= wordGap) end++
            val word = line.body.subList(start, end)
            val weighted = word.mapNotNull(angles::get)
            val wordSlant = if (weighted.size >= 2) weightedMedian(weighted) else global
            val target = if (styleSlant != null) styleSlant * .62f + wordSlant * .38f
                else if (weighted.size >= 2) wordSlant * .65f + global * .35f else global
            for (glyph in word) {
                val current = angles[glyph] ?: continue
                val factor = if (glyph.narrowStem) .5f else 1f
                val cap = slantCorrection * strength * factor
                val delta = ((target - current.x) * .65f * strength * factor).coerceIn(-cap, cap)
                if (abs(delta) >= .025f) glyph.apply(Affine.about(Vec(glyph.bounds.center.x, glyph.baseline),
                    Affine(c = -tan(delta))))
            }
            start = end
        }
    }

    private fun slope(glyph: SmartGlyph): Vec? {
        val weighted = ArrayList<Vec>()
        var total = 0f
        for (stroke in glyph.strokes) {
            if (stroke.micro) continue
            for (i in 1 until stroke.points.size) {
                var delta = stroke.points[i] - stroke.points[i - 1]
                val length = delta.length()
                if (length < 2f) continue
                if (delta.y < 0f) delta *= -1f
                val angle = atan2(delta.x, delta.y)
                if (abs(angle) <= slantLimit) {
                    weighted += Vec(angle, length)
                    total += length
                }
            }
        }
        return if (total >= 6f) Vec(weightedMedian(weighted), total) else null
    }

    private fun weightedMedian(samples: Collection<Vec>): Float {
        val sorted = samples.sortedBy(Vec::x)
        val half = sorted.fold(0f) { total, point -> total + point.y } * .5f
        var total = 0f
        for (item in sorted) {
            total += item.y
            if (total >= half) return item.x
        }
        return sorted.last().x
    }

    private fun leastSquares(samples: List<Vec>, trim: Boolean = true): Vec? {
        if (samples.size < 2) return null
        var sx = 0.0
        var sy = 0.0
        var sxx = 0.0
        var sxy = 0.0
        for (point in samples) {
            sx += point.x
            sy += point.y
            sxx += point.x.toDouble() * point.x
            sxy += point.x.toDouble() * point.y
        }
        val n = samples.size
        val denominator = n * sxx - sx * sx
        if (abs(denominator) < 1e-6) return null
        val slope = ((n * sxy - sx * sy) / denominator).toFloat()
        val offset = ((sy - slope * sx) / n).toFloat()
        if (!slope.isFinite() || !offset.isFinite()) return null
        val result = Vec(slope, offset)
        if (!trim || n < 5) return result
        fun residual(point: Vec) = abs(point.y - (slope * point.x + offset))
        val cutoff = maxOf(4f, samples.map(::residual).sorted()[(n * .8f).toInt()])
        val inliers = samples.filter { residual(it) <= cutoff }
        return if (inliers.size >= 2) leastSquares(inliers, trim = false) else result
    }
}
