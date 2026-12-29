package hehs.inkcanvas.qiqi.board

import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.atan2
import kotlin.math.exp
import kotlin.math.sqrt

internal enum class SmartScriptStyle(val label: String) {
    NATURAL("settings.writing.smartScript.styleNatural"),
    PRINT("settings.writing.smartScript.stylePrint"),
    RUNNING("settings.writing.smartScript.styleRunning"),
    SOFT_BRUSH("settings.writing.smartScript.styleSoftBrush"),
    ROUNDED("settings.writing.smartScript.styleRounded"),
}

internal data class SmartScriptStyleProfile(
    val horizontalLift: Float = 0f,
    val targetLatinSlant: Float? = null,
    val roundCorners: Boolean = false,
    val squareAspectPull: Float = 0f,
    val tightenCenter: Float = 0f,
    val parallelAlign: Float = 0f,
    val radicalBalance: Float = 0f,
    val spacing: Float = 1f,
    val baselineGain: Float = .65f,
    val heightGain: Float = .5f,
    val widths: WidthProfile? = null,
) {
    data class WidthProfile(
        val entry: Float, val corner: Float, val mid: Float, val exit: Float,
        val vertical: Float, val horizontal: Float, val uniform: Float,
        val minimum: Float, val maximum: Float,
    )
}

internal fun smartRadians(degrees: Float) = degrees * (PI.toFloat() / 180f)

internal object SmartScriptStyles {
    private val profiles = arrayOf(
        SmartScriptStyleProfile(),
        SmartScriptStyleProfile(horizontalLift = smartRadians(-2.8f), targetLatinSlant = 0f,
            squareAspectPull = .38f, parallelAlign = .72f, radicalBalance = .45f,
            spacing = 1.02f, baselineGain = .82f, heightGain = .72f,
            widths = SmartScriptStyleProfile.WidthProfile(.14f, .22f, -.05f, -.28f, .10f, -.07f, 0f, .72f, 1.24f)),
        SmartScriptStyleProfile(horizontalLift = smartRadians(-4.5f), targetLatinSlant = smartRadians(5.5f),
            squareAspectPull = .18f, parallelAlign = .45f, radicalBalance = .28f,
            spacing = .94f, baselineGain = .58f, heightGain = .55f,
            widths = SmartScriptStyleProfile.WidthProfile(.10f, .20f, -.08f, -.38f, .12f, -.09f, 0f, .62f, 1.28f)),
        SmartScriptStyleProfile(horizontalLift = smartRadians(-3.5f), squareAspectPull = .22f,
            tightenCenter = .10f, parallelAlign = .55f, radicalBalance = .38f,
            spacing = 1.04f, baselineGain = .62f, heightGain = .58f,
            widths = SmartScriptStyleProfile.WidthProfile(.24f, .32f, -.10f, -.46f, .22f, -.12f, 0f, .54f, 1.38f)),
        SmartScriptStyleProfile(targetLatinSlant = 0f, roundCorners = true,
            squareAspectPull = .32f, parallelAlign = .35f, radicalBalance = .35f,
            spacing = 1.07f, baselineGain = .78f, heightGain = .68f,
            widths = SmartScriptStyleProfile.WidthProfile(.03f, .02f, 0f, -.06f, 0f, 0f, .72f, .88f, 1.08f)),
    )

    fun profile(style: SmartScriptStyle) = profiles[style.ordinal]

    fun widths(stroke: Stroke, points: List<Vec>, profile: SmartScriptStyleProfile.WidthProfile,
               strength: Float, hardware: Boolean): FloatArray {
        val baseWidth = maxOf(.5f, stroke.style.width)
        val samples = stroke.samples
        if (profile.uniform > 0f) {
            val target = baseWidth * 1.02f
            val pull = (profile.uniform * strength).coerceIn(0f, .90f)
            return FloatArray(samples.size) { index ->
                val original = samples[index].width.takeIf { it > .1f } ?: baseWidth
                val blended = original + (target - original) * pull
                val end = if (index == 0 || index == samples.lastIndex) 1f - .06f * strength else 1f
                maxOf(.25f, (blended * end).coerceIn(baseWidth * profile.minimum, baseWidth * profile.maximum))
            }
        }
        val arc = arcLengths(points)
        val total = arc.last()
        if (total <= baseWidth * 2f) return FloatArray(samples.size) { maxOf(.25f, samples[it].width) }

        val reach = minOf(baseWidth * 2.8f, total * .24f)
        val ramp = smartSmooth((total / baseWidth - 2.5f) / 4.5f)
        val trace = points.last() - points.first()
        val angle = if (trace.length() >= .8f * total) atan2(trace.y, trace.x) * (180f / PI.toFloat()) else 0f
        val sweep = angle > 112f && angle < 158f
        val press = angle > 22f && angle < 68f
        val exitWindow = if (sweep) maxOf(reach, total * .38f) else maxOf(1f, 2.2f * reach)
        val originalWidths = if (hardware && samples.size >= 5) SmartScriptGeometry.hardwareWidths(samples, strength) else null
        val back = SmartArcSampler(points, arc)
        val ahead = SmartArcSampler(points, arc)
        return FloatArray(samples.size) { index ->
            val distance = arc[index]
            val a = back.at(maxOf(0f, distance - reach))
            val b = ahead.at(minOf(total, distance + reach))
            val incoming = points[index] - a
            val outgoing = b - points[index]
            val norm = incoming.length() * outgoing.length()
            val turn = if (norm > 1e-3f) (1f - incoming.smartDot(outgoing) / norm).coerceIn(0f, 1f) else 0f
            val chord = b - a
            val chordLength = chord.length()
            val direction = if (chordLength > 1e-3f) chord * (1f / chordLength) else Vec(1f, 0f)
            val directionLoad = profile.vertical * direction.y * direction.y + profile.horizontal * direction.x * direction.x
            val entry = smartSmooth(distance / maxOf(1f, 1.5f * reach))
            val exit = smartSmooth((total - distance) / exitWindow)
            val speed = entry * exit * (1f - turn)
            val normalized = (distance / total - .72f) / .16f
            val accent = if (press) .16f * exp(-normalized * normalized) else 0f
            val load = profile.entry * (1f - entry) + profile.corner * turn + profile.mid * speed +
                profile.exit * (1f - exit) + directionLoad + accent
            val scale = (1f + strength * ramp * load).coerceIn(profile.minimum, profile.maximum)
            val sampleWidth = samples[index].width
            if (hardware) {
                maxOf(.25f, (originalWidths?.get(index) ?: sampleWidth) * (1f + (scale - 1f) * .48f))
            } else {
                val reference = if (stroke.style.effectiveTaper == InkTaper.NONE || sampleWidth <= .1f) baseWidth
                    else maxOf(baseWidth * .5f, .35f * sampleWidth + .65f * baseWidth)
                maxOf(.25f, reference * scale)
            }
        }
    }

