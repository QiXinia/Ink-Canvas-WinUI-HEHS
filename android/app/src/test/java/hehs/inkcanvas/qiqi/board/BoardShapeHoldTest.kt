package hehs.inkcanvas.qiqi.board

import android.app.Activity
import android.os.Looper
import android.view.InputDevice
import android.view.MotionEvent
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.util.concurrent.TimeUnit
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.RuntimeEnvironment
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [29, 35], qualifiers = "mdpi")
class BoardShapeHoldTest {
    private val start = Vec(40f, 50f)
    private val end = Vec(220f, 50f)
    private var time = 100L

    private fun board() = InkBoard(RuntimeEnvironment.getApplication()).apply {
        layout(0, 0, 360, 260)
        editor.load(BoardFile(main = Deck(listOf(BoardPage(viewport = Vec(360f, 260f))))))
        fingerDraw = true
        tool = InkTool.PEN
    }

    private fun trace(board: InkBoard, path: List<Vec> = listOf(start, end), tool: Int = MotionEvent.TOOL_TYPE_FINGER) {
        send(board, MotionEvent.ACTION_DOWN, path.first(), tool = tool)
        for (p in path.drop(1)) send(board, MotionEvent.ACTION_MOVE, p, tool = tool)
    }

    private fun finish(board: InkBoard, point: Vec = end, delay: Long = 550L, tool: Int = MotionEvent.TOOL_TYPE_FINGER) {
        time += delay
        send(board, MotionEvent.ACTION_UP, point, tool = tool)
    }

    private fun ink(board: InkBoard) = board.editor.page.elements.filterIsInstance<Stroke>()

    @Test fun liveTimerPreviewsBeforeReleaseAndBackCancelsWithoutWriting() {
        val host = Robolectric.buildActivity(Activity::class.java).setup()
        try {
            val board = InkBoard(host.get()).apply { fingerDraw = true }
            host.get().setContentView(board)
            val main = shadowOf(Looper.getMainLooper())
            main.idle()
            assertTrue(board.isAttachedToWindow)
            board.inkToShape = InkToShapeOptions(holdMillis = 500)
            val before = board.revision
            trace(board)
            main.idleFor(340, TimeUnit.MILLISECONDS)
            send(board, MotionEvent.ACTION_MOVE, Vec(250f, 55f))
            main.idleFor(250, TimeUnit.MILLISECONDS)
            assertFalse(board.cancelSelectionGesture())
            send(board, MotionEvent.ACTION_MOVE, Vec(250.4f, 55f))
            main.idleFor(270, TimeUnit.MILLISECONDS)
            assertEquals(before, board.revision)
            assertTrue(ink(board).isEmpty())
            assertTrue(board.cancelSelectionGesture())
            finish(board)
            assertTrue(ink(board).isEmpty())
            assertFalse(board.canUndo)
        } finally {
            host.pause().stop().destroy()
        }
    }

    @Test fun dragAfterRecognitionAdjustsTheCommittedLineAndUndoRestoresRawEndpoint() {
        val host = Robolectric.buildActivity(Activity::class.java).setup()
        try {
            val board = InkBoard(host.get())
            host.get().setContentView(board)
            val main = shadowOf(Looper.getMainLooper())
            main.idle()
            val moved = Vec(250f, 95f)
            trace(board)
            main.idleFor(480, TimeUnit.MILLISECONDS)
            send(board, MotionEvent.ACTION_MOVE, moved)
            finish(board, moved, delay = 0L)
            val line = ink(board).single()
            assertTrue(line.shape)
            assertEquals(moved.x, line.samples.last().pos.x, .01f)
            assertEquals(moved.y, line.samples.last().pos.y, .01f)
            board.undo()
            val original = ink(board).single()
            assertFalse(original.shape)
            assertTrue(end.distance(original.samples.last().pos) < .01f)
            board.undo()
            assertTrue(ink(board).isEmpty())
            board.redo()
            board.redo()
            assertEquals(line, ink(board).single())
        } finally {
            host.pause().stop().destroy()
        }
    }

    @Test fun recognitionUpdatesObserversOnceOnTheRightLayerAndKeepsOriginalColor() {
        val board = board()
        board.addLayer()
        val layer = board.editor.page.layer
        val changes = mutableListOf<Boolean>()
        board.inkColor = 0xff117755.toInt()
        board.onChanged = { ink(board).lastOrNull()?.let { changes += it.shape } }
        trace(board, tool = MotionEvent.TOOL_TYPE_STYLUS)
        finish(board, tool = MotionEvent.TOOL_TYPE_STYLUS)
        val line = ink(board).single()
        assertEquals(listOf(true), changes)
        assertEquals(layer, line.layer)
        assertEquals(board.inkColor, line.style.color)
        assertEquals(InkTaper.NONE, line.style.taper)
        assertTrue(line.shape)
        assertNotNull(line.source)
        board.undo()
        assertFalse(ink(board).single().shape)
        assertEquals(layer, ink(board).single().layer)
    }

