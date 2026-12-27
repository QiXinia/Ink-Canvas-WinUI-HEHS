package hehs.inkcanvas.qiqi.board

import android.view.InputDevice
import android.view.MotionEvent
import java.io.ByteArrayOutputStream
import org.json.JSONArray
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [35], qualifiers = "mdpi")
class InkBoardRobolectricTest {
    private fun board(w: Int = 360, h: Int = 760) = InkBoard(RuntimeEnvironment.getApplication()).apply {
        layout(0, 0, w, h)
    }

    private fun InkBoard.send(action: Int, stamp: Long, pos: List<Vec>, pen: Boolean = false, p: Float = .5f) {
        val props = Array(pos.size) { i ->
            MotionEvent.PointerProperties().apply {
                id = i + 2
                toolType = if (pen) MotionEvent.TOOL_TYPE_STYLUS else MotionEvent.TOOL_TYPE_FINGER
            }
        }
        val coords = Array(pos.size) { i ->
            MotionEvent.PointerCoords().apply {
                x = pos[i].x
                y = pos[i].y
                pressure = p
                size = .1f
                if (pen) setAxisValue(MotionEvent.AXIS_TILT, Math.toRadians(25.0).toFloat())
            }
        }
        val source = if (pen) InputDevice.SOURCE_STYLUS else InputDevice.SOURCE_TOUCHSCREEN
        val event = MotionEvent.obtain(1000, 1000 + stamp, action, pos.size, props, coords, 0, 0, 1f, 1f, 1, 0, source, 0)
        try {
            assertTrue(onTouchEvent(event))
        } finally {
            event.recycle()
        }
    }

    @Test fun phoneStylusPacketsAndPressureRoundtripInTheTabletViewport() {
        val phone = board()
        phone.tool = InkTool.INK_WASH
        phone.penWidth = 15f
        var starts = 0
        phone.onDrawingStarted = { starts++ }
        phone.send(MotionEvent.ACTION_DOWN, 0, listOf(Vec(15f, 80f)), true, .1f)
        phone.send(MotionEvent.ACTION_MOVE, 20, listOf(Vec(85f, 180f)), true, .85f)
        phone.send(MotionEvent.ACTION_UP, 40, listOf(Vec(115f, 180f)), true, .4f)
        assertEquals(1, starts)
        val stroke = phone.exportStrokes().single()
        assertTrue(stroke.samples.all { it.hasPressure })
        assertEquals(-25f, stroke.samples[1].tiltY, .01f)
        assertTrue(stroke.samples[1].width > stroke.samples[0].width)
        val bytes = ByteArrayOutputStream().also { phone.save(it) }.toByteArray()
        val tablet = board(1280, 800)
        tablet.load(bytes.inputStream())
        assertFalse(tablet.dirty)
        assertFalse(tablet.canUndo)
        assertEquals(stroke, tablet.exportStrokes().single())
        assertEquals(360f / 760f, tablet.snapshot().pageRatio(0), .001f)
    }

    @Test fun secondFingerTakesOverBeforeInkCommitAndKeepsPinchCenterFixed() {
        val board = board(800, 600)
        val a = Vec(300f, 300f)
        val b = Vec(500f, 300f)
        val pair = listOf(Vec(200f, 300f), Vec(600f, 300f))
        board.send(MotionEvent.ACTION_DOWN, 0, listOf(a))
        board.send(MotionEvent.ACTION_POINTER_DOWN or (1 shl 8), 10, listOf(a, b))
        board.send(MotionEvent.ACTION_MOVE, 25, pair)
        board.send(MotionEvent.ACTION_POINTER_UP or (1 shl 8), 30, pair)
        board.send(MotionEvent.ACTION_UP, 35, listOf(pair[0]))
        assertTrue(board.exportStrokes().isEmpty())
        assertEquals(2f, board.zoom, .001f)
        assertEquals(Vec(400f, 300f), board.worldToScreen(Vec(400f, 300f)))
        assertFalse(board.canUndo)
    }

    @Test fun canceledGesturesAndLaserNeverAlterTheDocument() {
        val board = board()
        val a = Vec(10f, 10f)
        val b = Vec(300f, 350f)
        board.send(MotionEvent.ACTION_DOWN, 0, listOf(a))
        board.send(MotionEvent.ACTION_MOVE, 10, listOf(b))
        board.send(MotionEvent.ACTION_CANCEL, 20, listOf(b))
        assertFalse(board.dirty)
        board.tool = InkTool.LASER
        board.send(MotionEvent.ACTION_DOWN, 0, listOf(a))
        board.send(MotionEvent.ACTION_UP, 30, listOf(b))
        assertTrue(board.exportStrokes().isEmpty())
        board.tool = InkTool.LINE
        board.send(MotionEvent.ACTION_DOWN, 0, listOf(a))
        board.send(MotionEvent.ACTION_UP, 30, listOf(b))
        val revision = board.revision
        board.tool = InkTool.ERASER
        board.send(MotionEvent.ACTION_DOWN, 0, listOf(a))
        board.send(MotionEvent.ACTION_CANCEL, 20, listOf(b))
        assertEquals(revision, board.revision)
        assertTrue(board.exportStrokes().single().shape)
    }

    @Test fun backgroundBatchStaysLockedAndSnapshotExportsInPdfPixelCoordinates() {
        val board = board()
        val png = java.util.Base64.getDecoder().decode(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=")
        val data = """[{"Color":4278190080,"Width":0.25,"InkLayerIndex":2,"Points":[[0.5,0.5,0.6,0.25,1]]}]"""
        assertTrue(board.addBackgroundPages(listOf(png, png), listOf(data, "[]")))
        assertEquals(2, board.pageCount)
        assertEquals(3, board.layerCount)
        assertEquals(1f, board.snapshot().pageRatio(0), .001f)
        board.selectAll()
        assertFalse(board.hasSelection)
        board.selectLayer(2)
        board.selectAll()
        assertTrue(board.hasSelection)
        val snap = board.snapshot()
        board.clearPage()
        assertTrue((board.editor.page.elements.single() as BoardObject).locked)
        val json = JSONArray(snap.exportStrokes(0, 1200f, 600f)).getJSONObject(0)
        assertEquals(2, json.getInt("InkLayerIndex"))
        val point = json.getJSONArray("Points").getJSONArray(0)
        assertEquals(600.0, point.getDouble(0), .01)
        assertEquals(300.0, point.getDouble(1), .01)
        board.undo()
        board.undo()
        assertEquals(1, board.pageCount)
        assertTrue(board.editor.page.elements.isEmpty())
    }
}