    fun refineCjk(glyph: SmartGlyph, cell: Float, options: SmartScriptOptions, profile: SmartScriptStyleProfile) {
        if (glyph.script != HandwritingScript.CJK || cell < 8f) return
        val strength = options.strength
        if (profile.parallelAlign > 0f && options.straighten && !profile.roundCorners) {
            for (stroke in glyph.strokes) {
                if (stroke.micro) continue
                val a = stroke.points.first()
                val b = stroke.points.last()
                val chord = b - a
                val length = chord.length()
                if (length < cell * .22f || length < .9f * arcLengths(stroke.points).last()) continue
                val angle = atan2(chord.y, chord.x)
                val tilt = smartRadians(14f)
                val vertical = if (angle >= 0f) smartRadians(90f) else smartRadians(-90f)
                val target = when {
                    chord.x > 0f && abs(angle) <= tilt -> profile.horizontalLift
                    abs(angle - vertical) <= tilt -> vertical
                    else -> continue
                }
                val limit = smartRadians(10f)
                val rotate = ((target - angle) * profile.parallelAlign * strength).coerceIn(-limit, limit)
                if (abs(rotate) >= .008f) stroke.transform(Affine.about((a + b) * .5f, Affine.rotate(rotate)))
            }
            glyph.metrics()
        }
        if (profile.radicalBalance > 0f && glyph.strokes.size >= 2) {
            val (left, right) = glyph.strokes.partition { it.bounds.center.x < glyph.bounds.center.x }
            if (left.isNotEmpty() && right.isNotEmpty()) {
                val leftBox = left.map(SmartScriptStroke::bounds).reduce(Box::union)
                val rightBox = right.map(SmartScriptStroke::bounds).reduce(Box::union)
                if (leftBox.right <= rightBox.left + .08f * cell) {
                    val maximum = .14f * cell
                    val movement = ((rightBox.center.y - leftBox.center.y) * .5f * profile.radicalBalance * strength)
                        .coerceIn(-maximum, maximum)
                    if (abs(movement) >= .4f) {
                        left.forEach { it.transform(Affine.translate(Vec(0f, movement))) }
                        right.forEach { it.transform(Affine.translate(Vec(0f, -movement))) }
                        glyph.metrics()
                    }
                }
            }
        }
        if (profile.tightenCenter > 0f && glyph.strokes.size >= 3) {
            val center = Vec(glyph.bounds.center.x, glyph.center)
            for (stroke in glyph.strokes) {
                if (stroke.micro || stroke.originalLength >= .55f * cell) continue
                val movement = (center - stroke.bounds.center) * (profile.tightenCenter * strength)
                if (movement.lengthSquared() >= .09f) stroke.transform(Affine.translate(movement))
            }
            glyph.metrics()
        }
        if (profile.squareAspectPull > 0f && !glyph.flat && !glyph.narrow &&
            glyph.bounds.width > 4f && glyph.bounds.height > 4f) {
            val aspect = glyph.bounds.width / glyph.bounds.height
            if (aspect in .72f..1.24f) return
            val ratio = sqrt(aspect.coerceIn(.82f, 1.14f) / aspect)
            val blend = profile.squareAspectPull * strength
            val x = 1f + (ratio.coerceIn(.86f, 1.16f) - 1f) * blend
            val y = 1f + ((1f / ratio).coerceIn(.86f, 1.16f) - 1f) * blend
            if (abs(x - 1f) > .015f || abs(y - 1f) > .015f) {
                val center = Vec(glyph.bounds.center.x, glyph.center)
                glyph.apply(Affine.about(center, Affine(a = x, d = y)))
            }
        }
    }
}