    @Test fun shortPauseDisabledRecognitionAndOtherBrushesRemainHandwritten() {
        val board = board()
        board.inkToShape = InkToShapeOptions(holdMillis = 1000)
        trace(board)
        finish(board, delay = 730)
        board.inkToShape = InkToShapeOptions(enabled = false)
        trace(board)
        finish(board)
        board.inkToShape = InkToShapeOptions()
        for (tool in listOf(InkTool.HIGHLIGHTER, InkTool.PENCIL, InkTool.INK_WASH)) {
            board.tool = tool
            trace(board)
            finish(board)
        }
        assertEquals(5, ink(board).size)
        assertTrue(ink(board).none { it.shape })
    }

    @Test fun pageSwitchCancelResizeAndPinchForgetCandidates() {
        val board = board()
        trace(board)
        send(board, MotionEvent.ACTION_CANCEL, end)
        trace(board)
        board.addPage()
        finish(board)
        trace(board)
        board.layout(0, 0, 420, 300)
        finish(board)
        trace(board)
        send(board, MotionEvent.ACTION_POINTER_DOWN or (1 shl MotionEvent.ACTION_POINTER_INDEX_SHIFT), end, start)
        send(board, MotionEvent.ACTION_CANCEL, end)
        finish(board)
        assertTrue(ink(board).isEmpty())
        board.goToPage(0)
        assertTrue(ink(board).isEmpty())
    }

    @Test fun axesUseOnlyTheRecentSameColorPenAndRestoreBothLinesInOrder() {
        val board = board()
        val a = Vec(100f, 170f)
        val b = Vec(100f, 15f)
        trace(board)
        finish(board, delay = 0)
        val first = ink(board).single()
        trace(board, listOf(a, b))
        finish(board, b)
        val axes = ink(board)
        assertEquals(2, axes.size)
        assertTrue(axes.all { it.shape && it.group != null && it.group == axes.first().group })
        val data = ByteArrayOutputStream().also(board::save).toByteArray()
        val reopened = board()
        reopened.load(ByteArrayInputStream(data))
        assertEquals(axes.map { it.group }, ink(reopened).map { it.group })
        board.undo()
        assertEquals(2, ink(board).size)
        assertEquals(first, ink(board).first())
        assertTrue(ink(board).none { it.shape })
        board.undo()
        assertEquals(listOf(first), ink(board))
        board.inkColor = 0xff0055aa.toInt()
        trace(board, listOf(a, b))
        finish(board, b)
        assertFalse(ink(board).first().shape)
        assertTrue(ink(board).last().shape)
    }

    @Test fun quickClosedRoundsHonorTheirOwnSwitch() {
        val board = board()
        val ring = shapePaths(InkTool.CIRCLE, Vec(80f, 40f), Vec(210f, 170f), 3f).single()
        trace(board, ring)
        finish(board, ring.last(), delay = 0L)
        assertTrue(ink(board).single().shape)
        board.inkToShape = InkToShapeOptions(roundShapes = false)
        trace(board, ring)
        finish(board, ring.last(), delay = 0L)
        assertFalse(ink(board).last().shape)
    }

    private fun send(board: InkBoard, action: Int, point: Vec, other: Vec? = null,
                     tool: Int = MotionEvent.TOOL_TYPE_FINGER, buttons: Int = 0) {
        val points = listOfNotNull(point, other)
        val props = Array(points.size) { index -> MotionEvent.PointerProperties().apply { id = index; toolType = tool } }
        val coords = Array(points.size) { index ->
            val pixel = board.worldToScreen(points[index])
            MotionEvent.PointerCoords().apply { x = pixel.x; y = pixel.y; pressure = .5f; size = .1f }
        }
        val source = if (tool == MotionEvent.TOOL_TYPE_FINGER) InputDevice.SOURCE_TOUCHSCREEN else InputDevice.SOURCE_STYLUS
        val event = MotionEvent.obtain(100L, time, action, props.size, props, coords, 0, buttons, 1f, 1f, -1, 0, source, 0)
        time += 20
        try { assertTrue(board.onTouchEvent(event)) } finally { event.recycle() }
    }
}
