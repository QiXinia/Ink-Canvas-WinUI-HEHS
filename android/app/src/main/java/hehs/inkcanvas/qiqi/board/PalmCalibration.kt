package hehs.inkcanvas.qiqi.board

import android.view.InputDevice
import android.view.MotionEvent
import android.view.View
import kotlin.math.max
import kotlin.math.sqrt

internal enum class BoardPalmMode(val label: String) {
    REJECT("settings.touch.palm.rejectOnly"),
    CALIBRATED_ERASE("settings.touch.palm.mobileCalibratedErase"),
    OFF("settings.touch.palm.off"),
}

internal data class TouchScreenProfile(val inputDescriptor: String, val displayId: Int, val shortEdge: Int,
                                       val longEdge: Int, val densityDpi: Int)
internal data class TouchContact(val screen: TouchScreenProfile, val widthDp: Float, val heightDp: Float) {
    val size get() = PalmCalibration.measure(widthDp, heightDp)
}

internal data class PalmCalibration(val screen: TouchScreenProfile, val threshold: Float) {
    fun isPalm(contact: TouchContact?): Boolean = contact != null && contact.screen == screen && (contact.size ?: 0f) > threshold

    companion object {
        const val SAMPLES_PER_CONTACT = 3

        fun measure(width: Float, height: Float, quadIr: Boolean = false): Float? {
            if (!width.isFinite() || !height.isFinite()) return null
            val shorter = minOf(width, height)
            val longer = maxOf(width, height)
            if (shorter <= 0f || longer > shorter * 3.5f) return null
            val size = if (quadIr) sqrt(width.toDouble() * height).toFloat() else width
            return size.takeIf { it.isFinite() && it > 0f }
        }

        fun threshold(fingers: List<Float>, palms: List<Float>): Float? {
            if (fingers.size < SAMPLES_PER_CONTACT || palms.size < SAMPLES_PER_CONTACT ||
                fingers.any { !it.isFinite() || it <= 0f } || palms.any { !it.isFinite() || it <= 0f }) return null
            val largestFinger = fingers.max()
            val gap = palms.min() - largestFinger
            return (largestFinger + gap * .5f).takeIf { gap >= max(1f, largestFinger * .15f) }
        }
    }
}

internal data class BoardPalmOptions(
    val penPriority: Boolean = true,
    val mode: BoardPalmMode = BoardPalmMode.REJECT,
    val calibration: PalmCalibration? = null,
)

/** Use only the two axes describing actual touchscreen contact area. */
internal fun MotionEvent.touchContact(view: View, index: Int, history: Int = historySize): TouchContact? {
    if (!isFromSource(InputDevice.SOURCE_TOUCHSCREEN) || getToolType(index) != MotionEvent.TOOL_TYPE_FINGER) return null
    val device = device ?: return null
    val descriptor = device.descriptor.takeIf { it.isNotBlank() } ?: return null
    val screen = view.display ?: return null
    val widthRange = device.getMotionRange(MotionEvent.AXIS_TOUCH_MAJOR, InputDevice.SOURCE_TOUCHSCREEN) ?: return null
    val heightRange = device.getMotionRange(MotionEvent.AXIS_TOUCH_MINOR, InputDevice.SOURCE_TOUCHSCREEN) ?: return null
    fun read(axis: Int, range: InputDevice.MotionRange): Float? {
        if (!range.min.isFinite() || !range.max.isFinite() || range.max <= maxOf(0f, range.min)) return null
        val value = if (history == historySize) getAxisValue(axis, index) else getHistoricalAxisValue(axis, index, history)
        return value.takeIf { it.isFinite() && it > 0f && it >= range.min && it <= range.max }
    }
    val width = read(MotionEvent.AXIS_TOUCH_MAJOR, widthRange) ?: return null
    val height = read(MotionEvent.AXIS_TOUCH_MINOR, heightRange) ?: return null
    val metrics = view.resources.displayMetrics
    val mode = screen.mode
    val profile = TouchScreenProfile(descriptor, screen.displayId, minOf(mode.physicalWidth, mode.physicalHeight),
        maxOf(mode.physicalWidth, mode.physicalHeight), metrics.densityDpi)
    return TouchContact(profile, width / metrics.density, height / metrics.density)
}

/** A single large packet or resting contact never becomes an eraser. */
internal class PalmEraseCandidate(private val calibration: PalmCalibration, private val origin: Vec,
                                 private val down: Long, private val density: Float) {
    private var last = down
    private var aboveThreshold = 1
    private var invalidated = false

    fun confirm(contact: TouchContact?, position: Vec, time: Long): Boolean {
        if (!calibration.isPalm(contact)) invalidated = true
        if (invalidated || time <= last || time - down > 750L) return false
        last = time
        aboveThreshold++
        return aboveThreshold >= 3 && time - down >= 70L && position.distance(origin) >= 7f * density
    }
}
