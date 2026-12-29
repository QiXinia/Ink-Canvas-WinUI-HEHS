package hehs.inkcanvas.qiqi.board

import kotlin.math.abs

internal enum class SmartScriptMode(val strength: Float, val label: String) {
    OFF(0f, "settings.writing.smartScript.off"),
    SUBTLE(.40f, "settings.writing.smartScript.subtle"),
    BALANCED(.68f, "settings.writing.smartScript.balanced"),
    STRONG(.90f, "settings.writing.smartScript.strong"),
}

internal data class SmartScriptSettings(
    val mode: SmartScriptMode = SmartScriptMode.OFF,
    val characterSpacing: Float = 1f,
    val lineSpacing: Float = 1f,
    val straighten: Boolean = true,
    val alignLines: Boolean = true,
    val optimizeCjk: Boolean = true,
    val style: SmartScriptStyle = SmartScriptStyle.NATURAL,
) {
    fun options(manual: Boolean = false): SmartScriptOptions {
        val preset = if (manual && mode == SmartScriptMode.OFF) {
            if (style == SmartScriptStyle.NATURAL) SmartScriptMode.BALANCED else SmartScriptMode.STRONG
        } else mode
        val balance = preset == SmartScriptMode.BALANCED || preset == SmartScriptMode.STRONG
        return SmartScriptOptions(preset.strength, preset != SmartScriptMode.OFF && alignLines, balance, balance, balance,
            characterSpacing.takeIf(Float::isFinite)?.coerceIn(.6f, 1.8f) ?: 1f,
            lineSpacing.takeIf(Float::isFinite)?.coerceIn(.8f, 2f) ?: 1f, straighten, optimizeCjk, style)
    }
}

internal data class SmartScriptOptions(
    val strength: Float, val levelBaseline: Boolean, val harmonizeSlant: Boolean,
    val harmonizeHeight: Boolean, val harmonizeSpacing: Boolean, val characterSpacing: Float,
    val lineSpacing: Float, val straighten: Boolean, val optimizeCjk: Boolean,
    val style: SmartScriptStyle = SmartScriptStyle.NATURAL,
) {
    val adjustsSpacing get() = characterSpacing != 1f || lineSpacing != 1f
    val stylized get() = style != SmartScriptStyle.NATURAL
    val tracksGlyphs get() = optimizeCjk || adjustsSpacing || stylized
    val protectsPlacement get() = !adjustsSpacing && !stylized
}

internal class SmartScriptStroke(val source: Stroke, val points: MutableList<Vec>, val micro: Boolean,
                                 val originalLength: Float = 0f) {
    var changed = false
    var bounds = smartBounds(points, source.style.width)
        private set

    fun updateBoundsAfterRefinement() { bounds = smartBounds(points, source.style.width) }

    fun transform(by: Affine) {
        if (by == Affine.IDENTITY) return
        for (i in points.indices) points[i] = by(points[i])
        bounds = smartBounds(points, source.style.width)
        changed = true
    }
}

/** Vector refinements keep the identities, timing and device pressure of the document's original samples. */
internal object SmartScriptEngine {
    const val RECENT_LIMIT = 40
    const val ONLINE_STROKE_POINTS = 1_024
    private const val ONLINE_TOTAL_POINTS = 12_000

    fun inkCandidate(stroke: Stroke) = stroke.samples.isNotEmpty() && !stroke.shape &&
        stroke.source == null && !stroke.style.highlighter

    fun eligible(stroke: Stroke): Boolean {
        if (!inkCandidate(stroke)) return false
        if (stroke.bounds.height > 220f) return false
        val first = stroke.samples.first().pos
        val last = stroke.samples.last().pos
        val chord = first.distance(last)
        return chord <= 180f || chord / arc(stroke) <= .96f
    }

    fun refine(strokes: List<Stroke>, options: SmartScriptOptions,
               glyphOwners: MutableMap<String, String>? = null): Map<String, Stroke> {
        if (strokes.isEmpty() || options.strength <= 0f) return emptyMap()
        val work = gather(strokes)
        val profile = SmartScriptStyles.profile(options.style)
        for (entry in work) {
            if (entry.micro) continue
            val refined = SmartScriptGeometry.refine(entry.points, entry.source.style.width, options.strength,
                options.straighten, options.optimizeCjk, profile.horizontalLift, profile.roundCorners)
            entry.changed = refined.indices.any { i -> (refined[i] - entry.points[i]).lengthSquared() > .04f }
            for (i in refined.indices) entry.points[i] = refined[i]
            entry.updateBoundsAfterRefinement()
        }
        val layout = options.levelBaseline || options.harmonizeSlant || options.harmonizeHeight || options.harmonizeSpacing ||
            options.stylized || abs(options.characterSpacing - 1f) > .01f || abs(options.lineSpacing - 1f) > .01f
        if (work.size >= 2 && layout) SmartScriptLayout.refine(work, options, glyphOwners)
        return rebuild(work, options.strength, preserveWidths = false, profile.widths)
    }

