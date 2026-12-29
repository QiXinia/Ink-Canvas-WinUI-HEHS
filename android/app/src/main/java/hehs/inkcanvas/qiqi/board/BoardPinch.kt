package hehs.inkcanvas.qiqi.board

import kotlin.math.abs
import kotlin.math.atan2

/** Wire values are shared with MatrixTransformCenterPointOptions and the Harmony settings codec. */
internal enum class BoardTransformCenter(val code: Int, val title: String) {
    CANVAS(0, "settings.touch.transformCenter.canvas"),
    CONTENT(1, "settings.touch.transformCenter.content"),
    GESTURE(2, "settings.touch.transformCenter.gesture");

    fun resolve(canvas: Vec, fingers: Vec, content: Vec?, loaded: Boolean): Vec =
        if (!loaded) canvas else when (this) {
            CANVAS -> canvas
            CONTENT -> content?.takeIf(Vec::valid) ?: canvas
            GESTURE -> fingers
        }

    companion object {
        fun from(code: Int) = entries.firstOrNull { it.code == code } ?: CANVAS
    }
}

/** All pivot positions are in screen pixels, captured exactly once at the start of a pinch. */
internal class BoardPinch(
    private val view: Affine, fit: Affine, private val pivot: Vec,
    private val origin: Vec, private val span: Vec, private val threshold: Float,
    private val zoom: Boolean, private val translate: Boolean, private val rotate: Boolean,
) {
    private val inverse = fit.inverse()
    private val initial = inverse(pivot)
    private val initialLength = span.length()

    private var ratio = 1f
    private var angle = 0f

    fun transform(a: Vec, b: Vec): Affine {
        val next = b - a
        val length = next.length()
        val stable = initialLength >= threshold && length >= threshold
        val shift = if (translate) (a + b) * .5f - origin else Vec(0f, 0f)
        // Coincident fingers give no reliable angle. Retain the previous fit until they separate.
        if (stable && zoom) ratio = (view.scale * length / initialLength).coerceIn(.05f, 32f) / view.scale
        if (stable && rotate) angle = atan2(span.x * next.y - span.y * next.x, span.x * next.x + span.y * next.y)
        if (shift == Vec(0f, 0f) && abs(ratio - 1f) < 1e-6f && abs(angle) < 1e-6f) return view
        return view.then(Affine.translate(initial * -1f)).then(Affine.scale(ratio)).then(Affine.rotate(angle))
            .then(Affine.translate(inverse(pivot + shift)))
    }
}
