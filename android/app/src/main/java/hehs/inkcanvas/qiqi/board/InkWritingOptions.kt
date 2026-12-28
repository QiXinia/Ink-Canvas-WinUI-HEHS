package hehs.inkcanvas.qiqi.board

import kotlin.math.abs
import kotlin.math.pow
import kotlin.math.sqrt

internal enum class StrokePathMode(val label: String) {
    SIMPLE("settings.writing.pathMode.simple"),
    CURVED("settings.writing.pathMode.curved"),
    MODELED("settings.writing.pathMode.modeled"),
}

internal enum class PressureCurve(val label: String) {
    LINEAR("settings.writing.pressureCurve.linear"),
    CONSTANT("settings.writing.pressureCurve.const"),
    SQUARE_ROOT("settings.writing.pressureCurve.sqrt"),
    CUBE_ROOT("settings.writing.pressureCurve.cbrt"),
    SQUARED("settings.writing.pressureCurve.pow2"),
    CUBED("settings.writing.pressureCurve.pow3");

    fun evaluate(pressure: Float, calibration: PressureCalibration = PressureCalibration.DEFAULT): Float {
        if (this == CONSTANT) return .5f
        val p = calibration.normalize(pressure)
        return when (this) {
            SQUARE_ROOT -> sqrt(p)
            CUBE_ROOT -> Math.cbrt(p.toDouble()).toFloat()
            SQUARED -> p * p
            CUBED -> p * p * p
            else -> p
        }
    }
}

internal data class PressureCalibration(val min: Float = 0f, val max: Float = 1f, val sensitivity: Float = 1f) {
    fun normalized(): PressureCalibration {
        if (this == DEFAULT || max <= 0f && sensitivity <= 0f && min == 0f) return DEFAULT
        val floor = if (min.isFinite()) min.coerceIn(0f, .45f) else 0f
        val ceiling = (max.takeIf { it.isFinite() && it > 0f } ?: 1f).coerceIn(floor + .15f, 1f)
        val gain = sensitivity.takeIf { it.isFinite() && it > 0f }?.coerceIn(.4f, 2.2f) ?: 1f
        val corrected = if (ceiling - floor < .15f) (ceiling - .15f).coerceAtLeast(0f) else floor
        if (corrected == min && ceiling == max && gain == sensitivity) return this
        return PressureCalibration(corrected, ceiling, gain)
    }

    val isDefault get() = abs(min) < .0001f && abs(max - 1f) < .0001f && abs(sensitivity - 1f) < .0001f

    fun normalize(pressure: Float): Float {
        val p = if (pressure.isFinite()) pressure.coerceIn(0f, 1f) else .5f
        if (this === DEFAULT || isDefault) return p
        val calibrated = normalized()
        val value = ((p - calibrated.min) / maxOf(.15f, calibrated.max - calibrated.min)).coerceIn(0f, 1f)
        return if (abs(calibrated.sensitivity - 1f) < .0001f) value else value.pow(1f / calibrated.sensitivity)
    }

    companion object {
        val DEFAULT = PressureCalibration()
    }
}

internal data class InkWritingOptions(
    val path: StrokePathMode = StrokePathMode.SIMPLE,
    val curve: PressureCurve = PressureCurve.LINEAR,
    val calibration: PressureCalibration = PressureCalibration.DEFAULT,
) {
    companion object {
        val DEFAULT = InkWritingOptions()
    }
}
