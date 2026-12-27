package hehs.inkcanvas.qiqi

import android.view.InputDevice
import android.view.MotionEvent
import android.view.View
import org.junit.Assert.assertTrue

internal data class ReaderPointer(
    val x: Float, val y: Float, val id: Int = 9, val type: Int = MotionEvent.TOOL_TYPE_STYLUS, val pressure: Float = .35f
)

/** Dispatch real pointer ids and tools through the same view entry point as Android input. */
internal fun View.contact(
    action: Int, time: Long, vararg contacts: ReaderPointer,
    index: Int = 0, flags: Int = 0, buttons: Int = 0, down: Long = 0L
) {
    val properties = Array(contacts.size) { i -> MotionEvent.PointerProperties().apply {
        id = contacts[i].id
        toolType = contacts[i].type
    } }
    val points = Array(contacts.size) { i -> MotionEvent.PointerCoords().apply {
        x = contacts[i].x
        y = contacts[i].y
        pressure = contacts[i].pressure
        size = .15f
        setAxisValue(MotionEvent.AXIS_TILT, .35f)
    } }
    val source = if (contacts.any { it.type != MotionEvent.TOOL_TYPE_FINGER }) InputDevice.SOURCE_STYLUS
        else InputDevice.SOURCE_TOUCHSCREEN
    val code = action or (index shl MotionEvent.ACTION_POINTER_INDEX_SHIFT)
    val event = MotionEvent.obtain(down, time, code, properties.size, properties, points, 0, buttons, 1f, 1f, 3, 0,
        source, flags)
    try { assertTrue(dispatchTouchEvent(event)) } finally { event.recycle() }
}