    fun online(latest: Stroke, recent: List<Stroke>, options: SmartScriptOptions,
               glyphOwners: MutableMap<String, String>? = null): Map<String, Stroke> {
        if (options.strength <= 0f || latest.samples.size > ONLINE_STROKE_POINTS || !eligible(latest)) return emptyMap()
        val bounds = latest.bounds
        val yPadding = maxOf(28f, bounds.height * 1.4f)
        val maxGap = maxOf(180f, bounds.height * 6f)
        val neighbors = recent.takeLast(RECENT_LIMIT).filter { candidate ->
            candidate.id != latest.id && candidate.style.displayColor == latest.style.displayColor &&
                candidate.style.width == latest.style.width
        }
        val bounded = boundedOnlineContext(neighbors + latest, listOf(latest)) ?: return emptyMap()
        val scope = bounded.filter { candidate ->
            if (candidate === latest) return@filter true
            if (!eligible(candidate)) return@filter false
            val other = candidate.bounds
            val gap = maxOf(0f, other.left - bounds.right, bounds.left - other.right)
            gap <= maxGap && abs(other.center.y - bounds.center.y) <= yPadding
        }
        val onlineOptions = if (scope.size <= 2) options.copy(levelBaseline = false, harmonizeSlant = false,
            harmonizeHeight = false, harmonizeSpacing = false) else options
        val originals = scope.associateBy(Stroke::id)
        return refine(scope, onlineOptions, glyphOwners).filter { (id, refined) ->
            if (id == latest.id) true else {
                val before = originals.getValue(id).samples
                refined.samples.indices.any { i -> (before[i].pos - refined.samples[i].pos).lengthSquared() > .36f }
            }
        }
    }

    /** An oversized stroke can stay in the document while protecting handwriting that touches it. */
    fun boundedOnlineContext(strokes: List<Stroke>, anchors: List<Stroke>): List<Stroke>? {
        if (anchors.any { it.samples.size > ONLINE_STROKE_POINTS }) return null
        val layer = anchors.lastOrNull()?.layer ?: return null
        val result = ArrayList<Stroke>(strokes.size)
        var points = 0
        for (stroke in strokes) {
            if (stroke.layer != layer || !inkCandidate(stroke)) continue
            if (stroke.samples.size > ONLINE_STROKE_POINTS) {
                if (anchors.any { it.bounds.inflated(SmartScriptTopology.MAX_REACH).intersects(stroke.bounds) }) return null
                continue
            }
            points += stroke.samples.size
            if (points > ONLINE_TOTAL_POINTS) return null
            result += stroke
        }
        return result
    }

    fun adjustSpacing(strokes: List<Stroke>, characters: Float?, lines: Float?, cjk: Boolean,
                      glyphOwners: MutableMap<String, String>? = null): Map<String, Stroke> {
        val characterSpacing = characters?.takeIf(Float::isFinite)?.coerceIn(.6f, 1.8f)
        val lineSpacing = lines?.takeIf(Float::isFinite)?.coerceIn(.8f, 2f)
        if (characterSpacing == null && lineSpacing == null) return emptyMap()
        val work = gather(strokes)
        if (work.size < 2) return emptyMap()
        SmartScriptLayout.adjustSpacing(work, characterSpacing, lineSpacing, cjk, glyphOwners)
        return rebuild(work, 0f, preserveWidths = true)
    }

    private fun gather(strokes: List<Stroke>) = strokes.mapNotNull { stroke ->
        if (!eligible(stroke)) return@mapNotNull null
        val length = arc(stroke)
        val micro = stroke.samples.size < 4 || length < maxOf(8f, stroke.style.width * 2.5f)
        SmartScriptStroke(stroke, stroke.samples.mapTo(ArrayList(stroke.samples.size), Sample::pos), micro, length)
    }

    private fun arc(stroke: Stroke): Float {
        var length = 0f
        for (i in 1 until stroke.samples.size) length += stroke.samples[i - 1].pos.distance(stroke.samples[i].pos)
        return length
    }

    private fun rebuild(work: List<SmartScriptStroke>, strength: Float, preserveWidths: Boolean,
                        profile: SmartScriptStyleProfile.WidthProfile? = null) = buildMap {
        for (entry in work) {
            val source = entry.source
            val polishWidth = !preserveWidths && source.style.writing.curve != PressureCurve.CONSTANT
            val stylizeWidth = polishWidth && profile != null && !entry.micro
            if ((!entry.changed && !stylizeWidth) || entry.points.any { !it.valid() }) continue
            val hasPressure = source.samples.any(Sample::hasPressure)
            val styled = if (stylizeWidth) SmartScriptStyles.widths(source, entry.points, requireNotNull(profile), strength,
                hasPressure) else null
            val modulate = styled == null && polishWidth && source.style.effectiveTaper != InkTaper.NONE && source.samples.size >= 4 &&
                !hasPressure
            val scale = if (modulate) SmartScriptGeometry.widthScale(entry.points, source.style.width, strength) else null
            val hardwareWidths = if (styled == null && hasPressure && polishWidth && source.samples.size >= 5)
                SmartScriptGeometry.hardwareWidths(source.samples, strength) else null
            val samples = source.samples.mapIndexed { i, sample ->
                val width = when {
                    styled != null -> styled[i]
                    hardwareWidths != null -> hardwareWidths[i]
                    scale != null && sample.width > 0f -> maxOf(.25f, sample.width * scale[i])
                    else -> sample.width
                }
                sample.copy(pos = entry.points[i], width = width)
            }
            if (entry.changed || samples != source.samples) put(source.id, source.copy(samples = samples, frame = null))
        }
    }
}
